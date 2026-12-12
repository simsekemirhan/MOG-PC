using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;
using MOG.Models;

namespace MOG.Services;

/// <summary>Hassas/korumalı yolları belirler ve yapay zekâ/tarama için izin kontrolü sağlar.</summary>
public static class PathGuard
{
    private static readonly HashSet<string> SensitiveExt = new(StringComparer.OrdinalIgnoreCase)
        { ".pem", ".key", ".pfx", ".p12", ".kdbx", ".kdb", ".ppk", ".gpg", ".asc", ".keystore", ".jks", ".ovpn", ".env", ".tfstate", ".wallet", ".rdg" };
    private static readonly string[] SensitiveNames =
        { "id_rsa", "id_ed25519", "id_ecdsa", "known_hosts", "authorized_keys", "credentials", ".npmrc", ".netrc", ".git-credentials", "wallet.dat", "login data", "cookies", "web data",
          "password", "passwd", "parola", "şifre", "sifre", "secret", "private_key", "privatekey", "seed phrase", "recovery key", "recovery code", "apikey", "api_key", "api-key", "access_token", "bitlocker" };
    private static readonly string[] SensitiveDirs =
        { "\\.ssh\\", "\\.aws\\", "\\.azure\\", "\\.gnupg\\", "\\.kube\\", "\\appdata\\", "\\windows\\", "\\$recycle.bin\\", "\\system volume information\\", "\\microsoft\\protect\\", "\\.git\\", "\\node_modules\\" };

    public static bool IsSensitive(string path)
    {
        var p = path.ToLowerInvariant();
        var name = Path.GetFileName(p);
        if (SensitiveExt.Contains(Path.GetExtension(p))) return true;
        if (SensitiveNames.Any(n => name.Contains(n))) return true;
        var withSlash = p + "\\";
        return SensitiveDirs.Any(d => withSlash.Contains(d));
    }

    public static bool IsUnderRoots(string path, IEnumerable<string> roots)
    {
        try
        {
            var full = Path.GetFullPath(path).TrimEnd('\\') + "\\";
            return roots.Any(r => full.StartsWith(Path.GetFullPath(r).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    /// <summary>Kullanıcının tarama izni verdiği klasörlerdeki, hassas olmayan yollar.</summary>
    public static bool IsAllowed(string path) =>
        IsUnderRoots(path, App.Ctx.Settings.Data.ScanRoots) && !IsSensitive(path)
        && !IsUnderRoots(path, App.Ctx.Settings.Data.ExcludedFolders);
}

/// <summary>
/// Kullanıcının izin verdiği klasörlerin dosya/proje dizini. Yalnızca okur — dosya taşımaz/silmez.
/// FileSystemWatcher ile anlık güncellenir (sürekli tarama yok).
/// </summary>
public sealed class FileIndexer
{
    private const int MaxFiles = 80000;
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
        { "node_modules", ".git", "bin", "obj", "$RECYCLE.BIN", "System Volume Information", "AppData", "__pycache__", ".vs", ".idea", "venv", ".venv", "Library" };
    private static readonly HashSet<string> TempExt = new(StringComparer.OrdinalIgnoreCase) { ".tmp", ".crdownload", ".part", ".partial", ".download", ".temp" };

    private readonly object _l = new();
    private List<MogItem> _files = new();
    private List<MogItem> _projects = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly ConcurrentDictionary<string, byte> _pending = new();
    private Timer? _pendingTimer;
    private static int _exeProbes;
    public bool Scanning { get; private set; }
    public event Action? Changed;
    public event Action<MogItem>? FileAdded;

    public int FileCount { get { lock (_l) return _files.Count; } }
    public List<MogItem> Projects { get { lock (_l) return _projects.ToList(); } }

    // ---------------- Sorgu ----------------
    public List<MogItem> QueryFiles(string? text, Func<MogItem, bool>? filter, string sort, int take)
    {
        List<MogItem> snap;
        lock (_l) snap = _files;
        IEnumerable<MogItem> q = snap;
        if (filter != null) q = q.Where(filter);
        if (!string.IsNullOrWhiteSpace(text))
        {
            var terms = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            q = q.Where(f => terms.All(t => f.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || (f.Subtype?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
                                            || f.Path.Contains(t, StringComparison.OrdinalIgnoreCase)));
        }
        q = sort switch
        {
            "Date" => q.OrderByDescending(f => f.Modified),
            "Size" => q.OrderByDescending(f => f.SizeBytes),
            "Type" => q.OrderBy(f => f.FileCat).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => q.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
        };
        return q.Take(take).ToList();
    }

    public List<MogItem> Recent(int take) => QueryFiles(null, f => f.FileCat != FileCategory.Other || f.Subtype != null, "Date", take);

    public int RecentCount(TimeSpan span)
    {
        var since = DateTime.Now - span;
        lock (_l) return _files.Count(f => f.Modified > since);
    }

    // ---------------- Tarama ----------------
    public async Task ScanAsync(IReadOnlyList<string> roots, IReadOnlyList<string> excluded)
    {
        if (Scanning) return;
        Scanning = true;
        try
        {
            await Task.Run(() =>
            {
                var prio = Thread.CurrentThread.Priority;
                Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                var files = new List<MogItem>(); var projects = new List<MogItem>();
                _exeProbes = 0;
                foreach (var r in roots.Where(Directory.Exists))
                    Walk(r, 0, true, excluded, files, projects);
                Link(files, projects);
                lock (_l) { _files = files; _projects = projects; }
                Thread.CurrentThread.Priority = prio;
            });
            StartWatching(roots);
        }
        catch (Exception ex) { AppPaths.Log_("index: " + ex.Message); }
        finally { Scanning = false; }
        Changed?.Invoke();
    }

    private void Walk(string dir, int depth, bool isRoot, IReadOnlyList<string> excluded, List<MogItem> files, List<MogItem> projects)
    {
        FileSystemInfo[] entries;
        try { entries = new DirectoryInfo(dir).GetFileSystemInfos(); } catch { return; }

        if (!isRoot)
        {
            var type = DetectProject(entries);
            if (type != null) { projects.Add(MakeProject(dir, type, entries)); return; }
        }
        foreach (var e in entries)
        {
            try
            {
                if ((e.Attributes & (FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                if (e is DirectoryInfo di)
                {
                    if (depth >= 7 || SkipDirs.Contains(di.Name)) continue;
                    if (excluded.Any(x => di.FullName.StartsWith(x, StringComparison.OrdinalIgnoreCase))) continue;
                    Walk(di.FullName, depth + 1, false, excluded, files, projects);
                }
                else if (e is FileInfo fi && files.Count < MaxFiles)
                {
                    var item = MakeFile(fi);
                    if (item != null) files.Add(item);
                }
            }
            catch { }
        }
    }

    // ---------------- Öğe oluşturma / sınıflandırma ----------------
    private static readonly string[] Doc = { ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".rtf", ".odt", ".ods", ".odp", ".csv", ".md", ".epub" };
    private static readonly string[] Img = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".svg", ".tif", ".tiff", ".ico", ".heic", ".psd", ".ai", ".raw" };
    private static readonly string[] Vid = { ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".m4v" };
    private static readonly string[] Aud = { ".mp3", ".wav", ".flac", ".aac", ".ogg", ".m4a", ".wma" };
    private static readonly string[] Arc = { ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".iso", ".cab" };
    private static readonly string[] Code = { ".cs", ".js", ".ts", ".tsx", ".py", ".java", ".cpp", ".c", ".h", ".json", ".xml", ".html", ".css", ".sql", ".ps1", ".bat", ".sh", ".yml", ".yaml", ".xaml" };

    public static MogItem? MakeFile(FileInfo fi)
    {
        var ext = fi.Extension.ToLowerInvariant();
        if (TempExt.Contains(ext) || fi.Name.StartsWith("~$") || fi.Name.StartsWith(".")) return null;
        if (PathGuard.IsSensitive(fi.FullName)) return null;
        var item = new MogItem
        {
            Id = "file:" + fi.FullName.ToLowerInvariant(), Kind = ItemKind.File, Name = fi.Name, Path = fi.FullName, SizeBytes = fi.Length,
            Modified = fi.LastWriteTime > fi.CreationTime ? fi.LastWriteTime : fi.CreationTime, IconKey = fi.FullName
        };
        item.FileCat = Classify(fi, ext, item);
        item.Category = CategoryName(item.FileCat);
        return item;
    }

    private static FileCategory Classify(FileInfo fi, string ext, MogItem item) => ClassifyCore(fi, ext, item, ref _exeProbes);

    private static FileCategory ClassifyCore(FileInfo fi, string ext, MogItem item, ref int probes)
    {
        var n = Path.GetFileNameWithoutExtension(fi.Name).ToLowerInvariant();
        if (Doc.Contains(ext)) return FileCategory.Document;
        if (Img.Contains(ext)) return FileCategory.Image;
        if (Vid.Contains(ext)) return FileCategory.Video;
        if (Aud.Contains(ext)) return FileCategory.Audio;
        if (Code.Contains(ext)) return FileCategory.Code;
        if (Arc.Contains(ext))
        {
            if (ext == ".zip" && fi.Length < 4_000_000_000 && Interlocked.Increment(ref probes) < 400) PeekZip(fi, item);
            return FileCategory.Archive;
        }
        if (ext is ".exe" or ".msi" or ".msix" or ".appx" or ".msixbundle" or ".appxbundle")
        {
            if (Regex.IsMatch(n, @"^unins\d*|uninstall|kald[iı]r")) return FileCategory.Uninstaller;
            if (ext != ".exe" || Regex.IsMatch(n, @"setup|install|kurulum|yükle|[-_ ]x(64|86)|win(32|64)|webinstall|bootstrap")) return FileCategory.Installer;
            if (Interlocked.Increment(ref probes) < 1500)
            {
                try
                {
                    var vi = FileVersionInfo.GetVersionInfo(fi.FullName);
                    var s = $"{vi.FileDescription} {vi.ProductName} {vi.InternalName}".ToLowerInvariant();
                    if (Regex.IsMatch(s, @"setup|install|yükleyici|kurulum")) return FileCategory.Installer;
                    if (Regex.IsMatch(s, @"uninstall")) return FileCategory.Uninstaller;
                }
                catch { }
            }
            item.Subtype = "Taşınabilir uygulama";
            return FileCategory.Other;
        }
        if (ext == "")
        {
            var t = Sniff(fi.FullName);
            if (t != null) { item.Subtype = t; }
        }
        return FileCategory.Other;
    }

    private static void PeekZip(FileInfo fi, MogItem item)
    {
        try
        {
            using var z = ZipFile.OpenRead(fi.FullName);
            var names = z.Entries.Take(400).Select(e => e.FullName.ToLowerInvariant()).ToList();
            if (names.Any(x => x.EndsWith(".sln") || x.EndsWith(".csproj") || x.EndsWith("package.json") || x.EndsWith("pom.xml") || x.EndsWith("requirements.txt") || x.Contains(".git/")))
                item.Subtype = "Proje arşivi";
            else if (names.Any(x => x.EndsWith(".msi") || Regex.IsMatch(x, @"(^|/)(setup|install)[^/]*\.exe$")))
                item.Subtype = "Kurulum paketi";
            else if (names.Count > 0 && names.All(x => x.EndsWith(".jpg") || x.EndsWith(".png") || x.EndsWith("/") || x.EndsWith(".jpeg")))
                item.Subtype = "Görsel arşivi";
        }
        catch { }
    }

    private static string? Sniff(string path)
    {
        try
        {
            using var fs = File.OpenRead(path);
            var b = new byte[8]; int n = fs.Read(b, 0, 8);
            if (n >= 4 && b[0] == 0x25 && b[1] == 0x50 && b[2] == 0x44 && b[3] == 0x46) return "PDF belgesi";
            if (n >= 2 && b[0] == 0x50 && b[1] == 0x4B) return "ZIP tabanlı dosya";
            if (n >= 2 && b[0] == 0x4D && b[1] == 0x5A) return "Çalıştırılabilir";
            if (n >= 3 && b[0] == 0xFF && b[1] == 0xD8) return "JPEG görsel";
            if (n >= 4 && b[0] == 0x89 && b[1] == 0x50) return "PNG görsel";
        }
        catch { }
        return null;
    }

    public static string CategoryName(FileCategory c) => c switch
    {
        FileCategory.Document => "Belgeler", FileCategory.Image => "Görseller", FileCategory.Video => "Videolar", FileCategory.Audio => "Müzik",
        FileCategory.Archive => "Arşiv", FileCategory.Installer => "Kurulum", FileCategory.Uninstaller => "Kaldırıcı", FileCategory.Code => "Kod", _ => "Diğer"
    };

    // ---------------- Proje algılama ----------------
    private static string? DetectProject(FileSystemInfo[] entries)
    {
        var files = entries.OfType<FileInfo>().Select(f => f.Name.ToLowerInvariant()).ToList();
        var dirs = entries.OfType<DirectoryInfo>().Select(d => d.Name.ToLowerInvariant()).ToList();
        bool HasExt(string e) => files.Any(f => f.EndsWith(e));
        if (HasExt(".uproject")) return "Unreal";
        if (dirs.Contains("projectsettings") && dirs.Contains("assets")) return "Unity";
        if (files.Contains("project.godot")) return "Godot";
        if (files.Contains("pubspec.yaml")) return "Mobil";
        if (files.Contains("package.json"))
        {
            try
            {
                var pj = File.ReadAllText(entries.First(e => e.Name.Equals("package.json", StringComparison.OrdinalIgnoreCase)).FullName).ToLowerInvariant();
                if (pj.Contains("react-native") || pj.Contains("\"expo\"") || pj.Contains("capacitor")) return "Mobil";
                if (Regex.IsMatch(pj, "\"(react|next|vue|nuxt|svelte|@angular/core|vite|astro)\"")) return "Web";
            }
            catch { }
            return "Node.js";
        }
        if (HasExt(".sln") || HasExt(".csproj") || HasExt(".vbproj") || HasExt(".fsproj")) return ".NET";
        if (files.Contains("build.gradle") || files.Contains("build.gradle.kts") || files.Contains("pom.xml"))
            return dirs.Contains("app") && (files.Contains("settings.gradle") || files.Contains("settings.gradle.kts")) ? "Mobil" : "Java";
        if (files.Contains("cargo.toml")) return "Rust";
        if (files.Contains("go.mod")) return "Go";
        if (files.Contains("cmakelists.txt")) return "C/C++";
        if (files.Contains("pyproject.toml") || files.Contains("requirements.txt") || files.Contains("setup.py"))
        {
            try
            {
                var req = entries.FirstOrDefault(e => e.Name.Equals("requirements.txt", StringComparison.OrdinalIgnoreCase));
                if (req != null && Regex.IsMatch(File.ReadAllText(req.FullName).ToLowerInvariant(), "torch|tensorflow|openai|transformers|keras|langchain|scikit")) return "AI";
            }
            catch { }
            return "Python";
        }
        if (dirs.Contains(".git") && files.Count > 0) return "Git";
        if (HasExt(".ipynb")) return "AI";
        return null;
    }

    private static MogItem MakeProject(string dir, string type, FileSystemInfo[] entries)
    {
        var di = new DirectoryInfo(dir);
        var newest = entries.Where(e => !e.Name.StartsWith(".")).Select(e => e.LastWriteTime).DefaultIfEmpty(di.LastWriteTime).Max();
        var cat = type switch { "Web" or "Node.js" => "Web", "Mobil" => "Mobil", "Unity" or "Unreal" or "Godot" => "Oyun", "AI" => "AI", _ => "Masaüstü / Araç" };
        return new MogItem
        {
            Id = "project:" + dir.ToLowerInvariant(), Kind = ItemKind.Project, Name = di.Name, Path = dir, Launch = dir, Subtype = type, Category = cat,
            Modified = newest, IconKey = dir
        };
    }

    // ---------------- Sürüm ilişkilendirme ----------------
    private static readonly Regex[] VerPatterns =
    {
        new(@"\s*\(\d+\)$"), new(@"[-_ ]*v?\d+(\.\d+){1,3}$"), new(@"[-_ ]*v\d+$"), new(@"[-_ ]*\d{4}[-_]\d{2}[-_]\d{2}$"),
        new(@"[-_ ]*(final|copy|kopya|yeni|new|son|backup|bak|old|eski)\d*$"), new(@"[-_ ]+\d+$")
    };

    public static string FamilyKey(string name)
    {
        var s = Path.GetFileNameWithoutExtension(name).ToLowerInvariant().Trim();
        for (int pass = 0; pass < 3; pass++)
            foreach (var r in VerPatterns) s = r.Replace(s, "").Trim(' ', '-', '_', '.');
        return s;
    }

    private static void Link(List<MogItem> files, List<MogItem> projects)
    {
        var installed = new List<string>();
        try { installed = App.Ctx.Catalog.Apps.Select(a => a.Name.ToLowerInvariant()).Where(n => n.Length >= 4).ToList(); } catch { }

        foreach (var g in files.Where(f => f.FileCat is FileCategory.Installer or FileCategory.Archive or FileCategory.Document or FileCategory.Uninstaller)
                               .GroupBy(f => FamilyKey(f.Name) + "|" + f.FileCat).Where(g => g.Key.Length > 4))
        {
            var cnt = g.Count();
            foreach (var f in g) { f.Family = g.Key; f.FamilyCount = cnt; }
        }
        foreach (var f in files.Where(f => f.FileCat == FileCategory.Installer))
        {
            var key = FamilyKey(f.Name).Replace("setup", "").Replace("installer", "").Replace("install", "").Trim(' ', '-', '_');
            if (key.Length < 4) continue;
            var app = installed.FirstOrDefault(a => a.Contains(key) || key.Contains(a));
            if (app != null) f.RelatedApp = app;
        }
        foreach (var g in projects.GroupBy(p => FamilyKey(p.Name)))
        {
            var cnt = g.Count();
            foreach (var p in g) { p.Family = g.Key; p.FamilyCount = cnt; }
        }
    }

    public List<MogItem> RelatedVersions(MogItem it)
    {
        lock (_l)
        {
            if (string.IsNullOrEmpty(it.Family)) return new() { it };
            return (it.Kind == ItemKind.Project ? _projects : _files).Where(f => f.Family == it.Family).OrderByDescending(f => f.Modified).ToList();
        }
    }

    // ---------------- Dosya değişikliği takibi ----------------
    private void StartWatching(IReadOnlyList<string> roots)
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        foreach (var r in roots.Where(Directory.Exists))
        {
            try
            {
                var w = new FileSystemWatcher(r) { IncludeSubdirectories = true, InternalBufferSize = 65536, NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime };
                w.Created += (_, e) => Enqueue(e.FullPath);
                w.Changed += (_, e) => Enqueue(e.FullPath);
                w.Deleted += (_, e) => Remove(e.FullPath);
                w.Renamed += (_, e) => { Remove(e.OldFullPath); Enqueue(e.FullPath); };
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { AppPaths.Log_("watch: " + ex.Message); }
        }
        _pendingTimer ??= new Timer(_ => ProcessPending(), null, Timeout.Infinite, Timeout.Infinite);
    }

    private void Enqueue(string path)
    {
        if (PathGuard.IsSensitive(path) || SkipDirs.Any(s => path.Contains("\\" + s + "\\", StringComparison.OrdinalIgnoreCase))) return;
        _pending[path] = 0;
        _pendingTimer?.Change(900, Timeout.Infinite);
    }

    private void Remove(string path)
    {
        bool removed;
        lock (_l)
        {
            var id = "file:" + path.ToLowerInvariant();
            removed = _files.RemoveAll(f => f.Id == id) > 0;
            removed |= _projects.RemoveAll(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) > 0;
        }
        if (removed) Changed?.Invoke();
    }

    private void ProcessPending()
    {
        var paths = _pending.Keys.ToList();
        _pending.Clear();
        bool any = false;
        foreach (var p in paths)
        {
            try
            {
                if (!File.Exists(p)) continue;
                var fi = new FileInfo(p);
                var item = MakeFile(fi);
                if (item == null) continue;
                bool isNew = false;
                lock (_l)
                {
                    var idx = _files.FindIndex(f => f.Id == item.Id);
                    if (idx >= 0) { var o = _files[idx]; o.SizeBytes = item.SizeBytes; o.Modified = item.Modified; }
                    else if (_files.Count < MaxFiles) { _files.Add(item); isNew = true; }
                }
                any = true;
                if (isNew) FileAdded?.Invoke(item);
            }
            catch { }
        }
        if (any) Changed?.Invoke();
    }
}
