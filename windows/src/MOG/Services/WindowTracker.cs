using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MOG.Native;

namespace MOG.Services;

public sealed partial class WindowInfo : ObservableObject
{
    public IntPtr Handle { get; init; }
    public uint Pid { get; init; }
    public string ExePath { get; init; } = "";
    public string ProcessName { get; init; } = "";
    /// <summary>Aynı uygulamanın pencerelerini gruplamak için anahtar.</summary>
    public string GroupKey { get; init; } = "";
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private bool _isMinimized;
    [ObservableProperty] private bool _isActive;
    private ImageSource? _icon;
    private bool _iconTried;

    public ImageSource? Icon
    {
        get
        {
            if (_icon == null && !_iconTried)
            {
                _iconTried = true;
                _icon = LoadIcon();
                if (_icon == null) IconService.Request(ExePath, 64, false, i => { _icon = i; OnPropertyChanged(nameof(Icon)); });
            }
            return _icon;
        }
    }

    public string ShortTitle => Title.Length > 42 ? Title[..40] + "…" : Title;
    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(ShortTitle));

    private ImageSource? LoadIcon()
    {
        foreach (var kind in new[] { 1, 2, 0 })
        {
            W.SendMessageTimeout(Handle, W.WM_GETICON, (IntPtr)kind, IntPtr.Zero, 2, 40, out var h);
            if (h != IntPtr.Zero) { var s = IconService.FromHIcon(h); if (s != null) return s; }
        }
        var c = W.GetClassLongPtr(Handle, -14);
        return c != IntPtr.Zero ? IconService.FromHIcon(c) : null;
    }
}

/// <summary>Gerçek pencere listesi; WinEvent kancalarıyla olay tabanlı (sürekli tarama yok).</summary>
public sealed class WindowTracker
{
    private readonly List<WinEventProc> _procs = new();
    private readonly List<IntPtr> _hooks = new();
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly Dictionary<uint, string?> _pathCache = new();
    private readonly uint _ownPid = (uint)Environment.ProcessId;

    public ObservableCollection<WindowInfo> Windows { get; } = new();
    public IntPtr Foreground { get; private set; }
    public event Action? Changed;
    public event Action? ForegroundChanged;

    public void Start()
    {
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
        Hook(W.EVENT_SYSTEM_FOREGROUND, W.EVENT_SYSTEM_MINIMIZEEND);
        Hook(W.EVENT_OBJECT_CREATE, W.EVENT_OBJECT_NAMECHANGE);
        Refresh();
    }

    private void Hook(uint min, uint max)
    {
        WinEventProc p = (hook, evt, hwnd, idObj, idChild, thr, time) =>
        {
            if (idObj != 0 || idChild != 0 || hwnd == IntPtr.Zero) return;
            if (evt == W.EVENT_SYSTEM_FOREGROUND)
            {
                Foreground = hwnd;
                ForegroundChanged?.Invoke();
            }
            if (!_debounce.IsEnabled) _debounce.Start();
        };
        _procs.Add(p);
        _hooks.Add(W.SetWinEventHook(min, max, IntPtr.Zero, p, 0, 0, W.WINEVENT_OUTOFCONTEXT | W.WINEVENT_SKIPOWNPROCESS));
    }

    public void Stop() { foreach (var h in _hooks) W.UnhookWinEvent(h); _hooks.Clear(); }

    public void Refresh()
    {
        Foreground = W.GetForegroundWindow();
        var found = new List<(IntPtr h, string title, uint pid)>();
        W.EnumWindows((h, _) =>
        {
            if (!W.IsWindowVisible(h)) return true;
            long ex = W.GetWindowLongPtr(h, W.GWL_EXSTYLE).ToInt64();
            if ((ex & W.WS_EX_TOOLWINDOW) != 0 && (ex & W.WS_EX_APPWINDOW) == 0) return true;
            if (W.GetWindow(h, 4) != IntPtr.Zero && (ex & W.WS_EX_APPWINDOW) == 0) return true;
            var title = W.GetTitle(h);
            if (string.IsNullOrWhiteSpace(title) || title == "Program Manager") return true;
            if (W.IsCloaked(h)) return true;
            W.GetWindowThreadProcessId(h, out uint pid);
            if (pid == _ownPid) return true;
            found.Add((h, title, pid));
            return true;
        }, IntPtr.Zero);

        bool changed = false;
        var alive = new HashSet<IntPtr>(found.Select(f => f.h));
        for (int i = Windows.Count - 1; i >= 0; i--)
            if (!alive.Contains(Windows[i].Handle)) { Windows.RemoveAt(i); changed = true; }

        foreach (var f in found)
        {
            var existing = Windows.FirstOrDefault(w => w.Handle == f.h);
            if (existing == null)
            {
                var path = PathOf(f.pid) ?? "";
                var name = string.IsNullOrEmpty(path) ? "" : Path.GetFileNameWithoutExtension(path);
                bool uwpHost = name.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);
                existing = new WindowInfo
                {
                    Handle = f.h, Pid = f.pid, ExePath = path, ProcessName = name,
                    GroupKey = uwpHost ? "uwp:" + f.h : (string.IsNullOrEmpty(path) ? "pid:" + f.pid : path.ToLowerInvariant())
                };
                Windows.Add(existing);
                changed = true;
            }
            if (existing.Title != f.title) { existing.Title = f.title; }
            existing.IsMinimized = W.IsIconic(f.h);
            existing.IsActive = f.h == Foreground;
        }
        Changed?.Invoke();
    }

    private string? PathOf(uint pid)
    {
        if (_pathCache.TryGetValue(pid, out var p) && p != null) return p;
        p = W.GetProcessPath(pid);
        if (_pathCache.Count > 300) _pathCache.Clear();
        _pathCache[pid] = p;
        return p;
    }

    // ---- Eylemler ----
    public void Focus(WindowInfo w)
    {
        if (!W.IsWindow(w.Handle)) { Refresh(); return; }
        W.Activate(w.Handle);
    }

    public void Close(WindowInfo w) => W.PostMessage(w.Handle, W.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    public void Minimize(WindowInfo w) => W.ShowWindow(w.Handle, W.SW_MINIMIZE);
    public void Maximize(WindowInfo w) => W.ShowWindow(w.Handle, W.IsZoomed(w.Handle) ? W.SW_RESTORE : W.SW_MAXIMIZE);
    public void Restore(WindowInfo w) => W.ShowWindow(w.Handle, W.SW_RESTORE);

    /// <summary>Tıklama davranışı: etkinse küçült, değilse öne getir.</summary>
    public void Toggle(WindowInfo w)
    {
        if (w.IsActive && !w.IsMinimized) Minimize(w); else Focus(w);
    }

    public void MoveToMonitor(WindowInfo w, MonitorInfo dst, MonitorService monitors)
    {
        var src = monitors.FromWindow(w.Handle);
        bool max = W.IsZoomed(w.Handle);
        if (max) W.ShowWindow(w.Handle, W.SW_RESTORE);
        W.GetWindowRect(w.Handle, out var r);
        int width = Math.Min(r.Width, dst.Work.Width), height = Math.Min(r.Height, dst.Work.Height);
        int x = dst.Work.Left, y = dst.Work.Top;
        if (src != null)
        {
            x = dst.Work.Left + (int)((r.Left - src.Work.Left) * (double)dst.Work.Width / Math.Max(1, src.Work.Width));
            y = dst.Work.Top + (int)((r.Top - src.Work.Top) * (double)dst.Work.Height / Math.Max(1, src.Work.Height));
        }
        x = Math.Clamp(x, dst.Work.Left, Math.Max(dst.Work.Left, dst.Work.Right - width));
        y = Math.Clamp(y, dst.Work.Top, Math.Max(dst.Work.Top, dst.Work.Bottom - height));
        W.SetWindowPos(w.Handle, IntPtr.Zero, x, y, width, height, W.SWP_NOZORDER | W.SWP_NOACTIVATE);
        if (max) W.ShowWindow(w.Handle, W.SW_MAXIMIZE);
    }

    /// <summary>Ön plan pencere (MOG dışı) bu monitörü tam ekran kaplıyor mu? (oyun/video)</summary>
    public bool IsFullscreenOn(MonitorInfo m)
    {
        var fg = W.GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        W.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == _ownPid) return false;
        var cls = W.GetClass(fg);
        if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd") return false;
        if (!W.GetWindowRect(fg, out var r)) return false;
        return r.Left <= m.Bounds.Left && r.Top <= m.Bounds.Top && r.Right >= m.Bounds.Right && r.Bottom >= m.Bounds.Bottom
               && (W.GetWindowLongPtr(fg, W.GWL_STYLE).ToInt64() & 0x00C00000 /*WS_CAPTION*/) != 0x00C00000;
    }

    public bool IsShellDesktopForeground()
    {
        var fg = W.GetForegroundWindow();
        if (fg == IntPtr.Zero) return true;
        W.GetWindowThreadProcessId(fg, out uint pid);
        if (pid == _ownPid) return true;
        var cls = W.GetClass(fg);
        return cls is "Progman" or "WorkerW";
    }
}
