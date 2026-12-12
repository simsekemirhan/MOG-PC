using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MOG.Models;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

/// <summary>Öğe eylemleri: açma, yeniden adlandırma, silme, ekranlar arası taşıma, kategori…</summary>
public static class ItemActions
{
    public static readonly List<MogItem> Selected = new();

    public static void ClearSelection() { foreach (var i in Selected) i.IsSelected = false; Selected.Clear(); }
    public static void Select(MogItem i, bool on)
    {
        i.IsSelected = on;
        if (on) { if (!Selected.Contains(i)) Selected.Add(i); } else Selected.Remove(i);
    }

    public static void Open(MogItem it)
    {
        bool ok = it.Kind switch
        {
            ItemKind.Project => ShellLauncher.Start(it.Path),
            ItemKind.File => ShellLauncher.Start(it.Path),
            _ => ShellLauncher.Launch(it)
        };
        if (!ok) App.Ctx.Main.ShowToast($"Açılamadı: {it.Name}");
        else if (it.Kind is ItemKind.App or ItemKind.Game) App.Ctx.Main.ShowToast($"{it.Name} başlatılıyor…");
    }

    public static async Task RenameAsync(MogItem it)
    {
        var name = await Dialogs.PromptAsync("Yeniden adlandır", "Yeni ad", Path.GetFileName(it.Path), "Adlandır");
        if (name == null || name == Path.GetFileName(it.Path)) return;
        try
        {
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new IOException("Geçersiz karakter.");
            var dest = Path.Combine(Path.GetDirectoryName(it.Path)!, name);
            if (File.Exists(dest) || Directory.Exists(dest)) throw new IOException("Aynı adlı öğe zaten var.");
            if (File.Exists(it.Path)) File.Move(it.Path, dest); else Directory.Move(it.Path, dest);
            App.Ctx.History.Add("Rename", $"Yeniden adlandırıldı: {Path.GetFileName(it.Path)} → {name}", it.Path, dest);
        }
        catch (Exception ex) { App.Ctx.Main.ShowToast("Yeniden adlandırılamadı: " + ex.Message); }
    }

    public static async Task DeleteAsync(List<MogItem> items)
    {
        var files = items.Where(i => i.Kind == ItemKind.File || i.Kind == ItemKind.Project).ToList();
        if (files.Count == 0) return;
        if (!await Dialogs.ConfirmAsync("Geri Dönüşüm Kutusu'na taşı", files.Count == 1 ? $"“{files[0].Name}” geri dönüşüm kutusuna taşınsın mı?" : $"{files.Count} öğe geri dönüşüm kutusuna taşınsın mı?", "Taşı")) return;
        foreach (var f in files) { try { FileOps.Recycle(f.Path); } catch (Exception ex) { App.Ctx.Main.ShowToast(ex.Message); } }
        App.Ctx.Main.RefreshRecycle();
    }

    public static void MoveToMonitor(IEnumerable<MogItem> items, string? monitorId)
    {
        var s = App.Ctx.Settings.Data;
        foreach (var it in items)
        {
            if (monitorId == null) s.Placement.Remove(it.Id); else s.Placement[it.Id] = monitorId;
        }
        App.Ctx.Settings.Save();
        App.Ctx.Main.RaiseDataChanged();
    }

    public static void SetCategory(IEnumerable<MogItem> items, string cat)
    {
        foreach (var it in items) { it.Category = cat; App.Ctx.Settings.Data.CategoryOverrides[it.Id] = cat; }
        App.Ctx.Settings.Save();
        App.Ctx.Main.RaiseDataChanged();
    }

    public static List<MogItem> CurrentSelection(MogItem clicked)
    {
        if (!Selected.Contains(clicked)) { ClearSelection(); Select(clicked, true); }
        return Selected.ToList();
    }
}

public static class MenuKit
{
    private static readonly FontFamily GlyphFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static MenuItem Item(string header, Action? click, string? glyph = null, string? gesture = null, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "" };
        if (glyph != null) mi.Icon = new TextBlock { Text = glyph, FontFamily = GlyphFont, FontSize = 13, Foreground = (Brush)Application.Current.FindResource("MutedBrush") };
        if (click != null) mi.Click += (_, _) => click();
        return mi;
    }
    public static MenuItem Sub(string header, string? glyph, params object[] children)
    {
        var mi = Item(header, null, glyph);
        foreach (var c in children) mi.Items.Add(c);
        return mi;
    }
}

/// <summary>Öğe için bağlam menüsü (uygulama/oyun/proje/dosya; tekli ve toplu seçim).</summary>
public static class ItemMenu
{
    public static ContextMenu Build(MogItem clicked, MonitorViewModel mon)
    {
        var sel = ItemActions.CurrentSelection(clicked);
        var multi = sel.Count > 1;
        var main = App.Ctx.Main;
        var cm = new ContextMenu();
        var first = sel[0];

        cm.Items.Add(MenuKit.Item(multi ? $"Aç ({sel.Count})" : "Aç", () => sel.ForEach(ItemActions.Open), "\uE8A7", "Enter"));
        if (!multi && first.Kind is ItemKind.App or ItemKind.Game && File.Exists(first.Path) && first.Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            cm.Items.Add(MenuKit.Item("Yönetici olarak çalıştır", () => ShellLauncher.Launch(first, true), "\uE7EF"));
        if (!multi)
        {
            var loc = first.Kind == ItemKind.Project ? first.Path : (first.Path is { Length: > 0 } ? first.Path : "");
            if (!string.IsNullOrEmpty(loc)) cm.Items.Add(MenuKit.Item(first.Kind == ItemKind.Project ? "Klasörü Explorer'da aç" : "Dosya konumunu aç", () => ShellLauncher.ShowInExplorer(loc), "\uE838"));
            if (first.Kind == ItemKind.Project)
            {
                cm.Items.Add(MenuKit.Item("Visual Studio Code ile aç", () => { if (!ShellLauncher.Start("code", $"\"{first.Path}\"")) main.ShowToast("VS Code (code komutu) bulunamadı."); }, "\uE943"));
                cm.Items.Add(MenuKit.Item("Terminalde aç", () => { if (!ShellLauncher.Start("wt.exe", $"-d \"{first.Path}\"")) ShellLauncher.Start("cmd.exe", $"/K cd /d \"{first.Path}\""); }, "\uE756"));
            }
            if (first.FamilyCount > 1)
                cm.Items.Add(MenuKit.Item($"İlişkili sürümler ({first.FamilyCount})", () =>
                {
                    var rel = App.Ctx.Catalog.Index.RelatedVersions(first);
                    Dialogs.Info("İlişkili sürümler", string.Join("\n", rel.Select(r => $"• {r.Name}   {r.SizeText}   {r.AgeText}\n   {r.Path}")));
                }, "\uE81C"));
            if (!string.IsNullOrEmpty(first.RelatedApp))
                cm.Items.Add(MenuKit.Item($"Kurulu uygulama: {first.RelatedApp}", null, "\uE73E", null, false));
        }
        cm.Items.Add(new Separator());

        var apps = sel.Where(i => i.Kind is ItemKind.App or ItemKind.Game).ToList();
        if (apps.Count == 1)
        {
            var a = apps[0];
            cm.Items.Add(MenuKit.Item(main.IsPinnedToBar(a) ? "Görev çubuğundan kaldır" : "Görev çubuğuna sabitle", () => main.PinItem(a), "\uE718"));
        }
        cm.Items.Add(MenuKit.Item(mon.Profile.QuickAccess.Contains(first.Id) ? "Hızlı erişimden kaldır" : "Hızlı erişime ekle",
            () => { if (sel.All(i => i.Kind is ItemKind.App or ItemKind.Game)) { foreach (var i in sel) mon.ToggleQuickAccess(i); } else foreach (var i in sel) mon.AddCustom(i.Path); }, "\uE734"));

        var hidden = mon.Profile.Hidden.Contains(first.Id);
        cm.Items.Add(MenuKit.Item(hidden ? "Göster" : "Gizle", () => mon.SetHidden(sel, !hidden), "\uED1A"));

        if (sel.All(i => i.Kind == ItemKind.App))
            cm.Items.Add(MenuKit.Sub("Kategori değiştir", "\uE8FD", Categorizer.AppCategories.Select(c => (object)MenuKit.Item(c, () => ItemActions.SetCategory(sel, c))).ToArray()));

        var monItems = new List<object>();
        foreach (var m in App.Ctx.Monitors.Monitors)
        {
            var mm = m;
            monItems.Add(MenuKit.Item($"{m.Title} — {m.Resolution}", () => ItemActions.MoveToMonitor(sel, mm.Id), "\uE7F4", null, true));
        }
        monItems.Add(new Separator());
        monItems.Add(MenuKit.Item("Tüm ekranlarda göster", () => ItemActions.MoveToMonitor(sel, null)));
        cm.Items.Add(MenuKit.Sub("Ekrana taşı", "\uE7F4", monItems.ToArray()));

        var files = sel.Where(i => i.Kind is ItemKind.File or ItemKind.Project).ToList();
        if (files.Count > 0)
        {
            cm.Items.Add(new Separator());
            cm.Items.Add(MenuKit.Item("Kopyala", () => FileOps.CopyToClipboard(files.Select(f => f.Path), false), "\uE8C8", "Ctrl+C"));
            cm.Items.Add(MenuKit.Item("Kes", () => FileOps.CopyToClipboard(files.Select(f => f.Path), true), "\uE8C6", "Ctrl+X"));
            cm.Items.Add(MenuKit.Item("Yolu kopyala", () => Clipboard.SetText(string.Join(Environment.NewLine, files.Select(f => f.Path))), "\uE8C8"));
            if (files.Count == 1) cm.Items.Add(MenuKit.Item("Yeniden adlandır", () => _ = ItemActions.RenameAsync(files[0]), "\uE8AC", "F2"));
            cm.Items.Add(MenuKit.Item("Sil", () => _ = ItemActions.DeleteAsync(files), "\uE74D", "Del"));
        }
        if (!multi && !string.IsNullOrEmpty(first.Path) && (File.Exists(first.Path) || Directory.Exists(first.Path)))
        {
            cm.Items.Add(new Separator());
            cm.Items.Add(MenuKit.Item("Özellikler", () => ShellLauncher.Properties(first.Path), "\uE946"));
        }
        return cm;
    }
}

/// <summary>Masaüstü boş alanı için klasik Windows tarzı bağlam menüsü.</summary>
public static class DesktopMenu
{
    public static ContextMenu Build(MonitorViewModel mon)
    {
        var cm = new ContextMenu();
        var s = App.Ctx.Settings;

        // Görünüm
        var panels = new List<object>
        {
            PanelToggle("Sistem durumu", mon.ShowSystem, v => mon.ShowSystem = v), PanelToggle("Hızlı erişim", mon.ShowQuickAccess, v => mon.ShowQuickAccess = v),
            PanelToggle("Projeler", mon.ShowProjects, v => mon.ShowProjects = v), PanelToggle("Oyunlar", mon.ShowGames, v => mon.ShowGames = v),
            PanelToggle("Dosyalar", mon.ShowFiles, v => mon.ShowFiles = v), PanelToggle("Yeni gelenler", mon.ShowRecent, v => mon.ShowRecent = v),
            PanelToggle("Gemini", mon.ShowAi, v => mon.ShowAi = v)
        };
        cm.Items.Add(MenuKit.Sub("Görünüm", "\uE890",
            MenuKit.Item("Büyük simgeler", () => SetIcons(72)), MenuKit.Item("Orta simgeler", () => SetIcons(56)), MenuKit.Item("Küçük simgeler", () => SetIcons(42)),
            new Separator(), MenuKit.Sub("Paneller", null, panels.ToArray())));
        cm.Items.Add(MenuKit.Sub("Sırala", "\uE8CB",
            MenuKit.Item("Ad", () => Sort(mon, "Name")), MenuKit.Item("Tür", () => Sort(mon, "Type")), MenuKit.Item("Değiştirme tarihi", () => Sort(mon, "Date")), MenuKit.Item("Boyut", () => Sort(mon, "Size"))));
        cm.Items.Add(MenuKit.Item("Yenile", () => { _ = App.Ctx.Catalog.RefreshAllAsync(); App.Ctx.Main.RefreshRecycle(); }, "\uE72C", "F5"));
        cm.Items.Add(new Separator());

        cm.Items.Add(MenuKit.Item("Yapıştır", () => { int n = FileOps.Paste(AppPaths.Desktop); App.Ctx.Main.ShowToast(n > 0 ? $"{n} öğe masaüstüne yapıştırıldı" : "Panoda dosya yok"); }, "\uE77F", "Ctrl+V", FileOps.CanPaste()));
        var last = App.Ctx.History.LastUndoable();
        cm.Items.Add(MenuKit.Item(last == null ? "Geri Al" : $"Geri Al ({Trunc(last.Description)})", () => { var (ok, msg) = App.Ctx.History.Undo(last!); App.Ctx.Main.ShowToast(msg); }, "\uE7A7", "Ctrl+Z", last != null));
        cm.Items.Add(new Separator());

        // Yeni ▸ (Registry ShellNew kayıtlarından)
        var news = new List<object>
        {
            MenuKit.Item("Klasör", async () => { var n = await Dialogs.PromptAsync("Yeni klasör", "Klasör adı", "Yeni klasör", "Oluştur"); if (n != null) { try { FileOps.CreateFolder(AppPaths.Desktop, n); } catch (Exception ex) { App.Ctx.Main.ShowToast(ex.Message); } } }, "\uE8B7"),
            MenuKit.Item("Kısayol", () =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Kısayol hedefi", CheckFileExists = true };
                if (dlg.ShowDialog() == true) { var l = FileOps.CreateShortcut(AppPaths.Desktop, dlg.FileName); App.Ctx.Main.ShowToast(l != null ? "Kısayol oluşturuldu" : "Kısayol oluşturulamadı"); }
            }, "\uE71B")
        };
        foreach (var e in FileOps.GetNewEntries())
        {
            var entry = e;
            news.Add(MenuKit.Item(entry.Name, async () =>
            {
                var n = await Dialogs.PromptAsync(entry.Name, "Dosya adı", "Yeni " + entry.Name.Split(' ')[0], "Oluştur");
                if (n == null) return;
                try { if (FileOps.CreateFile(entry, AppPaths.Desktop, n) == null) App.Ctx.Main.ShowToast("Şablon bulunamadı; bu belge türü oluşturulamadı."); }
                catch (Exception ex) { App.Ctx.Main.ShowToast(ex.Message); }
            }, "\uE8A5"));
        }
        cm.Items.Add(MenuKit.Sub("Yeni", "\uE710", news.ToArray()));
        cm.Items.Add(new Separator());
        cm.Items.Add(MenuKit.Item("Ekran ayarları", () => ShellLauncher.OpenUri("ms-settings:display"), "\uE7F4"));
        cm.Items.Add(MenuKit.Item("Kişiselleştir", () => SettingsWindow.ShowSingleton("Appearance"), "\uE771"));
        cm.Items.Add(new Separator());
        cm.Items.Add(MenuKit.Item("MOG Ayarları", () => SettingsWindow.ShowSingleton(), "\uE713"));
        cm.Items.Add(MenuKit.Item("Klasik masaüstüne dön", () => App.Ctx.ExitToClassic(true), "\uE80F"));
        return cm;
    }

    private static string Trunc(string s) => s.Length > 28 ? s[..26] + "…" : s;
    private static void SetIcons(double size) { App.Ctx.Settings.Data.IconSize = size; App.Ctx.Settings.Save(); App.Ctx.Theme.Apply(); }
    private static void Sort(MonitorViewModel mon, string mode) { mon.Profile.SortMode = mode; App.Ctx.Settings.Save(); mon.RefreshAll(); }
    private static MenuItem PanelToggle(string name, bool on, Action<bool> set)
    {
        var mi = MenuKit.Item(name, () => set(!on));
        mi.IsCheckable = false;
        mi.Icon = new TextBlock { Text = on ? "\uE73E" : "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = (Brush)Application.Current.FindResource("AccentBrush") };
        return mi;
    }
}

/// <summary>Seçim, sürükle-bırak ve bağlam menüsü davranışı (tüm öğe şablonlarına eklenir).</summary>
public static class ItemBehavior
{
    public static List<MogItem> DragItems { get; private set; } = new();
    private static Point _start;
    private static MogItem? _anchor;
    private static MogItem? _pendingSingle;

    public static readonly DependencyProperty MonitorProperty = DependencyProperty.RegisterAttached("Monitor", typeof(MonitorViewModel), typeof(ItemBehavior),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static MonitorViewModel? GetMonitor(DependencyObject d) => (MonitorViewModel?)d.GetValue(MonitorProperty);
    public static void SetMonitor(DependencyObject d, MonitorViewModel? v) => d.SetValue(MonitorProperty, v);

    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached("Enabled", typeof(bool), typeof(ItemBehavior), new PropertyMetadata(false, OnEnabled));
    public static bool GetEnabled(DependencyObject d) => (bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d, bool v) => d.SetValue(EnabledProperty, v);

    private static void OnEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        fe.PreviewMouseLeftButtonDown += Down;
        fe.PreviewMouseLeftButtonUp += Up;
        fe.PreviewMouseMove += Move;
        fe.MouseRightButtonUp += Right;
    }

    private static MogItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as MogItem;

    private static IList<MogItem>? SiblingsOf(DependencyObject d)
    {
        for (var p = VisualTreeHelper.GetParent(d); p != null; p = VisualTreeHelper.GetParent(p))
            if (p is ItemsControl ic) return ic.Items.OfType<MogItem>().ToList();
        return null;
    }

    private static void Down(object sender, MouseButtonEventArgs e)
    {
        var it = ItemOf(sender); if (it == null) return;
        _start = e.GetPosition(null);
        _pendingSingle = null;
        var mods = Keyboard.Modifiers;
        if (e.ClickCount == 2) { ItemActions.Open(it); e.Handled = true; return; }
        if ((mods & ModifierKeys.Control) != 0) { ItemActions.Select(it, !it.IsSelected); _anchor = it; }
        else if ((mods & ModifierKeys.Shift) != 0 && _anchor != null && SiblingsOf((DependencyObject)sender) is { } list)
        {
            int a = list.IndexOf(_anchor), b = list.IndexOf(it);
            if (a >= 0 && b >= 0) { ItemActions.ClearSelection(); for (int i = Math.Min(a, b); i <= Math.Max(a, b); i++) ItemActions.Select(list[i], true); }
        }
        else if (it.IsSelected && ItemActions.Selected.Count > 1) _pendingSingle = it;
        else { ItemActions.ClearSelection(); ItemActions.Select(it, true); _anchor = it; }
    }

    private static void Up(object sender, MouseButtonEventArgs e)
    {
        if (_pendingSingle != null && ItemOf(sender) == _pendingSingle) { ItemActions.ClearSelection(); ItemActions.Select(_pendingSingle, true); _anchor = _pendingSingle; }
        _pendingSingle = null;
    }

    private static void Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) return;
        var it = ItemOf(sender); if (it == null) return;
        var d = e.GetPosition(null) - _start;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pendingSingle = null;
        if (!it.IsSelected) { ItemActions.ClearSelection(); ItemActions.Select(it, true); }
        DragItems = ItemActions.Selected.ToList();
        var data = new DataObject();
        data.SetData("MOG.Items", DragItems.Select(i => i.Id).ToArray());
        var paths = DragItems.Where(i => i.Kind is ItemKind.File or ItemKind.Project && (File.Exists(i.Path) || Directory.Exists(i.Path))).Select(i => i.Path).ToArray();
        if (paths.Length > 0) data.SetData(DataFormats.FileDrop, paths);
        try { DragDrop.DoDragDrop((DependencyObject)sender, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        finally { DragItems = new(); }
    }

    private static void Right(object sender, MouseButtonEventArgs e)
    {
        var it = ItemOf(sender); if (it == null) return;
        var mon = GetMonitor((DependencyObject)sender); if (mon == null) return;
        var cm = ItemMenu.Build(it, mon);
        cm.PlacementTarget = (UIElement)sender;
        cm.IsOpen = true;
        e.Handled = true;
    }

    // ---- Bırakma hedefleri ----
    public static readonly DependencyProperty DropKindProperty = DependencyProperty.RegisterAttached("DropKind", typeof(string), typeof(ItemBehavior), new PropertyMetadata(null, OnDropKind));
    public static string? GetDropKind(DependencyObject d) => (string?)d.GetValue(DropKindProperty);
    public static void SetDropKind(DependencyObject d, string? v) => d.SetValue(DropKindProperty, v);

    private static void OnDropKind(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not UIElement ui || e.NewValue == null) return;
        ui.AllowDrop = true;
        ui.DragOver += (_, a) => { a.Effects = a.Data.GetDataPresent("MOG.Items") || a.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; a.Handled = true; };
        ui.Drop += (s, a) => { OnDrop((DependencyObject)s, a); a.Handled = true; };
    }

    private static void OnDrop(DependencyObject target, DragEventArgs a)
    {
        var kind = GetDropKind(target);
        var mon = GetMonitor(target);
        var main = App.Ctx.Main;
        if (a.Data.GetDataPresent("MOG.Items"))
        {
            var items = DragItems.ToList();
            if (items.Count == 0) return;
            switch (kind)
            {
                case "QuickAccess":
                    if (mon == null) return;
                    foreach (var i in items) if (i.Kind is ItemKind.App or ItemKind.Game) mon.AddQuickAccess(new[] { i }); else mon.AddCustom(i.Path);
                    ItemActions.MoveToMonitor(items, mon.Info.Id);
                    main.ShowToast($"{items.Count} öğe hızlı erişime eklendi");
                    break;
                case "BarPin":
                    foreach (var i in items.Where(i => i.Kind is ItemKind.App or ItemKind.Game && !main.IsPinnedToBar(i))) main.PinItem(i);
                    break;
                default:   // "Monitor": öğeleri bu ekrana taşı
                    if (mon == null) return;
                    ItemActions.MoveToMonitor(items, mon.Info.Id);
                    main.ShowToast($"{items.Count} öğe {mon.Info.Title} ekranına taşındı");
                    break;
            }
        }
        else if (a.Data.GetData(DataFormats.FileDrop) is string[] paths && mon != null)
        {
            // Dışarıdan sürüklenen dosyalar: kopyalanmaz/taşınmaz, hızlı erişime kısayol olarak eklenir.
            foreach (var p in paths) mon.AddCustom(p);
            main.ShowToast($"{paths.Length} öğe hızlı erişime eklendi");
        }
    }
}
