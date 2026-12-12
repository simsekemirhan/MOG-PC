using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MOG.Native;
using MOG.Services;

namespace MOG.Views;

/// <summary>Kod ile oluşturulan, temaya uyumlu onay/giriş pencereleri.</summary>
public static class Dialogs
{
    private static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    private static Window Base(string title, double width)
    {
        var w = new Window
        {
            Title = title, Width = width, SizeToContent = SizeToContent.Height, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = Res("PanelSolidBrush"), FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI")
        };
        w.SourceInitialized += (_, _) => { var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; W.RoundCorners(h); ThemeService.DarkTitle(h); };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.DialogResult = false; };
        return w;
    }

    private static TextBlock Text(string t, double size, bool muted = false, FontWeight? weight = null) =>
        new() { Text = t, FontSize = size, TextWrapping = TextWrapping.Wrap, Foreground = Res(muted ? "MutedBrush" : "TextBrush"), FontWeight = weight ?? FontWeights.Normal };

    private static Button Btn(string text, bool accent, Window w, bool result)
    {
        var b = new Button { Content = text, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), Style = (Style)Application.Current.FindResource(accent ? "AccentButton" : "OutlineButton") };
        b.Click += (_, _) => w.DialogResult = result;
        return b;
    }

    public static Task<bool> ConfirmAsync(string title, string message, string okText = "Tamam")
    {
        var tcs = new TaskCompletionSource<bool>();
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var w = Base(title, 460);
            var panel = new StackPanel { Margin = new Thickness(24) };
            panel.Children.Add(Text(title, 17, false, FontWeights.SemiBold));
            var msg = Text(message, 13.5, true); msg.Margin = new Thickness(0, 12, 0, 20); panel.Children.Add(msg);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            row.Children.Add(Btn("İptal", false, w, false));
            var ok = Btn(okText, true, w, true); ok.IsDefault = true; row.Children.Add(ok);
            panel.Children.Add(row);
            w.Content = new Border { BorderBrush = Res("BorderBrushSoft"), BorderThickness = new Thickness(1), Child = panel };
            tcs.SetResult(w.ShowDialog() == true);
        }));
        return tcs.Task;
    }

    public static Task<string?> PromptAsync(string title, string label, string initial = "", string okText = "Tamam")
    {
        var tcs = new TaskCompletionSource<string?>();
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var w = Base(title, 420);
            var panel = new StackPanel { Margin = new Thickness(24) };
            panel.Children.Add(Text(title, 17, false, FontWeights.SemiBold));
            var l = Text(label, 13, true); l.Margin = new Thickness(0, 10, 0, 8); panel.Children.Add(l);
            var tb = new TextBox { Text = initial, Style = (Style)Application.Current.FindResource("BoxedTextBox"), Margin = new Thickness(0, 0, 0, 18) };
            panel.Children.Add(tb);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            row.Children.Add(Btn("İptal", false, w, false));
            var ok = Btn(okText, true, w, true); ok.IsDefault = true; row.Children.Add(ok);
            panel.Children.Add(row);
            w.Content = new Border { BorderBrush = Res("BorderBrushSoft"), BorderThickness = new Thickness(1), Child = panel };
            w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
            var r = w.ShowDialog() == true ? tb.Text.Trim() : null;
            tcs.SetResult(string.IsNullOrEmpty(r) ? null : r);
        }));
        return tcs.Task;
    }

    public static void Info(string title, string message)
    {
        Application.Current.Dispatcher.Invoke(() =>
        {
            var w = Base(title, 520);
            var panel = new StackPanel { Margin = new Thickness(24) };
            panel.Children.Add(Text(title, 17, false, FontWeights.SemiBold));
            var sv = new ScrollViewer { MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 12, 0, 18), Content = Text(message, 13, true) };
            panel.Children.Add(sv);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = Btn("Kapat", true, w, true); ok.IsDefault = true; row.Children.Add(ok);
            panel.Children.Add(row);
            w.Content = new Border { BorderBrush = Res("BorderBrushSoft"), BorderThickness = new Thickness(1), Child = panel };
            w.ShowDialog();
        });
    }
}
