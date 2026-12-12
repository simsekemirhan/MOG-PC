using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Interop;
using System.Windows.Threading;
using MOG.Native;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

/// <summary>Üst/alt çubukların ortak tabanı: ekran kenarına sabitlenir, tüm pencerelerin üstündedir, odak çalmaz.</summary>
public abstract class BarWindowBase : Window
{
    public MonitorViewModel Vm { get; }
    public bool IsTop { get; }
    public bool Shown { get; private set; }
    public int KeepOpen { get; set; }
    public RECT ScreenRect { get; private set; }
    private readonly double _heightDip;
    private IntPtr _hwnd;

    protected BarWindowBase(MonitorViewModel vm, bool top, double heightDip)
    {
        Vm = vm; IsTop = top; _heightDip = heightDip;
        DataContext = vm;
        WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false; Topmost = true; ShowActivated = false; ResizeMode = ResizeMode.NoResize;
        SnapsToDevicePixels = true; UseLayoutRounding = true;
        ItemBehavior.SetMonitor(this, vm);
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            W.ToolWindowNoActivate(_hwnd, true);
            Place();
        };
        DpiChanged += (_, _) => Place();
    }

    public void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        var m = Vm.Info;
        int h = (int)Math.Round(_heightDip * m.Scale);
        int y = IsTop ? m.Bounds.Top : m.Bounds.Bottom - h;
        ScreenRect = new RECT { Left = m.Bounds.Left, Top = y, Right = m.Bounds.Right, Bottom = y + h };
        W.SetWindowPos(_hwnd, W.HWND_TOPMOST, m.Bounds.Left, y, m.Bounds.Width, h, W.SWP_NOACTIVATE | W.SWP_SHOWWINDOW);
    }

    public void ShowBar() { Opacity = 1; Show(); Shown = true; Place(); }

    public void SetShown(bool on)
    {
        if (on == Shown) return;
        Shown = on;
        if (on)
        {
            Show(); Place();
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
        }
        else
        {
            var a = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(140));
            a.Completed += (_, _) => { if (!Shown) { Hide(); } };
            BeginAnimation(OpacityProperty, a);
        }
    }

    /// <summary>Çubuktan açılan menü/flyout açıkken çubuğun gizlenmesini engeller.</summary>
    public void HoldOpen(bool hold) => KeepOpen = Math.Max(0, KeepOpen + (hold ? 1 : -1));
}

/// <summary>Fare ekran kenarına gelince çubukları açar; tam ekran uygulamalarda gizler. Olay değil, hafif zamanlayıcı (150 ms).</summary>
public sealed class BarController
{
    private readonly MogContext _ctx;
    private readonly DispatcherTimer _t = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly Dictionary<BarWindowBase, DateTime> _lastInside = new();

    public BarController(MogContext ctx) { _ctx = ctx; _t.Tick += (_, _) => Tick(); _t.Start(); }
    public void Reset() => _lastInside.Clear();
    public void Stop() => _t.Stop();

    private void Tick()
    {
        var s = _ctx.Settings.Data;
        if (_ctx.Hosts.Count == 0 || _ctx.Exiting) return;
        W.GetCursorPos(out var c);
        bool pinned = !s.AutoHideBars || _ctx.Windows.IsShellDesktopForeground() || !_ctx.Windows.Windows.Any(w => !w.IsMinimized);
        var now = DateTime.UtcNow;
        foreach (var h in _ctx.Hosts.ToList())
        {
            bool fullscreen = s.SuppressBarsInFullscreen && _ctx.Windows.IsFullscreenOn(h.Info);
            foreach (BarWindowBase bar in new BarWindowBase[] { h.Top, h.Bottom })
            {
                bool want;
                if (fullscreen) want = false;
                else if (pinned) want = true;
                else
                {
                    var r = bar.ScreenRect;
                    bool edge = h.Info.Contains(c.X, c.Y) && (bar.IsTop ? c.Y <= h.Info.Bounds.Top + 1 : c.Y >= h.Info.Bounds.Bottom - 2);
                    bool inside = bar.Shown && c.X >= r.Left && c.X < r.Right && c.Y >= r.Top - 6 && c.Y < r.Bottom + 6;
                    if (edge || inside || bar.KeepOpen > 0) { _lastInside[bar] = now; want = true; }
                    else want = bar.Shown && _lastInside.TryGetValue(bar, out var t) && (now - t).TotalMilliseconds < 600;
                }
                bar.SetShown(want);
            }
        }
    }
}

/// <summary>Alt+Tab oturumunu yönetir: MRU sıralaması, yineleme, onay/iptal.</summary>
public sealed class AltTabController
{
    private readonly MogContext _ctx;
    private AltTabWindow? _win;
    private readonly List<IntPtr> _mru = new();

    public AltTabController(MogContext ctx)
    {
        _ctx = ctx;
        ctx.Windows.ForegroundChanged += () =>
        {
            var fg = ctx.Windows.Foreground;
            _mru.Remove(fg); _mru.Insert(0, fg);
            if (_mru.Count > 60) _mru.RemoveRange(60, _mru.Count - 60);
        };
        ctx.AltTab.Step += Step;
        ctx.AltTab.Commit += () => { _win?.CommitSelection(); _win = null; };
        ctx.AltTab.Cancel += () => { _win?.CloseOverlay(); _win = null; };
    }

    private void Step(bool reverse)
    {
        if (_win == null || !_win.IsVisible)
        {
            _ctx.Windows.Refresh();
            var list = _ctx.Windows.Windows.OrderBy(w => { int i = _mru.IndexOf(w.Handle); return i < 0 ? int.MaxValue : i; }).ToList();
            if (list.Count == 0) { _ctx.AltTab.EndSession(); return; }
            W.GetCursorPos(out var p);
            var mon = _ctx.Monitors.FromPoint(p.X, p.Y) ?? _ctx.Monitors.Primary;
            _win = new AltTabWindow(list, mon);
            _win.Show();
        }
        _win.Move(reverse ? -1 : 1);
    }
}
