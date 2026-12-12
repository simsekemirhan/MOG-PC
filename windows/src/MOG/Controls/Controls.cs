using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MOG.Native;

namespace MOG.Controls;

// ---------------- Dönüştürücüler ----------------
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => string.Equals(v?.ToString(), p?.ToString(), StringComparison.OrdinalIgnoreCase);
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public sealed class EqMultiConverter : IMultiValueConverter
{
    public object Convert(object[] v, Type t, object p, CultureInfo c) => v.Length >= 2 && string.Equals(v[0]?.ToString(), v[1]?.ToString(), StringComparison.OrdinalIgnoreCase);
    public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class NotEmptyToVisibility : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => string.IsNullOrEmpty(v?.ToString()) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public sealed class NullToVisibility : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => v == null ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public sealed class InverseBoolToVisibility : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => v is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public sealed class PercentToWidthConverter : IMultiValueConverter
{
    public object Convert(object[] v, Type t, object p, CultureInfo c)
        => v.Length >= 2 && v[0] is double pct && v[1] is double w ? Math.Max(0, w * pct / 100.0) : 0.0;
    public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) => throw new NotSupportedException();
}

// ---------------- Gerçek pencere önizlemesi (DWM thumbnail) ----------------
/// <summary>Bir pencerenin canlı DWM küçük resmini bu elemanın alanına çizer.</summary>
public sealed class ThumbnailControl : FrameworkElement
{
    public static readonly DependencyProperty SourceHandleProperty =
        DependencyProperty.Register(nameof(SourceHandle), typeof(long), typeof(ThumbnailControl), new PropertyMetadata(0L, (d, _) => ((ThumbnailControl)d).Reconnect()));

    public long SourceHandle { get => (long)GetValue(SourceHandleProperty); set => SetValue(SourceHandleProperty, value); }

    private IntPtr _thumb;
    private IntPtr _dest;

    public ThumbnailControl()
    {
        Loaded += (_, _) => Reconnect();
        Unloaded += (_, _) => Disconnect();
        SizeChanged += (_, _) => UpdateRect();
        LayoutUpdated += (_, _) => UpdateRect();
        IsVisibleChanged += (_, _) => UpdateRect();
    }

    private void Disconnect()
    {
        if (_thumb != IntPtr.Zero) { W.DwmUnregisterThumbnail(_thumb); _thumb = IntPtr.Zero; }
    }

    private void Reconnect()
    {
        Disconnect();
        if (SourceHandle == 0 || !IsLoaded) return;
        if (PresentationSource.FromVisual(this) is not HwndSource src) return;
        _dest = src.Handle;
        if (W.DwmRegisterThumbnail(_dest, (IntPtr)SourceHandle, out _thumb) != 0) { _thumb = IntPtr.Zero; return; }
        UpdateRect();
    }

    private void UpdateRect()
    {
        if (_thumb == IntPtr.Zero) return;
        if (PresentationSource.FromVisual(this) is not HwndSource src || src.RootVisual is not Visual root) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        Rect r;
        try { r = TransformToAncestor(root).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight)); } catch { return; }

        // En-boy oranını koru
        W.DwmQueryThumbnailSourceSize(_thumb, out var ss);
        double dw = r.Width * dpi.DpiScaleX, dh = r.Height * dpi.DpiScaleY;
        double x = r.X * dpi.DpiScaleX, y = r.Y * dpi.DpiScaleY;
        if (ss.cx > 0 && ss.cy > 0 && dw > 0 && dh > 0)
        {
            double k = Math.Min(dw / ss.cx, dh / ss.cy);
            double w = ss.cx * k, h = ss.cy * k;
            x += (dw - w) / 2; y += (dh - h) / 2; dw = w; dh = h;
        }
        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = W.DWM_TNP_RECTDESTINATION | W.DWM_TNP_VISIBLE | W.DWM_TNP_OPACITY | W.DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT { Left = (int)x, Top = (int)y, Right = (int)(x + dw), Bottom = (int)(y + dh) },
            opacity = 255, fVisible = IsVisible && ActualWidth > 4, fSourceClientAreaOnly = false
        };
        W.DwmUpdateThumbnailProperties(_thumb, ref props);
    }
}

// ---------------- Duvar kâğıdı ----------------
/// <summary>Dahili vektör duvar kâğıtları (preset:aurora/night/dusk) veya kullanıcı görseli.</summary>
public sealed class WallpaperView : Border
{
    public static readonly DependencyProperty SourceKeyProperty =
        DependencyProperty.Register(nameof(SourceKey), typeof(string), typeof(WallpaperView), new PropertyMetadata("preset:aurora", (d, _) => ((WallpaperView)d).Rebuild()));
    public string SourceKey { get => (string)GetValue(SourceKeyProperty); set => SetValue(SourceKeyProperty, value); }
    public int DecodeWidth { get; set; } = 1920;

    public WallpaperView() { ClipToBounds = true; Loaded += (_, _) => { if (Child == null) Rebuild(); }; }

    private void Rebuild()
    {
        var key = SourceKey ?? "preset:aurora";
        if (!key.StartsWith("preset:") && File.Exists(key))
        {
            try
            {
                var bi = new BitmapImage();
                bi.BeginInit(); bi.UriSource = new Uri(key); bi.DecodePixelWidth = Math.Min(DecodeWidth, 3840); bi.CacheOption = BitmapCacheOption.OnLoad; bi.EndInit(); bi.Freeze();
                Child = new Image { Source = bi, Stretch = Stretch.UniformToFill };
                RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
                return;
            }
            catch { }
        }
        Child = new Viewbox { Stretch = Stretch.UniformToFill, Child = BuildPreset(key.Replace("preset:", "")) };
    }

    private static Brush Lin(string a, string b, double ang = 90)
        => new LinearGradientBrush((Color)ColorConverter.ConvertFromString(a), (Color)ColorConverter.ConvertFromString(b), ang);

    private static Canvas BuildPreset(string name)
    {
        var (top, mid, bot, glow1, glow2, mtn1, mtn2) = name switch
        {
            "night" => ("#050A22", "#0B1B4D", "#10256B", "#2E6BFF", "#4FD1FF", "#0A1230", "#060B20"),
            "dusk" => ("#140A2E", "#2B1360", "#5B2A86", "#B26BFF", "#FF7AC8", "#1B0F3C", "#0F0724"),
            _ => ("#070B26", "#12195A", "#2B2377", "#5B6CFF", "#B16BFF", "#0C1238", "#070A22")
        };
        var cv = new Canvas { Width = 1920, Height = 1080 };
        cv.Children.Add(new System.Windows.Shapes.Rectangle { Width = 1920, Height = 1080, Fill = new LinearGradientBrush(new GradientStopCollection {
            new((Color)ColorConverter.ConvertFromString(top), 0), new((Color)ColorConverter.ConvertFromString(mid), 0.55), new((Color)ColorConverter.ConvertFromString(bot), 1) }, 90) });

        void Glow(double x, double y, double w, double h, string c, double a)
        {
            var col = (Color)ColorConverter.ConvertFromString(c);
            var e = new System.Windows.Shapes.Ellipse { Width = w, Height = h, Fill = new RadialGradientBrush(Color.FromArgb((byte)(255 * a), col.R, col.G, col.B), Color.FromArgb(0, col.R, col.G, col.B)) };
            Canvas.SetLeft(e, x); Canvas.SetTop(e, y); cv.Children.Add(e);
        }
        Glow(250, -80, 1100, 620, glow1, 0.55);
        Glow(900, 40, 1000, 520, glow2, 0.42);
        Glow(1300, 300, 700, 400, glow1, 0.3);

        var rnd = new Random(name.GetHashCode() & 0xFFFF);
        for (int i = 0; i < 90; i++)
        {
            double s = rnd.NextDouble() * 2 + 0.6;
            var st = new System.Windows.Shapes.Ellipse { Width = s, Height = s, Fill = Brushes.White, Opacity = rnd.NextDouble() * 0.7 + 0.15 };
            Canvas.SetLeft(st, rnd.NextDouble() * 1920); Canvas.SetTop(st, rnd.NextDouble() * 520); cv.Children.Add(st);
        }

        Polygon(cv, mtn1, "0,720 160,600 300,660 470,470 640,640 780,560 960,700 1130,520 1300,650 1480,560 1680,680 1800,610 1920,690 1920,800 0,800", 0.95);
        Polygon(cv, mtn2, "0,800 120,740 300,790 520,700 740,780 980,710 1200,790 1420,720 1640,790 1790,740 1920,790 1920,830 0,830", 1);
        // Orman silueti
        var tree = new System.Windows.Shapes.Path { Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(mtn2)), Data = Geometry.Parse(
            string.Concat(Enumerable.Range(0, 38).Select(i => { double x = i * 52 + (i % 3) * 9, h = 70 + (i * 37 % 60); return $"M{x},830 L{x + 22},{830 - h} L{x + 44},830 Z "; }))) };
        cv.Children.Add(tree);
        // Göl + yansıma
        var lake = new System.Windows.Shapes.Rectangle { Width = 1920, Height = 250, Fill = new LinearGradientBrush(new GradientStopCollection {
            new((Color)ColorConverter.ConvertFromString(bot), 0), new((Color)ColorConverter.ConvertFromString(mid), 1) }, 90), Opacity = 0.96 };
        Canvas.SetTop(lake, 830); cv.Children.Add(lake);
        var refl = new System.Windows.Shapes.Rectangle { Width = 1500, Height = 200, Fill = new LinearGradientBrush(Color.FromArgb(120, 140, 120, 255), Colors.Transparent, 90), Opacity = 0.5 };
        Canvas.SetLeft(refl, 210); Canvas.SetTop(refl, 840); cv.Children.Add(refl);
        return cv;
    }

    private static void Polygon(Canvas cv, string color, string points, double op)
    {
        var p = new System.Windows.Shapes.Polygon { Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)), Points = PointCollection.Parse(points), Opacity = op };
        cv.Children.Add(p);
    }
}
