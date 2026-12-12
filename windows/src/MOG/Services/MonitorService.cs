using System.Windows.Threading;
using Microsoft.Win32;
using MOG.Native;

namespace MOG.Services;

public sealed class MonitorInfo
{
    public string Id { get; init; } = "";
    public int Index { get; set; }
    public bool IsPrimary { get; init; }
    /// <summary>Fiziksel piksel cinsinden (negatif koordinatlar dahil) sanal ekran dikdörtgeni.</summary>
    public RECT Bounds { get; init; }
    public RECT Work { get; init; }
    public double Scale { get; init; } = 1.0;
    public IntPtr Handle { get; init; }
    public int PixelWidth => Bounds.Width;
    public int PixelHeight => Bounds.Height;
    public string Resolution => $"{Bounds.Width}×{Bounds.Height}";
    public string Title => $"Ekran {Index + 1}" + (IsPrimary ? " (Ana)" : "");
    public bool Contains(int x, int y) => x >= Bounds.Left && x < Bounds.Right && y >= Bounds.Top && y < Bounds.Bottom;
}

/// <summary>Tüm monitörleri algılar (farklı DPI, negatif koordinat, çözünürlük değişimi).</summary>
public sealed class MonitorService
{
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(700) };
    public List<MonitorInfo> Monitors { get; private set; } = new();
    public event Action? Changed;

    public MonitorService()
    {
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); Changed?.Invoke(); };
        SystemEvents.DisplaySettingsChanged += (_, _) => { _debounce.Stop(); _debounce.Start(); };
    }

    public void Refresh()
    {
        var list = new List<MonitorInfo>();
        W.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr h, IntPtr dc, ref RECT rc, IntPtr d) =>
        {
            var mi = new MONITORINFOEX { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFOEX>() };
            if (!W.GetMonitorInfo(h, ref mi)) return true;
            double scale = 1.0;
            try { if (W.GetDpiForMonitor(h, 0, out uint dx, out _) == 0 && dx > 0) scale = dx / 96.0; } catch { }
            list.Add(new MonitorInfo { Id = mi.szDevice, IsPrimary = (mi.dwFlags & 1) != 0, Bounds = mi.rcMonitor, Work = mi.rcWork, Scale = scale, Handle = h });
            return true;
        }, IntPtr.Zero);

        list = list.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();
        for (int i = 0; i < list.Count; i++) list[i].Index = i;
        Monitors = list;
    }

    public MonitorInfo Primary => Monitors.FirstOrDefault(m => m.IsPrimary) ?? Monitors[0];

    public MonitorInfo? FromPoint(int x, int y) => Monitors.FirstOrDefault(m => m.Contains(x, y));

    public MonitorInfo? FromWindow(IntPtr hwnd)
    {
        var h = W.MonitorFromWindow(hwnd, 2 /*NEAREST*/);
        return Monitors.FirstOrDefault(m => m.Handle == h) ?? Primary;
    }

    public MonitorInfo? ById(string? id) => Monitors.FirstOrDefault(m => m.Id == id);
}
