using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;
using MOG.Models;

namespace MOG.Services;

/// <summary>Steam, Epic, Riot, Xbox, EA, Ubisoft, Battle.net ve GOG'un gerçek kurulum kayıtlarından oyunları bulur.</summary>
public static class GameScanner
{
    private static readonly string[] BadExe = { "unins", "uninst", "crash", "cleanup", "touchup", "activation", "redist", "vcredist", "dxsetup", "installer", "launcher_helper", "report", "eac", "easyanticheat", "battleye" };

    public static List<MogItem> Scan(List<MogItem> apps, List<UninstallEntry> installed)
    {
        var games = new List<MogItem>();
        void Safe(string n, Action a) { try { a(); } catch (Exception ex) { AppPaths.Log_($"games/{n}: {ex.Message}"); } }
        Safe("steam", () => Steam(games));
        Safe("epic", () => Epic(games));
        Safe("riot", () => Riot(games));
        Safe("xbox", () => Xbox(games, apps));
        Safe("ea", () => Ea(games));
        Safe("ubisoft", () => Ubisoft(games));
        Safe("battlenet", () => BattleNet(games, installed));
        Safe("gog", () => Gog(games));
        return games.GroupBy(g => g.Id).Select(g => g.First()).ToList();
    }

    private static MogItem Make(string source, string key, string name, string path, string launch, long size = 0) => new()
    {
        Id = $"game:{source.ToLowerInvariant()}:{key}", Kind = ItemKind.Game, Source = source, Name = name, Category = source,
        Path = path, Launch = launch, SizeBytes = size, Modified = SafeTime(path)
    };

    private static DateTime SafeTime(string p)
    {
        try { return Directory.Exists(p) ? Directory.GetCreationTime(p) : File.Exists(p) ? File.GetLastWriteTime(p) : DateTime.Now; } catch { return DateTime.Now; }
    }

    private static string? FindMainExe(string dir, string? hint = null)
    {
        try
        {
            if (!Directory.Exists(dir)) return null;
            var exes = Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !BadExe.Any(b => Path.GetFileName(f).ToLowerInvariant().Contains(b))).ToList();
            if (hint != null) { var h = exes.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Contains(hint, StringComparison.OrdinalIgnoreCase)); if (h != null) return h; }
            return exes.OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
        }
        catch { return null; }
    }

    // ---------------- Steam ----------------
    private static void Steam(List<MogItem> list)
    {
        var steam = (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\');
        if (string.IsNullOrEmpty(steam) || !Directory.Exists(steam)) return;
        var libs = new List<string> { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
        foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var t = File.ReadAllText(acf);
                string V(string k) => Regex.Match(t, $"\"{k}\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase).Groups[1].Value;
                var id = V("appid"); var name = V("name"); var dir = V("installdir");
                if (id == "" || name == "" || id == "228980" || name.StartsWith("Steam Linux Runtime") || name.StartsWith("Proton") || name.Contains("Steamworks")) continue;
                long.TryParse(V("SizeOnDisk"), out var size);
                var item = Make("Steam", id, name, Path.Combine(apps, "common", dir), $"steam://rungameid/{id}", size);
                // Yerel kapak önbelleği (eski ve yeni Steam düzeni)
                var cache = Path.Combine(steam, "appcache", "librarycache");
                var old = Path.Combine(cache, $"{id}_library_600x900.jpg");
                if (File.Exists(old)) item.CoverPath = old;
                else
                {
                    var sub = Path.Combine(cache, id);
                    if (Directory.Exists(sub))
                        item.CoverPath = Directory.EnumerateFiles(sub, "library_600x900*.jpg", SearchOption.AllDirectories).FirstOrDefault()
                                         ?? Directory.EnumerateFiles(sub, "header*.jpg", SearchOption.AllDirectories).FirstOrDefault();
                }
                item.CoverUrl = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_600x900.jpg|https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/header.jpg";
                item.IconKey = FindMainExe(item.Path) ?? item.Path;
                list.Add(item);
            }
        }
    }

    // ---------------- Epic ----------------
    private static void Epic(List<MogItem> list)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir, "*.item"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(f));
            var r = doc.RootElement;
            string S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
            var name = S("DisplayName"); var loc = S("InstallLocation"); var exe = S("LaunchExecutable");
            if (name == "" || exe == "" || !Directory.Exists(loc)) continue;
            if (S("AppCategories").Contains("addons")) continue;
            long size = r.TryGetProperty("InstallSize", out var sz) && sz.TryGetInt64(out var l) ? l : 0;
            var item = Make("Epic Games", S("AppName"), name, Path.Combine(loc, exe),
                $"com.epicgames.launcher://apps/{S("CatalogNamespace")}%3A{S("CatalogItemId")}%3A{S("AppName")}?action=launch&silent=true", size);
            item.IconKey = item.Path;
            list.Add(item);
        }
    }

    // ---------------- Riot ----------------
    private static void Riot(List<MogItem> list)
    {
        var pd = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var installs = Path.Combine(pd, "Riot Games", "RiotClientInstalls.json");
        var meta = Path.Combine(pd, "Riot Games", "Metadata");
        if (!File.Exists(installs) || !Directory.Exists(meta)) return;
        string? rc = null;
        using (var doc = JsonDocument.Parse(File.ReadAllText(installs)))
            foreach (var k in new[] { "rc_live", "rc_default" })
                if (doc.RootElement.TryGetProperty(k, out var v) && File.Exists(v.GetString())) { rc = v.GetString(); break; }
        if (rc == null) return;
        var names = new Dictionary<string, string> { ["valorant"] = "VALORANT", ["league_of_legends"] = "League of Legends", ["bacon"] = "Legends of Runeterra", ["lor"] = "Legends of Runeterra" };
        foreach (var d in Directory.EnumerateDirectories(meta))
        {
            var folder = Path.GetFileName(d);
            var parts = folder.Split('.');
            if (parts.Length < 2 || parts[0] == "riot_client") continue;
            var yaml = Directory.EnumerateFiles(d, "*.product_settings.yaml").FirstOrDefault();
            if (yaml == null) continue;
            var m = Regex.Match(File.ReadAllText(yaml), @"product_install_full_path:\s*""?([^""\r\n]+)""?");
            if (!m.Success || !Directory.Exists(m.Groups[1].Value.Trim())) continue;
            var product = parts[0]; var patch = parts[1];
            var item = Make("Riot Games", product, names.TryGetValue(product, out var n) ? n : product.Replace('_', ' '), m.Groups[1].Value.Trim(), rc);
            item.Arguments = $"--launch-product={product} --launch-patchline={patch}";
            item.IconKey = rc;
            item.WorkingDir = Path.GetDirectoryName(rc);
            list.Add(item);
        }
    }

    // ---------------- Xbox / Game Pass ----------------
    private static void Xbox(List<MogItem> list, List<MogItem> apps)
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var root = Path.Combine(drive.Name, "XboxGames");
            if (!Directory.Exists(root)) continue;
            foreach (var g in Directory.EnumerateDirectories(root))
            {
                var cfg = Path.Combine(g, "Content", "MicrosoftGame.config");
                if (!File.Exists(cfg)) continue;
                var x = XDocument.Load(cfg);
                var ident = x.Descendants("Identity").FirstOrDefault()?.Attribute("Name")?.Value;
                var vis = x.Descendants("ShellVisuals").FirstOrDefault();
                var name = vis?.Attribute("DefaultDisplayName")?.Value;
                if (string.IsNullOrEmpty(name) || name.StartsWith("ms-resource")) name = Path.GetFileName(g);
                var exeName = x.Descendants("Executable").FirstOrDefault()?.Attribute("Name")?.Value;
                var exe = exeName != null ? Path.Combine(g, "Content", exeName) : "";
                string launch = "";
                if (ident != null)
                {
                    var app = apps.FirstOrDefault(a => a.Launch.StartsWith("shell:AppsFolder\\" + ident + "_", StringComparison.OrdinalIgnoreCase));
                    if (app != null) launch = app.Launch;
                }
                if (launch == "") launch = exe;
                if (launch == "") continue;
                var item = Make("Xbox", ident ?? name!, name!, string.IsNullOrEmpty(exe) ? g : exe, launch);
                var logo = vis?.Attribute("StoreLogo")?.Value ?? vis?.Attribute("PublisherDisplayName")?.Value;
                var logoPath = logo != null ? Path.Combine(g, "Content", logo) : null;
                if (logoPath != null && File.Exists(logoPath)) item.CoverPath = logoPath;
                item.IconKey = launch.StartsWith("shell:") ? launch : (File.Exists(exe) ? exe : g);
                list.Add(item);
            }
        }
    }

    // ---------------- EA ----------------
    private static void Ea(List<MogItem> list)
    {
        var dirs = new List<string>();
        foreach (var rk in new[] { @"SOFTWARE\WOW6432Node\EA Games", @"SOFTWARE\EA Games", @"SOFTWARE\WOW6432Node\Electronic Arts" })
        {
            using var k = Registry.LocalMachine.OpenSubKey(rk);
            if (k == null) continue;
            foreach (var n in k.GetSubKeyNames())
            {
                using var s = k.OpenSubKey(n);
                var d = (s?.GetValue("Install Dir") ?? s?.GetValue("InstallDir")) as string;
                if (!string.IsNullOrEmpty(d)) dirs.Add(d.TrimEnd('\\'));
            }
        }
        foreach (var pf in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
        {
            var ea = Path.Combine(pf, "EA Games");
            if (Directory.Exists(ea)) dirs.AddRange(Directory.EnumerateDirectories(ea));
        }
        foreach (var d in dirs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(d);
            var exe = FindMainExe(d, name);
            if (exe == null) continue;
            list.Add(Make("EA", name.ToLowerInvariant(), name, exe, exe));
            list[^1].IconKey = exe;
        }
    }

    // ---------------- Ubisoft Connect ----------------
    private static void Ubisoft(List<MogItem> list)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs");
        if (k == null) return;
        foreach (var id in k.GetSubKeyNames())
        {
            using var s = k.OpenSubKey(id);
            var dir = (s?.GetValue("InstallDir") as string)?.Replace('/', '\\').TrimEnd('\\');
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            var item = Make("Ubisoft", id, Path.GetFileName(dir), dir, $"uplay://launch/{id}/0");
            item.IconKey = FindMainExe(dir) ?? dir;
            list.Add(item);
        }
    }

    // ---------------- Battle.net ----------------
    private static void BattleNet(List<MogItem> list, List<UninstallEntry> installed)
    {
        foreach (var u in installed.Where(i => (i.Publisher ?? "").Contains("Blizzard", StringComparison.OrdinalIgnoreCase) && !i.Name.Contains("Battle.net", StringComparison.OrdinalIgnoreCase)))
        {
            var dir = u.InstallLocation;
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
            var exe = (u.DisplayIcon != null && File.Exists(u.DisplayIcon) && !u.DisplayIcon.Contains("unins", StringComparison.OrdinalIgnoreCase)) ? u.DisplayIcon : FindMainExe(dir, u.Name);
            if (exe == null) continue;
            var item = Make("Battle.net", u.KeyName, u.Name, exe, exe);
            item.IconKey = exe;
            list.Add(item);
        }
    }

    // ---------------- GOG ----------------
    private static void Gog(List<MogItem> list)
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\GOG.com\Games");
        if (k == null) return;
        foreach (var id in k.GetSubKeyNames())
        {
            using var s = k.OpenSubKey(id);
            var name = s?.GetValue("gameName") as string; var exe = s?.GetValue("exe") as string;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(exe) || !File.Exists(exe)) continue;
            var item = Make("GOG", id, name, exe, exe);
            item.IconKey = exe;
            list.Add(item);
        }
    }

    /// <summary>Klasör boyutunu (sınırlı sayıda dosya) arka planda hesaplar.</summary>
    public static long DirSize(string dir, int maxFiles = 60000)
    {
        long total = 0; int n = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }))
            {
                total += f.Length;
                if (++n > maxFiles) break;
            }
        }
        catch { }
        return total;
    }
}
