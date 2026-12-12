using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MOG.Native;
using MOG.Services;

namespace MOG.Views;

public partial class AltTabWindow : Window
{
    private readonly List<CardVm> _cards;
    private readonly MonitorInfo _mon;
    private int _index;
    private IntPtr _hwnd;

    public AltTabWindow(List<WindowInfo> windows, MonitorInfo mon)
    {
        InitializeComponent();
        _mon = mon;
        _cards = windows.Select(w => new CardVm { Info = w }).ToList();
        foreach (var c in _cards) c.CloseRequested = OnCardClosed;
        List.ItemsSource = _cards;
        CountText.Text = $"Açık Pencereler ({_cards.Count})";
        List.MaxWidth = Math.Max(500, Math.Min(1180, mon.Bounds.Width / mon.Scale * 0.9));
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            W.ToolWindowNoActivate(_hwnd, true);
            W.RoundCorners(_hwnd);
            Center();
        };
        SizeChanged += (_, _) => Center();
        Loaded += (_, _) =>
        {
            Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130)));
            Scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(140)));
            Scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(140)));
        };
        Select(0);
    }

    private void Center()
    {
        if (_hwnd == IntPtr.Zero) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)(ActualWidth * dpi.DpiScaleX), h = (int)(ActualHeight * dpi.DpiScaleY);
        int x = _mon.Bounds.Left + (_mon.Bounds.Width - w) / 2, y = _mon.Bounds.Top + (_mon.Bounds.Height - h) / 2;
        W.SetWindowPos(_hwnd, W.HWND_TOPMOST, x, y, 0, 0, W.SWP_NOSIZE | W.SWP_NOACTIVATE);
    }

    private void Select(int i)
    {
        if (_cards.Count == 0) return;
        _index = (i % _cards.Count + _cards.Count) % _cards.Count;
        for (int k = 0; k < _cards.Count; k++) _cards[k].IsSelected = k == _index;
    }

    public void Move(int delta) => Select(_index + delta);

    public void CommitSelection()
    {
        var target = _cards.Count > 0 ? _cards[_index].Info : null;
        Close();
        if (target != null) App.Ctx.Windows.Focus(target);
    }

    public void CloseOverlay() { Close(); }

    protected override void OnClosed(EventArgs e) { App.Ctx.AltTab.EndSession(); base.OnClosed(e); }

    private void OnCardClosed(CardVm c)
    {
        _cards.Remove(c);
        if (_cards.Count == 0) { Close(); return; }
        List.ItemsSource = null; List.ItemsSource = _cards;
        CountText.Text = $"Açık Pencereler ({_cards.Count})";
        Select(_index);
    }

    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is CardVm c) { Select(_cards.IndexOf(c)); CommitSelection(); }
    }

    private void Card_Enter(object sender, MouseEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is CardVm c) Select(_cards.IndexOf(c));
    }

    private void Standard_Click(object sender, RoutedEventArgs e)
    {
        App.Ctx.Settings.Data.UseMogAltTab = false; App.Ctx.AltTab.Enabled = false; App.Ctx.Settings.Save();
        App.Ctx.Main.ShowToast("Standart Windows Alt+Tab etkin. Ayarlar'dan MOG Alt+Tab'ı yeniden açabilirsiniz.");
        Close();
    }
}
