using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Threading;
using MOG.Models;
using MOG.Native;
using MOG.Services;
using MOG.ViewModels;
using MOG.Views;

namespace MOG;

/// <summary>Tüm servislerin ortak kapsayıcısı.</summary>
public sealed class MogContext
{
    public SettingsService Settings { get; } = new();
    public MonitorService Monitors { get; } = new();
    public WindowTracker Windows { get; } = new();
    public ShellIntegration Shell { get; } = new();
    public AudioService Audio { get; } = new();
    public SystemMetrics Metrics { get; } = new();
    public ConnectivityService Connectivity { get; } = new();
    public MediaService Media { get; } = new();
    public WeatherService Weather { get; } = new();
    public CatalogService Catalog { get; } = new();
    public ActionHistory History { get; } = new();
    public GeminiService Gemini { get; } = new();
    public ThemeService Theme { get; } = new();
    public AltTabService AltTab { get; } = new();
    public MainViewModel Main { get; set; } = null!;
    public List<MonitorHost> Hosts { get; } = new();
    public BarController Bars { get; set; } = null!;
    public bool Exiting { get; set; }

    public void ExitToClassic(bool confirm)
    {
        if (Exiting) return;
        if (confirm)
        {
            _ = Dialogs.ConfirmAsync("Klasik masaüstüne dön", "MOG kapatılacak; Windows masaüstü simgeleri ve görev çubuğu eski haline getirilecek. Devam edilsin mi?", "Klasik masaüstüne dön")
                .ContinueWith(t => { if (t.Result) Application.Current.Dispatcher.BeginInvoke(new Action(() => ExitToClassic(false))); });
            return;
        }
        Exiting = true;
        App.Instance.Quit();
    }
}

/// <summary>Bir monitöre ait masaüstü + üst çubuk + alt çubuk penceresi.</summary>
public sealed class MonitorHost
{
    public MonitorInfo Info { get; init; } = null!;
    public MonitorViewModel Vm { get; init; } = null!;
    public DesktopWindow Desktop { get; init; } = null!;
    public TopBarWindow Top { get; init; } = null!;
    public BottomBarWindow Bottom { get; init; } = null!;
    public void Close()
    {
        Vm.Detach();
        foreach (Window w in new Window[] { Top, Bottom, Desktop }) { try { w.Close(); } catch { } }
    }
}

public partial class App : Application
{
    public static MogContext Ctx { get; private set; } = null!;
    public static App Instance => (App)Current;
    private Mutex? _mutex;
    private System.Windows.Forms.NotifyIcon? _tray;
    private readonly Queue<DateTime> _errors = new();
    private AltTabController? _altTab;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Contains("--restore")) { ShellIntegration.EmergencyRestore(); Shutdown(); return; }
        _mutex = new Mutex(true, "Local\\MOG.SingleInstance", out bool first);
        if (!first) { Shutdown(); return; }

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => { AppPaths.Log_("FATAL: " + a.ExceptionObject); try { Ctx?.Shell.RestoreAll(); } catch { } };
        SessionEnding += (_, _) => { try { Ctx.Shell.RestoreAll(); } catch { } };

        Ctx = new MogContext();
        Ctx.Settings.Load();
        Ctx.Theme.Apply();
        Ctx.History.Load();
        Ctx.Monitors.Refresh();
        Ctx.Audio.Initialize();
        Ctx.Metrics.Start();
        Ctx.Connectivity.Initialize();
        Ctx.Media.Initialize();
        Ctx.Windows.Start();
        Ctx.Weather.Start();
        Ctx.Main = new MainViewModel(Ctx);
        Ctx.Bars = new BarController(Ctx);
        ShellIntegration.SetAutostart(Ctx.Settings.Data.Autostart);

        Ctx.Shell.Start(() => Dispatcher.BeginInvoke(new Action(() => Ctx.ExitToClassic(false))));
        Ctx.Monitors.Changed += () => Dispatcher.BeginInvoke(new Action(BuildHosts));
        BuildHosts();
        BuildTray();

        _altTab = new AltTabController(Ctx);
        Ctx.AltTab.Enabled = Ctx.Settings.Data.UseMogAltTab;
        Ctx.AltTab.Install();

        // Pencereler görünür olduktan SONRA entegrasyon adımları uygulanır (siyah ekran riski yok).
        Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(async () =>
        {
            await Task.Delay(700);
            VerifyAndIntegrate();
            await Ctx.Catalog.RefreshAllAsync();
            _ = Ctx.Main.Chat.InitAsync();
            Ctx.Main.RebuildTaskbar();
            Ctx.Main.RaiseDataChanged();
        }));
    }

    /// <summary>Çubuklar ve masaüstü doğrulanırsa orijinal simgeleri/görev çubuğunu gizler.</summary>
    public void VerifyAndIntegrate()
    {
        bool ok = Ctx.Hosts.Count > 0 && Ctx.Hosts.All(h => h.Desktop.IsVisible && h.Desktop.IsLoaded && h.Bottom.IsLoaded && h.Top.IsLoaded);
        if (!ok) { AppPaths.Log_("doğrulama başarısız: orijinal masaüstüne dokunulmadı"); Ctx.Main.ShowToast("MOG pencereleri doğrulanamadı; Windows masaüstü korunuyor."); return; }
        var s = Ctx.Settings.Data;
        if (s.HideDesktopIcons) Ctx.Shell.HideDesktopIcons();
        if (!s.FirstRunDone) { s.HideWindowsTaskbar = true; s.FirstRunDone = true; Ctx.Settings.Save(); Ctx.Main.ShowToast("Windows görev çubuğu otomatik gizlemeye alındı. Ayarlar'dan geri alınabilir."); }
        if (s.HideWindowsTaskbar) Ctx.Shell.SetWindowsTaskbarAutoHide(true);
    }

    public void BuildHosts()
    {
        foreach (var h in Ctx.Hosts) h.Close();
        Ctx.Hosts.Clear();
        Ctx.Monitors.Refresh();
        foreach (var m in Ctx.Monitors.Monitors)
        {
            var profile = Ctx.Settings.ProfileFor(m.Id, m.Index);
            var vm = new MonitorViewModel(m, profile, Ctx.Main);
            var desktop = new DesktopWindow(vm);
            var top = new TopBarWindow(vm);
            var bottom = new BottomBarWindow(vm);
            Ctx.Hosts.Add(new MonitorHost { Info = m, Vm = vm, Desktop = desktop, Top = top, Bottom = bottom });
            desktop.Show();
            top.ShowBar();
            bottom.ShowBar();
        }
        Ctx.Bars.Reset();
        Ctx.Main.RaiseDataChanged();
        if (Ctx.Shell.IconsHidden) Dispatcher.BeginInvoke(new Action(() => Ctx.Shell.HideDesktopIcons()), DispatcherPriority.ApplicationIdle);
    }

    private void BuildTray()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
            using var br = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(91, 140, 255), Color.FromArgb(139, 108, 255), 45f);
            using var path = new GraphicsPath();
            path.AddArc(0, 0, 10, 10, 180, 90); path.AddArc(22, 0, 10, 10, 270, 90); path.AddArc(22, 22, 10, 10, 0, 90); path.AddArc(0, 22, 10, 10, 90, 90); path.CloseFigure();
            g.FillPath(br, path);
            using var f = new Font("Segoe UI", 15, System.Drawing.FontStyle.Bold, GraphicsUnit.Pixel);
            g.DrawString("M", f, Brushes.White, new RectangleF(0, 4, 32, 26), new StringFormat { Alignment = StringAlignment.Center });
        }
        var icon = Icon.FromHandle(bmp.GetHicon());
        var menu = new System.Windows.Forms.ContextMenuStrip();
        menu.Items.Add("MOG Ayarları", null, (_, _) => Dispatcher.BeginInvoke(new Action(() => SettingsWindow.ShowSingleton())));
        menu.Items.Add("Masaüstünü göster (Win+D)", null, (_, _) => W.KeyPress((byte)W.VK_LWIN, (byte)'D'));
        menu.Items.Add("Windows Alt+Tab'ı kullan / MOG Alt+Tab", null, (_, _) => Dispatcher.BeginInvoke(new Action(() =>
        {
            Ctx.Settings.Data.UseMogAltTab = !Ctx.Settings.Data.UseMogAltTab; Ctx.AltTab.Enabled = Ctx.Settings.Data.UseMogAltTab; Ctx.Settings.Save();
            Ctx.Main.ShowToast(Ctx.AltTab.Enabled ? "MOG Alt+Tab açık" : "Standart Windows Alt+Tab açık");
        })));
        menu.Items.Add("-");
        menu.Items.Add("Klasik masaüstüne dön (MOG'u kapat)", null, (_, _) => Dispatcher.BeginInvoke(new Action(() => Ctx.ExitToClassic(false))));
        _tray = new System.Windows.Forms.NotifyIcon { Icon = icon, Text = "MOG — Ctrl+Alt+Shift+M: klasik masaüstü", Visible = true, ContextMenuStrip = menu };
        _tray.DoubleClick += (_, _) => Dispatcher.BeginInvoke(new Action(() => SettingsWindow.ShowSingleton()));
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppPaths.Log_("UI hata: " + e.Exception);
        e.Handled = true;
        var now = DateTime.Now;
        _errors.Enqueue(now);
        while (_errors.Count > 0 && (now - _errors.Peek()).TotalSeconds > 15) _errors.Dequeue();
        if (_errors.Count >= 8)
        {   // Hata döngüsü: kullanıcıyı siyah ekranda bırakma — klasik masaüstünü geri getir.
            AppPaths.Log_("hata döngüsü: klasik masaüstüne dönülüyor");
            Quit();
        }
    }

    public void Quit()
    {
        try { Ctx.Bars.Stop(); } catch { }
        try { Ctx.AltTab.Uninstall(); } catch { }
        try { Ctx.Windows.Stop(); } catch { }
        try { Ctx.Settings.SaveNow(); } catch { }
        try { Ctx.Shell.RestoreAll(); } catch { }
        try { foreach (var h in Ctx.Hosts) h.Close(); } catch { }
        try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
        try { Ctx.Shell.StopWatchdog(); } catch { }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Ctx?.Shell.RestoreAll(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
        base.OnExit(e);
    }
}
