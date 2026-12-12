using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using MOG.Native;

namespace MOG.Services;

/// <summary>
/// Windows masaüstü entegrasyonu: simge gizleme/geri yükleme, görev çubuğu otomatik gizleme,
/// kalp atışı + bağımsız Watchdog süreci, acil durum kısayolu, Explorer yeniden başlatma tespiti.
/// Explorer'a dokunulmaz; yalnızca belgelenmiş/geri alınabilir işlemler kullanılır.
/// </summary>
public sealed class ShellIntegration
{
    private const int HotkeyEmergency = 0x4D01;
    private readonly DispatcherTimer _heartbeat = new() { Interval = TimeSpan.FromSeconds(3) };
    private HwndSource? _msgWindow;
    private uint _taskbarCreatedMsg;
    private bool? _taskbarWasAutoHide;
    private uint _origState = 2;
    private bool _iconsHidden, _taskbarChanged;
    private Process? _watchdog;

    public event Action? EmergencyRequested;
    public bool IconsHidden => _iconsHidden;

    public void Start(Action emergency)
    {
        EmergencyRequested += emergency;
        _taskbarCreatedMsg = W.RegisterWindowMessage("TaskbarCreated");

        var p = new HwndSourceParameters("MOG.MessageWindow") { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 };
        _msgWindow = new HwndSource(p);
        _msgWindow.AddHook(MsgHook);
        W.RegisterHotKey(_msgWindow.Handle, HotkeyEmergency, 0x0002 | 0x0001 | 0x0004, 0x4D); // Ctrl+Alt+Shift+M

        try { _origState = GetTaskbarState(); _taskbarWasAutoHide = (_origState & 1) != 0; } catch { }
        WriteRecovery();
        _heartbeat.Tick += (_, _) => Beat();
        _heartbeat.Start();
        Beat();
        StartWatchdog();
    }

    private IntPtr MsgHook(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == W.WM_HOTKEY && wp.ToInt32() == HotkeyEmergency) { handled = true; EmergencyRequested?.Invoke(); }
        else if (_taskbarCreatedMsg != 0 && (uint)msg == _taskbarCreatedMsg)
        {
            // Explorer yeniden başladı: durumu yeniden uygula.
            handled = true;
            Application.Current.Dispatcher.BeginInvoke(new Action(async () =>
            {
                await Task.Delay(1500);
                if (_iconsHidden) HideDesktopIcons();
            }));
        }
        return IntPtr.Zero;
    }

    private void Beat()
    {
        try { File.WriteAllText(AppPaths.Heartbeat, DateTime.UtcNow.Ticks.ToString()); } catch { }
    }

    private void WriteRecovery()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Data);
            File.WriteAllText(AppPaths.Recovery, JsonSerializer.Serialize(new
            {
                pid = Environment.ProcessId,
                taskbarWasAutoHide = _taskbarWasAutoHide, taskbarState = _origState,
                iconsHidden = _iconsHidden,
                time = DateTime.Now
            }));
        }
        catch { }
    }

    private void StartWatchdog()
    {
        try
        {
            var exe = Path.Combine(AppPaths.ExeDir, "MOG.Watchdog.exe");
            if (!File.Exists(exe)) { AppPaths.Log_("watchdog bulunamadı"); return; }
            _watchdog = Process.Start(new ProcessStartInfo(exe, $"{Environment.ProcessId} \"{AppPaths.Recovery}\" \"{AppPaths.Heartbeat}\"")
            { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception ex) { AppPaths.Log_("watchdog: " + ex.Message); }
    }

    // ---- Masaüstü simgeleri ----
    public static IntPtr FindDesktopListView()
    {
        var progman = W.FindWindow("Progman", null);
        var defView = W.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            IntPtr found = IntPtr.Zero;
            W.EnumWindows((h, _) =>
            {
                var dv = W.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero) { found = dv; return false; }
                return true;
            }, IntPtr.Zero);
            defView = found;
        }
        return defView == IntPtr.Zero ? IntPtr.Zero : W.FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }

    /// <summary>Orijinal simgeleri gizler ve gizlendiğini doğrular.</summary>
    public bool HideDesktopIcons()
    {
        var lv = FindDesktopListView();
        if (lv == IntPtr.Zero) return false;
        _iconsHidden = true;
        WriteRecovery();
        W.ShowWindow(lv, W.SW_HIDE);
        return !W.IsWindowVisible(lv);
    }

    public void RestoreDesktopIcons()
    {
        var lv = FindDesktopListView();
        if (lv != IntPtr.Zero) W.ShowWindow(lv, W.SW_SHOW);
        _iconsHidden = false;
    }

    // ---- Windows görev çubuğu (yalnızca otomatik gizleme bayrağı; pencere gizlenmez) ----
    private static APPBARDATA BarData() => new()
    {
        cbSize = (uint)Marshal.SizeOf<APPBARDATA>(),
        hWnd = W.FindWindow("Shell_TrayWnd", null)
    };

    private static uint GetTaskbarState() { var d = BarData(); return (uint)W.SHAppBarMessage(4, ref d); }

    public void SetWindowsTaskbarAutoHide(bool hide)
    {
        try
        {
            var d = BarData();
            d.lParam = (IntPtr)((_origState & ~1u) | (hide ? 1u : 0u));
            W.SHAppBarMessage(0xA, ref d);
            _taskbarChanged = true;
            WriteRecovery();
        }
        catch (Exception ex) { AppPaths.Log_("taskbar: " + ex.Message); }
    }

    public void RestoreWindowsTaskbar()
    {
        if (!_taskbarChanged || _taskbarWasAutoHide == null) return;
        SetWindowsTaskbarAutoHide(_taskbarWasAutoHide.Value);
        _taskbarChanged = false;
    }

    // ---- Başlangıçta çalıştır ----
    public static void SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true);
            if (k == null) return;
            if (on) k.SetValue("MOG", $"\"{AppPaths.Exe}\" --autostart");
            else k.DeleteValue("MOG", false);
        }
        catch (Exception ex) { AppPaths.Log_("autostart: " + ex.Message); }
    }

    /// <summary>Normal kapanış: her şeyi eski haline getir, kurtarma dosyasını sil.</summary>
    public void RestoreAll()
    {
        try { RestoreDesktopIcons(); } catch { }
        try { RestoreWindowsTaskbar(); } catch { }
        try { if (_msgWindow != null) W.UnregisterHotKey(_msgWindow.Handle, HotkeyEmergency); } catch { }
        _heartbeat.Stop();
        try { File.Delete(AppPaths.Recovery); } catch { }
    }

    /// <summary>Kurulum/kaldırma veya elle kurtarma için: MOG çalışmadan klasik masaüstünü geri getirir (MOG.exe --restore).</summary>
    public static void EmergencyRestore()
    {
        try
        {
            uint? state = null;
            if (File.Exists(AppPaths.Recovery))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(AppPaths.Recovery));
                if (doc.RootElement.TryGetProperty("taskbarState", out var st) && st.TryGetUInt32(out var u)) state = u;
            }
            var lv = FindDesktopListView();
            if (lv != IntPtr.Zero) W.ShowWindow(lv, W.SW_SHOW);
            if (state.HasValue) { var d = BarData(); d.lParam = (IntPtr)state.Value; W.SHAppBarMessage(0xA, ref d); }
            try { File.Delete(AppPaths.Recovery); } catch { }
        }
        catch { }
    }

    public void StopWatchdog()
    {
        try { if (_watchdog != null && !_watchdog.HasExited) _watchdog.Kill(); } catch { }
    }
}
