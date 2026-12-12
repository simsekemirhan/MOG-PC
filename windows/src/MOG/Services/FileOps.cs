using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.VisualBasic.FileIO;
using Microsoft.Win32;
using MOG.Models;
using VBFileSystem = Microsoft.VisualBasic.FileIO.FileSystem;

namespace MOG.Services;

/// <summary>İşlem geçmişi ve geri alma (kullanıcı ve yapay zekâ işlemleri için ortak).</summary>
public sealed class ActionHistory
{
    public ObservableCollection<ActionRecord> Items { get; } = new();

    public void Load()
    {
        try
        {
            if (!File.Exists(AppPaths.History)) return;
            var list = JsonSerializer.Deserialize<List<ActionRecord>>(File.ReadAllText(AppPaths.History)) ?? new();
            foreach (var r in list.OrderByDescending(r => r.Time).Take(200)) Items.Add(r);
        }
        catch { }
    }

    private void Persist()
    {
        try { File.WriteAllText(AppPaths.History, JsonSerializer.Serialize(Items.Take(200).ToList())); } catch { }
    }

    public ActionRecord Add(string kind, string description, string from, string to, string source = "Kullanıcı")
    {
        var r = new ActionRecord { Kind = kind, Description = description, From = from, To = to, Source = source };
        void Do() { Items.Insert(0, r); Persist(); }
        if (Application.Current.Dispatcher.CheckAccess()) Do(); else Application.Current.Dispatcher.Invoke(Do);
        return r;
    }

    public ActionRecord? LastUndoable() => Items.FirstOrDefault(i => !i.Undone);

    public (bool ok, string message) Undo(ActionRecord r)
    {
        try
        {
            switch (r.Kind)
            {
                case "Move":
                case "Rename":
                    if (File.Exists(r.From) || Directory.Exists(r.From)) return (false, "Özgün konumda aynı adlı öğe var.");
                    Directory.CreateDirectory(Path.GetDirectoryName(r.From)!);
                    if (File.Exists(r.To)) File.Move(r.To, r.From);
                    else if (Directory.Exists(r.To)) Directory.Move(r.To, r.From);
                    else return (false, "Öğe artık bulunamıyor.");
                    break;
                case "CreateFolder":
                    if (Directory.Exists(r.To))
                    {
                        if (Directory.EnumerateFileSystemEntries(r.To).Any()) return (false, "Klasör boş değil; geri alınmadı.");
                        Directory.Delete(r.To);
                    }
                    break;
                case "CreateFile":
                case "Copy":
                    if (File.Exists(r.To)) VBFileSystem.DeleteFile(r.To, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    else if (Directory.Exists(r.To)) VBFileSystem.DeleteDirectory(r.To, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                    break;
                default: return (false, "Bu işlem geri alınamaz.");
            }
            r.Undone = true;
            Persist();
            return (true, "Geri alındı: " + r.Description);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}

public sealed record NewEntry(string Name, string Ext, string? Template, byte[]? Data);

/// <summary>Klasik masaüstü "Yeni" menüsü, kopyala/kes/yapıştır, sil — gerçek dosya sistemi işlemleri.</summary>
public static class FileOps
{
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string src, StringBuilder buf, int size, IntPtr reserved);

    private static List<NewEntry>? _newEntries;
    private static readonly string[] Wanted = { ".txt", ".docx", ".xlsx", ".pptx", ".rtf", ".zip", ".bmp", ".pub", ".vsdx", ".accdb" };

    private static string Resolve(string? s, string fallback)
    {
        if (string.IsNullOrWhiteSpace(s)) return fallback;
        if (s.StartsWith("@"))
        {
            var sb = new StringBuilder(260);
            if (SHLoadIndirectString(s, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0) return sb.ToString();
            return fallback;
        }
        return s;
    }

    /// <summary>Registry'deki gerçek ShellNew kayıtlarından "Yeni" menüsü öğeleri.</summary>
    public static List<NewEntry> GetNewEntries()
    {
        if (_newEntries != null) return _newEntries;
        var list = new List<NewEntry>();
        try
        {
            foreach (var ext in Wanted)
            {
                using var k = Registry.ClassesRoot.OpenSubKey(ext);
                if (k == null) continue;
                var cands = new List<RegistryKey>();
                var sn = k.OpenSubKey("ShellNew"); if (sn != null) cands.Add(sn);
                foreach (var child in k.GetSubKeyNames()) { var c = k.OpenSubKey(child + "\\ShellNew"); if (c != null) cands.Add(c); }
                foreach (var c in cands)
                {
                    string? tmpl = c.GetValue("FileName") as string;
                    byte[]? data = c.GetValue("Data") as byte[];
                    bool nul = c.GetValue("NullFile") != null;
                    if (!nul && tmpl == null && data == null) continue;
                    var progid = k.GetValue("") as string;
                    string typeName = ext;
                    if (!string.IsNullOrEmpty(progid))
                    {
                        using var pk = Registry.ClassesRoot.OpenSubKey(progid);
                        typeName = Resolve(pk?.GetValue("FriendlyTypeName") as string, pk?.GetValue("") as string ?? ext);
                    }
                    var name = Resolve(c.GetValue("ItemName") as string, typeName);
                    if (ext == ".txt") name = "Metin Belgesi";
                    if (ext == ".zip") name = "Sıkıştırılmış (ZIP) Klasör";
                    if (ext == ".docx" && !name.Contains("Word")) name = "Word Belgesi";
                    if (ext == ".xlsx" && !name.Contains("Excel")) name = "Excel Çalışma Sayfası";
                    if (ext == ".pptx" && !name.Contains("PowerPoint")) name = "PowerPoint Sunusu";
                    if (!list.Any(x => x.Ext == ext)) list.Add(new NewEntry(name.Replace("%s", "").Trim(), ext, tmpl, data));
                    break;
                }
            }
        }
        catch (Exception ex) { AppPaths.Log_("shellnew: " + ex.Message); }
        if (!list.Any(x => x.Ext == ".txt")) list.Insert(0, new NewEntry("Metin Belgesi", ".txt", null, Array.Empty<byte>()));
        if (!list.Any(x => x.Ext == ".zip")) list.Add(new NewEntry("Sıkıştırılmış (ZIP) Klasör", ".zip", null, new byte[] { 0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }));
        _newEntries = list;
        return list;
    }

    public static string UniquePath(string dir, string name, string ext)
    {
        var p = Path.Combine(dir, name + ext);
        int i = 2;
        while (File.Exists(p) || Directory.Exists(p)) p = Path.Combine(dir, $"{name} ({i++}){ext}");
        return p;
    }

    public static string? CreateFolder(string dir, string name)
    {
        var p = UniquePath(dir, name, "");
        Directory.CreateDirectory(p);
        App.Ctx.History.Add("CreateFolder", $"Klasör oluşturuldu: {Path.GetFileName(p)}", "", p);
        return p;
    }

    public static string? CreateFile(NewEntry e, string dir, string name)
    {
        var p = UniquePath(dir, name, e.Ext);
        if (e.Template != null)
        {
            var cands = new List<string>();
            if (Path.IsPathRooted(e.Template)) cands.Add(e.Template);
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Templates), e.Template));
            cands.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "ShellNew", e.Template));
            var src = cands.FirstOrDefault(File.Exists);
            if (src != null) File.Copy(src, p);
            else if (e.Data != null) File.WriteAllBytes(p, e.Data);
            else return null;
        }
        else File.WriteAllBytes(p, e.Data ?? Array.Empty<byte>());
        App.Ctx.History.Add("CreateFile", $"Dosya oluşturuldu: {Path.GetFileName(p)}", "", p);
        return p;
    }

    public static string? CreateShortcut(string dir, string targetPath)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell")!;
            dynamic sh = Activator.CreateInstance(type)!;
            var lnk = UniquePath(dir, Path.GetFileNameWithoutExtension(targetPath) + " - Kısayol", ".lnk");
            dynamic s = sh.CreateShortcut(lnk);
            s.TargetPath = targetPath;
            s.WorkingDirectory = Path.GetDirectoryName(targetPath) ?? "";
            s.Save();
            App.Ctx.History.Add("CreateFile", $"Kısayol oluşturuldu: {Path.GetFileName(lnk)}", "", lnk);
            return lnk;
        }
        catch (Exception ex) { AppPaths.Log_("shortcut: " + ex.Message); return null; }
    }

    // ---- Pano ----
    public static void CopyToClipboard(IEnumerable<string> paths, bool cut)
    {
        var sc = new StringCollection();
        foreach (var p in paths) sc.Add(p);
        if (sc.Count == 0) return;
        var d = new DataObject();
        d.SetFileDropList(sc);
        d.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
        Clipboard.SetDataObject(d, true);
    }

    public static bool CanPaste() { try { return Clipboard.ContainsFileDropList(); } catch { return false; } }

    public static int Paste(string destDir)
    {
        int n = 0;
        try
        {
            if (!Clipboard.ContainsFileDropList()) return 0;
            bool cut = false;
            if (Clipboard.GetDataObject()?.GetData("Preferred DropEffect") is MemoryStream ms)
            {
                var b = new byte[4]; ms.Position = 0; ms.Read(b, 0, 4); cut = (BitConverter.ToInt32(b) & 2) != 0;
            }
            foreach (var src in Clipboard.GetFileDropList())
            {
                if (src == null) continue;
                bool isDir = Directory.Exists(src);
                if (!isDir && !File.Exists(src)) continue;
                var name = Path.GetFileName(src.TrimEnd('\\'));
                var dest = Path.Combine(destDir, name);
                if (string.Equals(Path.GetDirectoryName(src.TrimEnd('\\')), destDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    dest = UniquePath(destDir, Path.GetFileNameWithoutExtension(name) + (cut ? "" : " - Kopya"), isDir ? "" : Path.GetExtension(name));
                if (cut)
                {
                    if (isDir) VBFileSystem.MoveDirectory(src, dest, UIOption.AllDialogs); else VBFileSystem.MoveFile(src, dest, UIOption.AllDialogs);
                    App.Ctx.History.Add("Move", $"Taşındı: {name}", src, dest);
                }
                else
                {
                    if (isDir) VBFileSystem.CopyDirectory(src, dest, UIOption.AllDialogs); else VBFileSystem.CopyFile(src, dest, UIOption.AllDialogs);
                    App.Ctx.History.Add("Copy", $"Kopyalandı: {name}", src, dest);
                }
                n++;
            }
            if (cut && n > 0) Clipboard.Clear();
        }
        catch (Exception ex) { AppPaths.Log_("paste: " + ex.Message); }
        return n;
    }

    public static void Recycle(string path)
    {
        if (File.Exists(path)) VBFileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
        else if (Directory.Exists(path)) VBFileSystem.DeleteDirectory(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }
}
