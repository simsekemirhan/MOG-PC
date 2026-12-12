using System.Text.RegularExpressions;
using Microsoft.Win32;
using MOG.Models;

namespace MOG.Services;

public sealed record UninstallEntry(string Name, string? Publisher, string? InstallLocation, string? DisplayIcon, string? UninstallString, long SizeBytes, string KeyName);

/// <summary>Yüklü uygulamalar: Shell AppsFolder (Başlat menüsü + UWP/MSIX + kısayollar) ve Registry Uninstall kayıtları.</summary>
public static class AppScanner
{
    public static T RunSta<T>(Func<T> f)
    {
        T r = default!; Exception? ex = null;
        var t = new Thread(() => { try { r = f(); } catch (Exception e) { ex = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start(); t.Join();
        if (ex != null) throw ex;
        return r;
    }

    public static List<UninstallEntry> ReadUninstall()
    {
        var list = new List<UninstallEntry>();
        void Read(RegistryKey root, string sub)
        {
            using var k = root.OpenSubKey(sub);
            if (k == null) return;
            foreach (var name in k.GetSubKeyNames())
            {
                try
                {
                    using var s = k.OpenSubKey(name);
                    if (s == null) continue;
                    var dn = s.GetValue("DisplayName") as string;
                    if (string.IsNullOrWhiteSpace(dn)) continue;
                    if (s.GetValue("SystemComponent") is int sc && sc == 1) continue;
                    if (s.GetValue("ParentKeyName") != null) continue;
                    long kb = s.GetValue("EstimatedSize") is int e ? e : 0;
                    list.Add(new UninstallEntry(dn.Trim(), s.GetValue("Publisher") as string, (s.GetValue("InstallLocation") as string)?.Trim('"'),
                        (s.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"'), s.GetValue("UninstallString") as string, kb * 1024, name));
                }
                catch { }
            }
        }
        const string u = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";
        Read(Registry.LocalMachine, u);
        Read(Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
        Read(Registry.CurrentUser, u);
        return list.GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    }

    public static List<MogItem> ScanApps(List<UninstallEntry> installed)
    {
        var result = new List<MogItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            RunSta(() =>
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) return 0;
                dynamic shell = Activator.CreateInstance(type)!;
                dynamic folder = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic it in folder.Items())
                {
                    try
                    {
                        string name = it.Name, path = it.Path;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(path)) continue;
                        if (Regex.IsMatch(name, @"^(uninstall|kaldır)|\b(uninstall|kaldır)\b", RegexOptions.IgnoreCase)) continue;
                        string launch, iconKey; string exePath = "";
                        bool isFile = path.Length > 3 && path[1] == ':';
                        if (isFile)
                        {
                            var ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                            if (ext is not (".exe" or ".bat" or ".cmd" or ".lnk" or ".msc")) continue;
                            if (!File.Exists(path)) continue;
                            launch = path; iconKey = path; exePath = path;
                        }
                        else { launch = "shell:AppsFolder\\" + path; iconKey = launch; }
                        if (!seen.Add(path)) continue;

                        var reg = installed.FirstOrDefault(i => i.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ??
                                  installed.FirstOrDefault(i => name.Length > 4 && i.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));
                        result.Add(new MogItem
                        {
                            Id = "app:" + path.ToLowerInvariant(), Kind = ItemKind.App, Name = name, Path = exePath, Launch = launch, IconKey = iconKey,
                            Category = Categorizer.ForApp(name, reg?.Publisher), Source = isFile ? "Başlat Menüsü" : "Microsoft Store / UWP",
                            Publisher = reg?.Publisher, SizeBytes = reg?.SizeBytes ?? 0, UninstallString = reg?.UninstallString,
                            Modified = DateTime.Now
                        });
                    }
                    catch { }
                }
                return 0;
            });
        }
        catch (Exception ex) { AppPaths.Log_("app scan: " + ex.Message); }
        return result;
    }
}

public static class Categorizer
{
    private static readonly (string cat, string[] keys)[] Map =
    {
        ("Geliştirme", new[]{"visual studio","vs code","code","git","python","node","android studio","jetbrains","intellij","pycharm","rider","docker","postman","sql","powershell","terminal","wsl","unity hub","github","arduino"}),
        ("Tasarım", new[]{"photoshop","illustrator","figma","blender","premiere","after effects","gimp","inkscape","davinci","canva","lightroom","indesign","krita","affinity"}),
        ("Oyun", new[]{"steam","epic games","riot","xbox","battle.net","ea app","ea desktop","ubisoft","gog galaxy","launcher","game","oyun","minecraft"}),
        ("İletişim", new[]{"discord","teams","slack","zoom","telegram","whatsapp","skype","outlook","mail","signal","thunderbird"}),
        ("Medya", new[]{"spotify","vlc","media player","itunes","music","netflix","obs","youtube","video","film","müzik","sinema","tv","kamera","camera","photos","fotoğraf"}),
        ("Ofis", new[]{"word","excel","powerpoint","onenote","libreoffice","acrobat","notepad","not defteri","office","pdf","reader","sticky","todo"}),
        ("İnternet", new[]{"chrome","edge","firefox","opera","brave","vivaldi","browser","tarayıcı"}),
        ("Sistem", new[]{"settings","ayarlar","control panel","denetim","task manager","görev yöneticisi","registry","defender","güvenlik","device","aygıt","cmd","komut","disk","explorer","dosya gezgini","windows","hesap makinesi","calculator","snipping","ekran alıntı","recovery","bitlocker"}),
    };

    public static string ForApp(string name, string? publisher)
    {
        var n = (name + " " + publisher).ToLowerInvariant();
        foreach (var (cat, keys) in Map)
            if (keys.Any(k => n.Contains(k))) return cat;
        return "Yardımcı Programlar";
    }

    public static readonly string[] AppCategories = { "Geliştirme", "Tasarım", "Oyun", "İletişim", "Medya", "Ofis", "İnternet", "Sistem", "Yardımcı Programlar" };
}
