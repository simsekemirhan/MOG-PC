using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;

// MOG.Watchdog — MOG'dan tamamen bağımsız kurtarma süreci.
// Kullanım: MOG.Watchdog.exe <mogPid> <recoveryJson> <heartbeatFile>
// MOG çökerse, kapanırsa veya donarsa (kalp atışı 25 sn güncellenmezse):
//   * gizlenen masaüstü simgelerini geri getirir,
//   * Windows görev çubuğu otomatik gizleme durumunu eski haline döndürür,
//   * donmuş MOG sürecini sonlandırır (Explorer'a asla dokunmaz).
internal static class Program
{
    private const int StaleSeconds = 25;

    [STAThread]
    private static void Main(string[] args)
    {
        if (args.Length < 3 || !int.TryParse(args[0], out var pid)) return;
        string recovery = args[1], heartbeat = args[2];

        using var mutex = new Mutex(true, "Local\\MOG.Watchdog." + pid, out bool created);
        if (!created) return;

        Process? mog = null;
        try { mog = Process.GetProcessById(pid); } catch { Restore(recovery); return; }

        while (true)
        {
            Thread.Sleep(3000);
            bool exited;
            try { exited = mog.HasExited; } catch { exited = true; }

            if (exited)
            {
                // Normal kapanışta MOG kendisi geri yükler ve recovery dosyasını siler.
                if (File.Exists(recovery)) Restore(recovery);
                return;
            }

            try
            {
                if (File.Exists(heartbeat))
                {
                    var age = DateTime.UtcNow - File.GetLastWriteTimeUtc(heartbeat);
                    if (age.TotalSeconds > StaleSeconds)
                    {
                        Restore(recovery);
                        try { mog.Kill(true); } catch { }
                        return;
                    }
                }
            }
            catch { }
        }
    }

    // ---- Geri yükleme ----
    private static void Restore(string recoveryFile)
    {
        bool? origAutoHide = null; uint origState = 2;
        try
        {
            if (File.Exists(recoveryFile))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(recoveryFile));
                if (doc.RootElement.TryGetProperty("taskbarWasAutoHide", out var v) &&
                    (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False))
                    origAutoHide = v.GetBoolean();
                if (doc.RootElement.TryGetProperty("taskbarState", out var st) && st.TryGetUInt32(out var u)) origState = u;
            }
        }
        catch { }

        ShowDesktopIcons();
        if (origAutoHide.HasValue) SetTaskbarAutoHide(origState);
        try { File.Delete(recoveryFile); } catch { }
    }

    private static void ShowDesktopIcons()
    {
        var lv = FindDesktopListView();
        if (lv != IntPtr.Zero) ShowWindow(lv, 5 /*SW_SHOW*/);
    }

    private static IntPtr FindDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
        {
            IntPtr found = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                var dv = FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (dv != IntPtr.Zero) { found = dv; return false; }
                return true;
            }, IntPtr.Zero);
            defView = found;
        }
        return defView == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA { public uint cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge; public RECT rc; public IntPtr lParam; }

    private static void SetTaskbarAutoHide(uint state)
    {
        var tray = FindWindow("Shell_TrayWnd", null);
        var d = new APPBARDATA { cbSize = (uint)Marshal.SizeOf<APPBARDATA>(), hWnd = tray, lParam = (IntPtr)state };
        SHAppBarMessage(0xA /*ABM_SETSTATE*/, ref d);
    }

    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string? cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr p, IntPtr after, string? cls, string? title);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint msg, ref APPBARDATA data);
}
