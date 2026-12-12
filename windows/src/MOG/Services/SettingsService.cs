using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using MOG.Models;

namespace MOG.Services;

public static class AppPaths
{
    public static readonly string Data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MOG");
    public static string Settings => Path.Combine(Data, "settings.json");
    public static string History => Path.Combine(Data, "history.json");
    public static string Recovery => Path.Combine(Data, "recovery.json");
    public static string Heartbeat => Path.Combine(Data, "heartbeat.tick");
    public static string Covers => Path.Combine(Data, "covers");
    public static string Log => Path.Combine(Data, "mog.log");
    public static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string ExeDir => AppContext.BaseDirectory;
    public static string Exe => Environment.ProcessPath ?? Path.Combine(ExeDir, "MOG.exe");

    public static void Log_(string msg)
    {
        try { Directory.CreateDirectory(Data); File.AppendAllText(Log, $"{DateTime.Now:s} {msg}{Environment.NewLine}"); } catch { }
    }
}

/// <summary>Ayarlar JSON olarak %LOCALAPPDATA%\MOG altında saklanır (gecikmeli kayıt).</summary>
public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Opt = new() { WriteIndented = true, DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never };
    private readonly DispatcherTimer _saveTimer;
    public AppSettings Data { get; private set; } = new();

    public SettingsService()
    {
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
    }

    public void Load()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            if (File.Exists(AppPaths.Settings))
                Data = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings), Opt) ?? new AppSettings();
        }
        catch (Exception ex)
        {
            AppPaths.Log_("settings load: " + ex.Message);
            try { File.Copy(AppPaths.Settings, AppPaths.Settings + ".bak", true); } catch { }
            Data = new AppSettings();
        }
        if (Data.ScanRoots.Count == 0)
        {
            foreach (var f in new[] { Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic })
            {
                var p = Environment.GetFolderPath(f);
                if (!string.IsNullOrEmpty(p) && Directory.Exists(p)) Data.ScanRoots.Add(p);
            }
            var dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(dl)) Data.ScanRoots.Add(dl);
        }
    }

    public void Save() { _saveTimer.Stop(); _saveTimer.Start(); }

    public void SaveNow()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            var tmp = AppPaths.Settings + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Data, Opt));
            File.Move(tmp, AppPaths.Settings, true);
        }
        catch (Exception ex) { AppPaths.Log_("settings save: " + ex.Message); }
    }

    // --- DPAPI ile API anahtarı koruması (yalnızca bu Windows kullanıcısı çözebilir) ---
    public string? GetGeminiKey()
    {
        if (string.IsNullOrEmpty(Data.GeminiKeyProtected)) return null;
        try
        {
            var raw = ProtectedData.Unprotect(Convert.FromBase64String(Data.GeminiKeyProtected), Encoding.UTF8.GetBytes("MOG.Gemini"), DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(raw);
        }
        catch { return null; }
    }

    public void SetGeminiKey(string? key)
    {
        Data.GeminiKeyProtected = string.IsNullOrWhiteSpace(key) ? "" :
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(key.Trim()), Encoding.UTF8.GetBytes("MOG.Gemini"), DataProtectionScope.CurrentUser));
        SaveNow();
    }

    public MonitorProfile ProfileFor(string monitorId, int index)
    {
        if (!Data.Monitors.TryGetValue(monitorId, out var p))
        {
            p = new MonitorProfile { Id = monitorId, Wallpaper = index == 0 ? "preset:aurora" : index == 1 ? "preset:night" : "preset:dusk" };
            if (index > 0) { p.ShowSystem = false; p.ShowQuickAccess = true; p.ShowRecent = true; p.ShowAi = true; p.Page = "Desktop"; }
            Data.Monitors[monitorId] = p;
            Save();
        }
        return p;
    }
}
