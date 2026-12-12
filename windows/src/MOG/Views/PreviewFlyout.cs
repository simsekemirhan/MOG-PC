using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MOG.Native;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

/// <summary>Görev çubuğu simgesi üzerine gelince açılan gerçek pencere önizlemeleri (DWM küçük resimleri).</summary>
public sealed class PreviewFlyout : Window
{
    public TaskbarEntry Entry { get; }
    private readonly MonitorInfo _mon;
    private IntPtr _hwnd;
    private double _centerPx, _bottomPx;

    public PreviewFlyout(TaskbarEntry entry, MonitorInfo mon)
    {
        Entry = entry; _mon = mon;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; Topmost = true; ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight; UseLayoutRounding = true;
        Background = (Brush)Application.Current.FindResource("PanelSolidBrush");

        var cards = entry.Windows.Select(w => new CardVm { Info = w }).ToList();
        foreach (var c in cards) c.CloseRequested = _ => { if (cards.Count <= 1) Close(); };
        var panel = new WrapPanel { MaxWidth = 900 };
        foreach (var c in cards)
        {
            var card = new WindowCard { DataContext = c, Margin = new Thickness(4) };
            c.IsSelected = c.Info.IsActive;
            card.MouseLeftButtonUp += (_, e) => { App.Ctx.Windows.Focus(c.Info); Close(); };
            panel.Children.Add(card);
        }
        var title = new TextBlock { Text = entry.Name, FontSize = 12, Margin = new Thickness(6, 0, 0, 6), Foreground = (Brush)Application.Current.FindResource("MutedBrush") };
        Content = new Border
        {
            BorderBrush = (Brush)Application.Current.FindResource("BorderBrushSoft"), BorderThickness = new Thickness(1), Padding = new Thickness(10),
            Child = new StackPanel { Children = { title, panel } }
        };
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            W.ToolWindowNoActivate(_hwnd, true);
            W.RoundCorners(_hwnd);
            Position();
        };
        SizeChanged += (_, _) => Position();
    }

    public void PositionAt(double centerXpx, double barTopPx) { _centerPx = centerXpx; _bottomPx = barTopPx; Position(); }

    private void Position()
    {
        if (_hwnd == IntPtr.Zero || _centerPx == 0) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)(ActualWidth * dpi.DpiScaleX), h = (int)(ActualHeight * dpi.DpiScaleY);
        int x = (int)Math.Clamp(_centerPx - w / 2.0, _mon.Bounds.Left + 8, Math.Max(_mon.Bounds.Left + 8, _mon.Bounds.Right - w - 8));
        int y = (int)(_bottomPx - h - 8 * _mon.Scale);
        W.SetWindowPos(_hwnd, W.HWND_TOPMOST, x, y, 0, 0, W.SWP_NOSIZE | W.SWP_NOACTIVATE);
    }
}
