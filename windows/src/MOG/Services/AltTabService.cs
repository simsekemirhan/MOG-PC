using System.Runtime.InteropServices;
using System.Windows;
using MOG.Native;

namespace MOG.Services;

/// <summary>
/// Alt+Tab'ı düşük seviyeli klavye kancasıyla yakalar. Kanca yalnızca bayrak günceller ve
/// işi arayüz iş parçacığına bırakır (sistemi yavaşlatmaz). Devre dışıysa Windows'un kendi Alt+Tab'ı çalışır.
/// </summary>
public sealed class AltTabService
{
    private readonly HookProc _proc;
    private IntPtr _hook;
    private bool _active;

    public bool Enabled { get; set; } = true;
    public event Action<bool>? Step;     // true = geri yön (Shift)
    public event Action? Commit;
    public event Action? Cancel;

    public AltTabService() { _proc = Proc; }

    public void Install()
    {
        if (_hook != IntPtr.Zero) return;
        _hook = W.SetWindowsHookEx(W.WH_KEYBOARD_LL, _proc, W.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) AppPaths.Log_("alt-tab kancası kurulamadı");
    }

    public void Uninstall() { if (_hook != IntPtr.Zero) { W.UnhookWindowsHookEx(_hook); _hook = IntPtr.Zero; } _active = false; }

    public void EndSession() => _active = false;

    private IntPtr Proc(int code, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (code >= 0 && Enabled)
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if ((k.flags & 0x10) == 0) // enjekte edilmiş olaylar yok sayılır
                {
                    int msg = wParam.ToInt32();
                    bool down = msg == W.WM_KEYDOWN || msg == W.WM_SYSKEYDOWN;
                    bool up = msg == W.WM_KEYUP || msg == W.WM_SYSKEYUP;
                    bool alt = (k.flags & 0x20) != 0;

                    if (k.vkCode == W.VK_TAB && down && alt)
                    {
                        bool shift = (W.GetAsyncKeyState(W.VK_SHIFT) & 0x8000) != 0;
                        _active = true;
                        Application.Current.Dispatcher.BeginInvoke(new Action(() => Step?.Invoke(shift)));
                        return (IntPtr)1;
                    }
                    if (_active)
                    {
                        if (k.vkCode == W.VK_ESCAPE && down)
                        {
                            _active = false;
                            Application.Current.Dispatcher.BeginInvoke(new Action(() => Cancel?.Invoke()));
                            return (IntPtr)1;
                        }
                        if (up && (k.vkCode == W.VK_LMENU || k.vkCode == W.VK_RMENU || k.vkCode == W.VK_MENU))
                        {
                            _active = false;
                            // Alt'ın tek başına bırakılmasının menü çubuğunu etkinleştirmesini engelle
                            W.keybd_event(0xFF, 0, 0, UIntPtr.Zero);
                            W.keybd_event(0xFF, 0, W.KEYEVENTF_KEYUP, UIntPtr.Zero);
                            Application.Current.Dispatcher.BeginInvoke(new Action(() => Commit?.Invoke()));
                        }
                        else if (down && (k.vkCode == 0x25 || k.vkCode == 0x27)) // sol/sağ ok ile gezinme
                        {
                            bool left = k.vkCode == 0x25;
                            Application.Current.Dispatcher.BeginInvoke(new Action(() => Step?.Invoke(left)));
                            return (IntPtr)1;
                        }
                    }
                }
            }
        }
        catch { }
        return W.CallNextHookEx(_hook, code, wParam, lParam);
    }
}
