using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MOG.Native;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

public partial class BottomBarWindow : BarWindowBase
{
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(380) };
    private readonly DispatcherTimer _close = new() { Interval = TimeSpan.FromMilliseconds(260) };
    private PreviewFlyout? _fly;
    private FrameworkElement? _hoverEl;
    private TaskbarEntry? _hoverEntry;
    private double _swipeStartX = double.NaN;

    public BottomBarWindow(MonitorViewModel vm) : base(vm, false, 60)
    {
        InitializeComponent();
        VersionText.Text = "v" + UpdateService.CurrentVersion;
        _hover.Tick += (_, _) => { _hover.Stop(); ShowPreview(); };
        _close.Tick += (_, _) => { _close.Stop(); ClosePreview(); };
        Closed += (_, _) => ClosePreview();
    }

    // ---------- Önizleme ----------
    private void ShowPreview()
    {
        if (_hoverEntry == null || _hoverEl == null || _hoverEntry.Windows.Count == 0) return;
        ClosePreview();
        _fly = new PreviewFlyout(_hoverEntry, Vm.Info);
        _fly.MouseEnter += (_, _) => _close.Stop();
        _fly.MouseLeave += (_, _) => _close.Start();
        HoldOpen(true);
        var dpi = VisualTreeHelper.GetDpi(this);
        var p = _hoverEl.PointToScreen(new Point(_hoverEl.ActualWidth / 2, 0));
        _fly.PositionAt(p.X, ScreenRect.Top);
        _fly.Show();
    }

    private void ClosePreview()
    {
        if (_fly == null) return;
        var f = _fly; _fly = null;
        try { f.Close(); } catch { }
        HoldOpen(false);
    }

    private static TaskbarEntry? EntryOf(object s) => (s as FrameworkElement)?.DataContext as TaskbarEntry;

    private void Entry_Enter(object sender, MouseEventArgs e)
    {
        var en = EntryOf(sender); if (en == null) return;
        _close.Stop(); _hoverEl = (FrameworkElement)sender; _hoverEntry = en;
        if (_fly != null && _fly.Entry == en) return;
        if (en.Windows.Count == 0) { if (_fly != null) _close.Start(); return; }
        if (_fly != null) { _hover.Interval = TimeSpan.FromMilliseconds(80); } else _hover.Interval = TimeSpan.FromMilliseconds(380);
        _hover.Stop(); _hover.Start();
    }

    private void Entry_Leave(object sender, MouseEventArgs e) { _hover.Stop(); _close.Start(); }

    // ---------- Simge eylemleri ----------
    private void Entry_Click(object sender, RoutedEventArgs e)
    {
        var en = EntryOf(sender); if (en == null) return;
        ClosePreview();
        Vm.Main.ActivateEntry(en);
    }

    private void Entry_Middle(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        var en = EntryOf(sender); if (en == null) return;
        var target = en.Launch.StartsWith("shell:") ? "explorer.exe" : (en.Launch is { Length: > 0 } ? en.Launch : en.Path);
        ShellLauncher.Start(target, en.Launch.StartsWith("shell:") ? en.Launch : null);
        e.Handled = true;
    }

    private void Entry_Right(object sender, MouseButtonEventArgs e)
    {
        var en = EntryOf(sender); if (en == null) return;
        ClosePreview();
        var win = App.Ctx.Windows;
        var cm = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        var active = en.Windows.FirstOrDefault(w => w.IsActive) ?? en.Windows.FirstOrDefault();
        foreach (var w in en.Windows.Take(8))
        {
            var ww = w;
            cm.Items.Add(MenuKit.Item(ww.ShortTitle, () => win.Focus(ww), "\uE8A7"));
        }
        if (en.Windows.Count > 0) cm.Items.Add(new Separator());
        cm.Items.Add(MenuKit.Item(en.IsRunning ? "Yeni pencere / başlat" : "Başlat", () =>
        {
            var target = en.Launch.StartsWith("shell:") ? "explorer.exe" : (en.Launch is { Length: > 0 } ? en.Launch : en.Path);
            ShellLauncher.Start(target, en.Launch.StartsWith("shell:") ? en.Launch : null);
        }, "\uE710"));
        cm.Items.Add(MenuKit.Item(en.IsPinned ? "Görev çubuğundan kaldır" : "Görev çubuğuna sabitle", () => Vm.Main.TogglePin(en), "\uE718"));
        if (active != null)
        {
            cm.Items.Add(new Separator());
            cm.Items.Add(MenuKit.Item("Odaklan", () => win.Focus(active), "\uE7B3"));
            cm.Items.Add(MenuKit.Item("Küçült", () => win.Minimize(active), "\uE921"));
            cm.Items.Add(MenuKit.Item(W.IsZoomed(active.Handle) ? "Geri yükle" : "Büyüt", () => win.Maximize(active), "\uE922"));
            if (App.Ctx.Monitors.Monitors.Count > 1)
            {
                var sub = new List<object>();
                foreach (var m in App.Ctx.Monitors.Monitors) { var mm = m; sub.Add(MenuKit.Item($"{m.Title} — {m.Resolution}", () => win.MoveToMonitor(active, mm, App.Ctx.Monitors))); }
                cm.Items.Add(MenuKit.Sub("Ekrana taşı", "\uE7F4", sub.ToArray()));
            }
            cm.Items.Add(MenuKit.Item(en.Windows.Count > 1 ? "Tüm pencereleri kapat" : "Pencereyi kapat", () => Vm.Main.CloseEntry(en), "\uE8BB"));
        }
        HoldOpen(true);
        cm.Closed += (_, _) => HoldOpen(false);
        cm.IsOpen = true;
        e.Handled = true;
    }

    // ---------- Medya ----------
    private void Prev_Click(object sender, RoutedEventArgs e) => Vm.Main.Media.Previous();
    private void Play_Click(object sender, RoutedEventArgs e) => Vm.Main.Media.PlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => Vm.Main.Media.Next();

    // ---------- Tepsi ----------
    private void Quick_Click(object sender, RoutedEventArgs e) => QuickSettingsWindow.Toggle(this);

    private void Recycle_Right(object sender, MouseButtonEventArgs e)
    {
        Vm.Main.RefreshRecycle();
        var cm = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        cm.Items.Add(MenuKit.Item("Aç", () => Vm.Main.OpenRecycleCommand.Execute(null), "\uE8A7"));
        cm.Items.Add(MenuKit.Item("Geri dönüşüm kutusunu boşalt", () => Vm.Main.EmptyRecycleCommand.Execute(null), "\uE74D", null, Vm.Main.RecycleCount > 0));
        HoldOpen(true); cm.Closed += (_, _) => HoldOpen(false);
        cm.IsOpen = true; e.Handled = true;
    }

    private void Badge_Click(object sender, RoutedEventArgs e)
    {
        var cm = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Top };
        cm.Items.Add(MenuKit.Item("MOG Ayarları", () => SettingsWindow.ShowSingleton(), "\uE713"));
        cm.Items.Add(MenuKit.Item("Güncellemeleri denetle", () => SettingsWindow.ShowSingleton("About"), "\uE895"));
        cm.Items.Add(new Separator());
        cm.Items.Add(MenuKit.Item("Klasik masaüstüne dön", () => App.Ctx.ExitToClassic(true), "\uE80F"));
        cm.Items.Add(MenuKit.Item("MOG'dan çık", () => App.Ctx.ExitToClassic(false), "\uE7E8"));
        HoldOpen(true); cm.Closed += (_, _) => HoldOpen(false);
        cm.IsOpen = true;
    }

    // ---------- Sağa/sola kaydırarak sayfa değiştirme ----------
    private void Root_Down(object sender, MouseButtonEventArgs e)
    {
        _swipeStartX = e.OriginalSource is Border or Grid ? e.GetPosition(this).X : double.NaN;
    }

    private void Root_Up(object sender, MouseButtonEventArgs e)
    {
        if (double.IsNaN(_swipeStartX)) return;
        var dx = e.GetPosition(this).X - _swipeStartX;
        _swipeStartX = double.NaN;
        if (Math.Abs(dx) > 90) Vm.NextPage(dx < 0 ? 1 : -1);
    }

    private void Root_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (e.OriginalSource is Border or Grid) Vm.NextPage(e.Delta < 0 ? 1 : -1);
    }

    private void Root_Manip(object sender, ManipulationCompletedEventArgs e)
    {
        var dx = e.TotalManipulation.Translation.X;
        if (Math.Abs(dx) > 90) Vm.NextPage(dx < 0 ? 1 : -1);
    }
}
