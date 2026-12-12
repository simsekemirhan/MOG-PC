using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using MOG.Models;
using MOG.Services;

namespace MOG.Views;

public partial class SettingsWindow : Window
{
    private static SettingsWindow? _instance;
    private readonly AppSettings _s = App.Ctx.Settings.Data;
    private readonly List<Button> _navButtons = new();
    private string _page = "Appearance";

    public static void ShowSingleton(string page = "Appearance")
    {
        if (_instance == null) { _instance = new SettingsWindow(); _instance.Closed += (_, _) => _instance = null; _instance.Show(); }
        _instance.Go(page);
        _instance.Activate();
    }

    public SettingsWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ThemeService.DarkTitle(new WindowInteropHelper(this).Handle);
        foreach (var (key, title, glyph) in new[] { ("Appearance", "Görünüm", "\uE771"), ("System", "Sistem", "\uE713"), ("Scan", "Tarama & Dosyalar", "\uE721"), ("Monitors", "Monitörler", "\uE7F4"), ("Gemini", "Gemini", "\uE99A"), ("About", "Hakkında & Kurtarma", "\uE946") })
        {
            var k = key;
            var b = new Button { Style = (Style)FindResource("FlatButton"), Tag = k, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 9, 12, 9), Margin = new Thickness(0, 1, 0, 1) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 14, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = title, FontSize = 13 });
            b.Content = sp;
            b.Click += (_, _) => Go(k);
            _navButtons.Add(b); NavPanel.Children.Add(b);
        }
    }

    public void Go(string page)
    {
        _page = page;
        foreach (var b in _navButtons) b.Background = (string)b.Tag == page ? (Brush)FindResource("AccentSoftBrush") : Brushes.Transparent;
        Content.Children.Clear();
        switch (page)
        {
            case "Appearance": BuildAppearance(); break;
            case "System": BuildSystem(); break;
            case "Scan": BuildScan(); break;
            case "Monitors": BuildMonitors(); break;
            case "Gemini": BuildGemini(); break;
            default: BuildAbout(); break;
        }
    }

    // ---------- Yardımcılar ----------
    private TextBlock H(string t) => new() { Text = t, FontSize = 22, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 16) };
    private TextBlock Sub(string t) => new() { Text = t, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 2, 0, 10) };
    private TextBlock Label(string t) => new() { Text = t, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 14, 0, 6) };

    private CheckBox Sw(string text, bool value, Action<bool> set, string? hint = null)
    {
        var cb = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = value, Margin = new Thickness(0, 6, 0, 6), Foreground = (Brush)FindResource("TextBrush") };
        var sp = new StackPanel();
        sp.Children.Add(new TextBlock { Text = text, FontSize = 13 });
        if (hint != null) sp.Children.Add(new TextBlock { Text = hint, FontSize = 11, Foreground = (Brush)FindResource("MutedBrush"), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 });
        cb.Content = sp;
        cb.Click += (_, _) => { set(cb.IsChecked == true); App.Ctx.Settings.Save(); };
        return cb;
    }

    private Button Btn(string text, Action click, bool accent = false)
    {
        var b = new Button { Content = text, Style = (Style)FindResource(accent ? "AccentButton" : "OutlineButton"), Margin = new Thickness(0, 0, 8, 8), HorizontalAlignment = HorizontalAlignment.Left };
        b.Click += (_, _) => click();
        return b;
    }

    private StackPanel Slider(string label, double min, double max, double value, Action<double> set, string fmt = "0")
    {
        var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 6), MaxWidth = 460, HorizontalAlignment = HorizontalAlignment.Left };
        var val = new TextBlock { Text = value.ToString(fmt), Foreground = (Brush)FindResource("MutedBrush"), HorizontalAlignment = HorizontalAlignment.Right };
        var head = new Grid(); head.Children.Add(new TextBlock { Text = label, FontSize = 13 }); head.Children.Add(val);
        var s = new Slider { Minimum = min, Maximum = max, Value = value, Width = 460, Margin = new Thickness(0, 6, 0, 0) };
        s.ValueChanged += (_, e) => { val.Text = e.NewValue.ToString(fmt); set(e.NewValue); };
        s.PreviewMouseUp += (_, _) => App.Ctx.Settings.Save();
        sp.Children.Add(head); sp.Children.Add(s);
        return sp;
    }

    private void Apply() { App.Ctx.Theme.Apply(); }

    // ---------- Görünüm ----------
    private void BuildAppearance()
    {
        Content.Children.Add(H("Görünüm"));
        Content.Children.Add(Label("Tema"));
        var themes = new WrapPanel();
        foreach (var t in ThemeService.Themes)
        {
            var tt = t;
            var b = Btn(t, () => { _s.Theme = tt; App.Ctx.Settings.Save(); Apply(); }, _s.Theme == t);
            themes.Children.Add(b);
        }
        Content.Children.Add(themes);

        Content.Children.Add(Label("Vurgu rengi"));
        var colors = new WrapPanel();
        foreach (var c in ThemeService.AccentPresets)
        {
            var cc = c;
            var b = new Button { Width = 34, Height = 34, Margin = new Thickness(0, 0, 10, 8), Cursor = System.Windows.Input.Cursors.Hand, ToolTip = c };
            b.Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse($"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='Button'><Ellipse Fill='{c}' Stroke='White' StrokeThickness='0'/></ControlTemplate>");
            b.Click += (_, _) => { _s.Accent = cc; App.Ctx.Settings.Save(); Apply(); };
            colors.Children.Add(b);
        }
        Content.Children.Add(colors);

        Content.Children.Add(Label("Panel & simgeler"));
        Content.Children.Add(Slider("Panel saydamlığı (opaklık %)", 30, 100, _s.PanelOpacity * 100, v => { _s.PanelOpacity = v / 100; Apply(); }));
        Content.Children.Add(Slider("Simge boyutu", 36, 88, _s.IconSize, v => { _s.IconSize = Math.Round(v); Apply(); }));
        Content.Children.Add(Slider("Köşe yuvarlaklığı", 4, 28, _s.CornerRadius, v => { _s.CornerRadius = Math.Round(v); Apply(); }));
        Content.Children.Add(Sub("Duvar kâğıdı her monitör için ayrı: Monitörler bölümünden seçin."));
        Content.Children.Add(Btn("Varsayılanlara dön", () => { _s.Theme = "Gece"; _s.Accent = "#5B8CFF"; _s.PanelOpacity = 0.74; _s.IconSize = 56; _s.CornerRadius = 14; App.Ctx.Settings.Save(); Apply(); Go("Appearance"); }));
    }

    // ---------- Sistem ----------
    private void BuildSystem()
    {
        Content.Children.Add(H("Sistem & Entegrasyon"));
        Content.Children.Add(Sw("Windows ile birlikte başlat", _s.Autostart, v => { _s.Autostart = v; ShellIntegration.SetAutostart(v); }));
        Content.Children.Add(Sw("Orijinal masaüstü simgelerini gizle", _s.HideDesktopIcons, v => { _s.HideDesktopIcons = v; if (v) App.Ctx.Shell.HideDesktopIcons(); else App.Ctx.Shell.RestoreDesktopIcons(); },
            "Kapatılırsa Windows'un kendi simgeleri geri gelir."));
        Content.Children.Add(Sw("Windows görev çubuğunu otomatik gizle", _s.HideWindowsTaskbar, v =>
        {
            if (v && !App.Ctx.Hosts.All(h => h.Bottom.IsLoaded && h.Top.IsLoaded)) { App.Ctx.Main.ShowToast("MOG çubukları doğrulanmadan Windows görev çubuğu gizlenmez."); return; }
            _s.HideWindowsTaskbar = v; App.Ctx.Shell.SetWindowsTaskbarAutoHide(v);
        }, "Yalnızca otomatik gizleme bayrağını değiştirir; pencere gizlenmez. Çökme durumunda Watchdog eski haline getirir."));
        Content.Children.Add(Sw("Çubukları otomatik gizle (fare kenara gelince aç)", _s.AutoHideBars, v => _s.AutoHideBars = v, "Başka program açıkken çubuklar gizlenir; masaüstü açıkken hep görünür."));
        Content.Children.Add(Sw("Tam ekran uygulamalarda çubukları gizle", _s.SuppressBarsInFullscreen, v => _s.SuppressBarsInFullscreen = v));
        Content.Children.Add(Sw("MOG Alt+Tab (gerçek pencere önizlemeleri)", _s.UseMogAltTab, v => { _s.UseMogAltTab = v; App.Ctx.AltTab.Enabled = v; }, "Kapalıyken standart Windows Alt+Tab çalışır."));
        Content.Children.Add(Label("Kurtarma"));
        Content.Children.Add(Sub("Acil durum kısayolu: Ctrl+Alt+Shift+M — MOG'u kapatır ve klasik masaüstünü geri getirir."));
        Content.Children.Add(Btn("Klasik masaüstüne dön (MOG'u kapat)", () => App.Ctx.ExitToClassic(true), true));
        Content.Children.Add(Btn("Masaüstü simgelerini şimdi göster", () => App.Ctx.Shell.RestoreDesktopIcons()));
    }

    // ---------- Tarama ----------
    private void BuildScan()
    {
        Content.Children.Add(H("Tarama & Dosyalar"));
        Content.Children.Add(Sub("MOG yalnızca aşağıdaki klasörleri tarar. Hassas dosyalar (anahtar, parola, kimlik bilgisi vb.) her zaman hariç tutulur. Dosyalar taşınmaz veya silinmez."));
        Content.Children.Add(Label("İzinli klasörler"));
        var list = new StackPanel();
        void Rebuild()
        {
            list.Children.Clear();
            foreach (var r in _s.ScanRoots.ToList())
            {
                var rr = r;
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
                row.ColumnDefinitions.Add(new ColumnDefinition()); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = r, VerticalAlignment = VerticalAlignment.Center, Width = 560 });
                var rm = Btn("Kaldır", () => { _s.ScanRoots.Remove(rr); App.Ctx.Settings.Save(); Rebuild(); }); Grid.SetColumn(rm, 1); rm.Margin = new Thickness(0);
                row.Children.Add(rm); list.Children.Add(row);
            }
        }
        Rebuild();
        Content.Children.Add(list);
        Content.Children.Add(Btn("Klasör ekle…", () =>
        {
            var d = new OpenFolderDialog { Title = "Taranmasına izin verilecek klasör" };
            if (d.ShowDialog() == true && !_s.ScanRoots.Contains(d.FolderName, StringComparer.OrdinalIgnoreCase)) { _s.ScanRoots.Add(d.FolderName); App.Ctx.Settings.Save(); Rebuild(); }
        }));
        Content.Children.Add(Btn("Şimdi yeniden tara", async () => { await App.Ctx.Catalog.RefreshAllAsync(); App.Ctx.Main.ShowToast($"Tarama bitti: {App.Ctx.Catalog.Index.FileCount} dosya, {App.Ctx.Catalog.Apps.Count} uygulama, {App.Ctx.Catalog.Games.Count} oyun"); }, true));
        Content.Children.Add(Label("Hariç tutulan klasörler"));
        var ex = new TextBlock { Text = _s.ExcludedFolders.Count == 0 ? "Yok" : string.Join("\n", _s.ExcludedFolders), Foreground = (Brush)FindResource("MutedBrush") };
        Content.Children.Add(ex);
        Content.Children.Add(Btn("Hariç tutulacak klasör ekle…", () =>
        {
            var d = new OpenFolderDialog { Title = "Hariç tutulacak klasör" };
            if (d.ShowDialog() == true) { _s.ExcludedFolders.Add(d.FolderName); App.Ctx.Settings.Save(); ex.Text = string.Join("\n", _s.ExcludedFolders); }
        }));
        Content.Children.Add(Btn("Hariç tutulanları temizle", () => { _s.ExcludedFolders.Clear(); App.Ctx.Settings.Save(); ex.Text = "Yok"; }));
        Content.Children.Add(Label("Hava durumu"));
        Content.Children.Add(Btn(string.IsNullOrEmpty(_s.WeatherCity) ? "Şehir seç…" : $"Şehir: {_s.WeatherCity} (değiştir)", async () =>
        {
            var c = await Dialogs.PromptAsync("Hava durumu", "Şehir adı", _s.WeatherCity, "Ayarla");
            if (c != null) await App.Ctx.Weather.SetCityAsync(c);
            Go("Scan");
        }));
    }

    // ---------- Monitörler ----------
    private void BuildMonitors()
    {
        Content.Children.Add(H("Monitörler"));
        Content.Children.Add(Sub("Her monitörün duvar kâğıdı, panelleri, uygulamaları ve düzeni bağımsızdır. Öğeleri bağlam menüsündeki “Ekrana taşı” ile veya sürükleyip başka ekrana bırakarak taşıyabilirsiniz."));
        foreach (var h in App.Ctx.Hosts)
        {
            var host = h; var vm = h.Vm;
            var card = new Border { Style = (Style)FindResource("Panel"), Margin = new Thickness(0, 0, 0, 14), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = $"{vm.Info.Title} — {vm.Info.Resolution} @ %{vm.Info.Scale * 100:0}", FontWeight = FontWeights.SemiBold, FontSize = 15 });
            sp.Children.Add(new TextBlock { Text = $"Konum: {vm.Info.Bounds.Left},{vm.Info.Bounds.Top}", FontSize = 11, Foreground = (Brush)FindResource("MutedBrush") });
            sp.Children.Add(Label("Duvar kâğıdı"));
            var wp = new WrapPanel();
            foreach (var (key, name) in new[] { ("preset:aurora", "Aurora"), ("preset:night", "Gece Mavisi"), ("preset:dusk", "Alacakaranlık") })
            { var k = key; wp.Children.Add(Btn(name, () => vm.SetWallpaper(k))); }
            wp.Children.Add(Btn("Görsel seç…", () =>
            {
                var d = new OpenFileDialog { Filter = "Görseller|*.jpg;*.jpeg;*.png;*.bmp;*.webp", Title = "Duvar kâğıdı" };
                if (d.ShowDialog() == true) vm.SetWallpaper(d.FileName);
            }));
            sp.Children.Add(wp);
            sp.Children.Add(Label("Paneller"));
            sp.Children.Add(Sw("Sistem durumu / saat", vm.ShowSystem, v => vm.ShowSystem = v));
            sp.Children.Add(Sw("Hızlı erişim", vm.ShowQuickAccess, v => vm.ShowQuickAccess = v));
            sp.Children.Add(Sw("Projeler", vm.ShowProjects, v => vm.ShowProjects = v));
            sp.Children.Add(Sw("Oyunlar", vm.ShowGames, v => vm.ShowGames = v));
            sp.Children.Add(Sw("Dosyalar", vm.ShowFiles, v => vm.ShowFiles = v));
            sp.Children.Add(Sw("Yeni gelenler", vm.ShowRecent, v => vm.ShowRecent = v));
            sp.Children.Add(Sw("Gemini", vm.ShowAi, v => vm.ShowAi = v));
            sp.Children.Add(Btn("Bu ekranın hızlı erişimini sıfırla", () => { vm.Profile.QuickAccess.Clear(); vm.Profile.Seeded = false; vm.Profile.Hidden.Clear(); App.Ctx.Settings.Save(); vm.RefreshAll(); }));
            card.Child = sp;
            Content.Children.Add(card);
        }
        Content.Children.Add(Btn("Windows ekran ayarlarını aç", () => ShellLauncher.OpenUri("ms-settings:display")));
        Content.Children.Add(Btn("Tüm öğeleri tüm ekranlarda göster", () => { _s.Placement.Clear(); App.Ctx.Settings.Save(); App.Ctx.Main.RaiseDataChanged(); }));
    }

    // ---------- Gemini ----------
    private void BuildGemini()
    {
        var chat = App.Ctx.Main.Chat;
        Content.Children.Add(H("Gemini"));
        Content.Children.Add(Sub("Google AI Studio anahtarı (AIza… veya AQ.…) Windows DPAPI ile şifrelenir. Modeller anahtarınıza göre dinamik listelenir; Interactions API kullanılır."));
        var kb = new PasswordBox { Width = 460, Padding = new Thickness(10, 8, 10, 8), HorizontalAlignment = HorizontalAlignment.Left, Background = (Brush)FindResource("CardBrush"), Foreground = (Brush)FindResource("TextBrush"), BorderBrush = (Brush)FindResource("BorderBrushSoft") };
        var status = new TextBlock { Text = chat.KeyMessage, TextWrapping = TextWrapping.Wrap, MaxWidth = 560, Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 6, 0, 10) };
        Content.Children.Add(Label(chat.HasKey ? "API anahtarı (kayıtlı — değiştirmek için yenisini girin)" : "API anahtarı"));
        Content.Children.Add(kb);
        Content.Children.Add(status);
        var row = new WrapPanel();
        row.Children.Add(Btn("Kaydet ve doğrula", async () => { status.Text = "Doğrulanıyor…"; await chat.SaveKeyAsync(kb.Password); status.Text = chat.KeyMessage; kb.Clear(); }, true));
        row.Children.Add(Btn("Bağlantıyı test et", async () => { status.Text = "Test ediliyor…"; status.Text = await chat.TestConnectionAsync(); }));
        row.Children.Add(Btn("Modelleri yenile", async () => { status.Text = "Modeller alınıyor…"; await chat.InitAsync(); status.Text = chat.KeyMessage; Go("Gemini"); }));
        row.Children.Add(Btn("Anahtarı sil", () => { chat.RemoveKey(); Go("Gemini"); }));
        row.Children.Add(Btn("Ücretsiz anahtar al ↗", () => ShellLauncher.OpenUri("https://aistudio.google.com/apikey")));
        Content.Children.Add(row);

        Content.Children.Add(Label("Model"));
        var cb = new ComboBox { Width = 320, HorizontalAlignment = HorizontalAlignment.Left, ItemsSource = chat.Models, DisplayMemberPath = "DisplayName", SelectedValuePath = "Id", SelectedValue = chat.SelectedModel };
        cb.SelectionChanged += (_, _) => { if (cb.SelectedValue is string id) chat.SelectedModel = id; };
        Content.Children.Add(cb);
        Content.Children.Add(Sub($"Varsayılan tercih: {GeminiService.PreferredModel} (listede varsa). Listede yoksa en uygun flash-lite/flash modeli seçilir."));

        Content.Children.Add(Label("Kota ve gizlilik"));
        Content.Children.Add(Sw("Ücretsiz kota koruması", _s.GeminiFreeTier, v => _s.GeminiFreeTier = v, "İstekler arasına bekleme koyar, işlev döngüsünü sınırlar, 429 hatalarını açıklar."));
        Content.Children.Add(Sw("Gemini düz metin dosyalarının içeriğini okuyabilsin", _s.GeminiAllowFileContent, v => _s.GeminiAllowFileContent = v, "Kapalıyken içerik asla gönderilmez. Açıkken bile her okuma için onay istenir."));
    }

    // ---------- Hakkında ----------
    private void BuildAbout()
    {
        Content.Children.Add(H("Hakkında & Kurtarma"));
        Content.Children.Add(new TextBlock { Text = $"MOG v{UpdateService.CurrentVersion}", FontSize = 15, FontWeight = FontWeights.SemiBold });
        Content.Children.Add(Sub("Yapay zekâ destekli Windows masaüstü. Windows Explorer değiştirilmez veya kapatılmaz."));
        var st = new TextBlock { Foreground = (Brush)FindResource("MutedBrush"), Margin = new Thickness(0, 6, 0, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = 560 };
        Content.Children.Add(st);
        Content.Children.Add(Btn("Güncellemeleri denetle", async () =>
        {
            st.Text = "Denetleniyor…";
            var (cfg, ver, url, msg) = await UpdateService.CheckAsync();
            st.Text = msg;
            if (ver != null && url != null && await Dialogs.ConfirmAsync("Güncelleme", $"MOG v{ver} indirilip kurulsun mu? Uygulama yeniden başlatılır.", "Güncelle"))
            {
                st.Text = "İndiriliyor…";
                if (await UpdateService.DownloadAndInstallAsync(url)) App.Ctx.ExitToClassic(false); else st.Text = "İndirme başarısız.";
            }
        }, true));
        Content.Children.Add(Label("Kurtarma mekanizması"));
        Content.Children.Add(Sub("MOG.Watchdog adlı bağımsız süreç MOG'u izler. MOG çökerse, kapanırsa veya 25 sn'den uzun donarsa gizlenen masaüstü simgelerini ve görev çubuğu durumunu geri yükler."));
        Content.Children.Add(Btn("Günlük klasörünü aç", () => ShellLauncher.Start("explorer.exe", $"\"{AppPaths.Data}\"")));
        Content.Children.Add(Btn("Ayarları sıfırla (yeniden başlatır)", async () =>
        {
            if (!await Dialogs.ConfirmAsync("Ayarları sıfırla", "Tüm MOG ayarları ve yerleşimleri silinecek (API anahtarı dahil). Devam?", "Sıfırla")) return;
            try { File.Delete(AppPaths.Settings); } catch { }
            ShellLauncher.Start("cmd.exe", $"/c timeout /t 3 /nobreak >nul & start \"\" \"{AppPaths.Exe}\"");
            App.Ctx.ExitToClassic(false);
        }));
    }
}
