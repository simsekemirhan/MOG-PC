using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MOG.Native;
using MOG.Services;
using Windows.Devices.Radios;

namespace MOG.Views;

public partial class QuickSettingsWindow : Window
{
    private static QuickSettingsWindow? _instance;
    private readonly BarWindowBase _bar;
    private bool _user;
    private IntPtr _hwnd;

    public static void Toggle(BarWindowBase bar)
    {
        if (_instance != null) { _instance.Close(); return; }
        _instance = new QuickSettingsWindow(bar);
        _instance.Show();
    }

    private QuickSettingsWindow(BarWindowBase bar)
    {
        InitializeComponent();
        _bar = bar;
        DataContext = App.Ctx.Main;
        bar.HoldOpen(true);
        App.Ctx.Audio.Refresh();
        Devices.ItemsSource = App.Ctx.Audio.GetOutputDevices();
        _ = App.Ctx.Connectivity.RefreshRadios();
        App.Ctx.Connectivity.ReadNetwork();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            W.ToolWindowNoActivate(_hwnd, false);
            W.RoundCorners(_hwnd);
        };
        Loaded += (_, _) => Position();
        SizeChanged += (_, _) => Position();
        Deactivated += (_, _) => Close();
        Closed += (_, _) => { _instance = null; bar.HoldOpen(false); };
    }

    private void Position()
    {
        if (_hwnd == IntPtr.Zero) return;
        var m = _bar.Vm.Info;
        var dpi = VisualTreeHelper.GetDpi(this);
        int w = (int)(ActualWidth * dpi.DpiScaleX), h = (int)(ActualHeight * dpi.DpiScaleY);
        int x = m.Bounds.Right - w - (int)(12 * m.Scale);
        int y = _bar.IsTop ? _bar.ScreenRect.Bottom + (int)(8 * m.Scale) : _bar.ScreenRect.Top - h - (int)(8 * m.Scale);
        W.SetWindowPos(_hwnd, W.HWND_TOPMOST, x, y, 0, 0, W.SWP_NOSIZE);
    }

    private async void Wifi_Click(object s, RoutedEventArgs e) => await App.Ctx.Connectivity.ToggleAsync(RadioKind.WiFi);
    private async void Bt_Click(object s, RoutedEventArgs e) => await App.Ctx.Connectivity.ToggleAsync(RadioKind.Bluetooth);
    private void Mute_Click(object s, RoutedEventArgs e) => App.Ctx.Audio.ToggleMute();
    private void NetSettings_Click(object s, RoutedEventArgs e) { ShellLauncher.OpenUri("ms-settings:network"); Close(); }
    private void BtSettings_Click(object s, RoutedEventArgs e) { ShellLauncher.OpenUri("ms-settings:bluetooth"); Close(); }
    private void Sound_Click(object s, RoutedEventArgs e) { ShellLauncher.OpenUri("ms-settings:sound"); Close(); }

    private void Device_Click(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).DataContext is AudioDevice d)
        {
            App.Ctx.Audio.SetDefaultDevice(d.Id);
            Devices.ItemsSource = App.Ctx.Audio.GetOutputDevices();
        }
    }

    private void Vol_Down(object s, MouseButtonEventArgs e) => _user = true;
    private void Vol_Up(object s, MouseButtonEventArgs e) { VolSlider_Commit(); _user = false; }
    private void Vol_Wheel(object s, MouseWheelEventArgs e) { _user = true; App.Ctx.Audio.SetVolume(App.Ctx.Audio.Volume + (e.Delta > 0 ? 4 : -4)); _user = false; e.Handled = true; }
    private void Vol_Changed(object s, RoutedPropertyChangedEventArgs<double> e) { if (_user) App.Ctx.Audio.SetVolume(e.NewValue); }
    private void VolSlider_Commit() => App.Ctx.Audio.SetVolume(VolSlider.Value);
}
