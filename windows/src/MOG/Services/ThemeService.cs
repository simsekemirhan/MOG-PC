using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using MOG.Native;

namespace MOG.Services;

/// <summary>Tema, vurgu rengi, panel şeffaflığı, köşe yuvarlaklığı ve simge boyutu — canlı uygulanır.</summary>
public sealed class ThemeService
{
    public static readonly string[] Themes = { "Gece", "Antrasit", "Mor" };
    public static readonly string[] AccentPresets = { "#5B8CFF", "#8B6CFF", "#2DD4BF", "#F472B6", "#FBBF24", "#34D399" };

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static SolidColorBrush B(Color c, double alpha = 1) { var b = new SolidColorBrush(Color.FromArgb((byte)(255 * alpha), c.R, c.G, c.B)); b.Freeze(); return b; }

    public void Apply()
    {
        var s = App.Ctx.Settings.Data;
        var r = Application.Current.Resources;
        Color bg, panel, card, border, text, muted;
        switch (s.Theme)
        {
            case "Antrasit": bg = C("#0E0F13"); panel = C("#1A1C22"); card = C("#262932"); border = C("#3A3F4C"); text = C("#ECEEF4"); muted = C("#9AA1B3"); break;
            case "Mor": bg = C("#0F0A22"); panel = C("#1C1440"); card = C("#2A1F5C"); border = C("#4B3C94"); text = C("#F1ECFF"); muted = C("#A99FD6"); break;
            default: bg = C("#080D24"); panel = C("#111A3F"); card = C("#1A2656"); border = C("#33417F"); text = C("#EAF0FF"); muted = C("#93A0C8"); break;
        }
        var accent = C(s.Accent);
        r["BgBrush"] = B(bg);
        r["PanelBrush"] = B(panel, Math.Clamp(s.PanelOpacity, 0.3, 1));
        r["PanelSolidBrush"] = B(panel);
        r["CardBrush"] = B(card, 0.55);
        r["CardHoverBrush"] = B(card, 0.9);
        r["BorderBrushSoft"] = B(border, 0.45);
        r["BarBrush"] = B(bg, Math.Clamp(s.PanelOpacity + 0.14, 0.4, 0.97));
        r["MenuBrush"] = B(Blend(panel, bg, 0.35), 0.98);
        r["TextBrush"] = B(text);
        r["MutedBrush"] = B(muted);
        r["AccentBrush"] = B(accent);
        r["AccentSoftBrush"] = B(accent, 0.28);
        r["AccentBorderBrush"] = B(accent, 0.8);
        r["HoverBrush"] = B(Colors.White, 0.08);
        r["PressBrush"] = B(Colors.White, 0.14);
        r["Violet"] = B(C("#8B6CFF"));
        r["Success"] = B(C("#34D399"));
        r["Danger"] = B(C("#F87171"));
        r["PanelRadius"] = new CornerRadius(s.CornerRadius);
        r["InnerRadius"] = new CornerRadius(Math.Max(4, s.CornerRadius - 5));
        r["ItemIconSize"] = s.IconSize;
        r["ItemCellWidth"] = s.IconSize + 36;
    }

    private static Color Blend(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R * (1 - t) + b.R * t), (byte)(a.G * (1 - t) + b.G * t), (byte)(a.B * (1 - t) + b.B * t));

    public static void DarkTitle(IntPtr hwnd) { int v = 1; W.DwmSetWindowAttribute(hwnd, W.DWMWA_USE_IMMERSIVE_DARK_MODE, ref v, 4); }
}

/// <summary>GitHub Releases üzerinden otomatik güncelleme (Inno Setup sessiz kurulum).</summary>
public static class UpdateService
{
    private static readonly HttpClient Http = CreateClient();
    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("MOG-Updater/1.0");
        return c;
    }

    public static string CurrentVersion => (typeof(UpdateService).Assembly.GetName().Version ?? new Version(1, 0)).ToString(3);

    private static (string repo, string pattern) Config()
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppPaths.ExeDir, "mog.config.json")));
            return (doc.RootElement.GetProperty("updateRepository").GetString() ?? "", doc.RootElement.GetProperty("setupAssetPattern").GetString() ?? "MOG-Setup");
        }
        catch { return ("", "MOG-Setup"); }
    }

    /// <summary>Yeni sürüm varsa (sürüm, indirme adresi) döner.</summary>
    public static async Task<(bool configured, string? version, string? url, string message)> CheckAsync()
    {
        var (repo, pattern) = Config();
        if (string.IsNullOrWhiteSpace(repo) || repo.StartsWith("OWNER/")) return (false, null, null, "Güncelleme deposu yapılandırılmadı (mog.config.json → updateRepository).");
        try
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest"));
            var tag = (doc.RootElement.GetProperty("tag_name").GetString() ?? "").TrimStart('v', 'V');
            if (!Version.TryParse(tag, out var latest) || !Version.TryParse(CurrentVersion, out var cur)) return (true, null, null, "Sürüm bilgisi okunamadı.");
            if (latest <= cur) return (true, null, null, $"Güncelsiniz (v{CurrentVersion}).");
            foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
            {
                var n = a.GetProperty("name").GetString() ?? "";
                if (n.Contains(pattern, StringComparison.OrdinalIgnoreCase) && n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    return (true, tag, a.GetProperty("browser_download_url").GetString(), $"Yeni sürüm: v{tag}");
            }
            return (true, tag, null, "Sürüm var ama kurulum dosyası bulunamadı.");
        }
        catch (Exception ex) { return (true, null, null, "Güncelleme denetimi başarısız: " + ex.Message); }
    }

    public static async Task<bool> DownloadAndInstallAsync(string url)
    {
        try
        {
            var tmp = Path.Combine(Path.GetTempPath(), "MOG-Setup-update.exe");
            await using (var s = await Http.GetStreamAsync(url))
            await using (var f = File.Create(tmp)) await s.CopyToAsync(f);
            Process.Start(new ProcessStartInfo(tmp, "/SILENT /CLOSEAPPLICATIONS /RESTARTAPPLICATIONS") { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) { AppPaths.Log_("update: " + ex.Message); return false; }
    }
}
