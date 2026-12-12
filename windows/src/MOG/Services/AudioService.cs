using System.Runtime.InteropServices;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using MOG.Native;

namespace MOG.Services;

public sealed record AudioDevice(string Id, string Name, bool IsDefault);

/// <summary>Windows Core Audio üzerinden gerçek ses seviyesi, sessiz ve çıkış aygıtı yönetimi.</summary>
public sealed partial class AudioService : ObservableObject
{
    private IMMDeviceEnumerator? _enum;
    private IAudioEndpointVolume? _vol;
    private VolumeCallback? _cb;
    private string? _currentId;
    private bool _suppress;
    private readonly Guid _ctx = Guid.NewGuid();

    [ObservableProperty] private double _volume;      // 0..100
    [ObservableProperty] private bool _muted;
    [ObservableProperty] private string _deviceName = "";
    [ObservableProperty] private bool _available;

    public string Glyph => !Available || Muted || Volume < 1 ? "\uE74F" : Volume < 34 ? "\uE992" : Volume < 67 ? "\uE993" : "\uE767";

    partial void OnVolumeChanged(double value) => OnPropertyChanged(nameof(Glyph));
    partial void OnMutedChanged(bool value) => OnPropertyChanged(nameof(Glyph));
    partial void OnAvailableChanged(bool value) => OnPropertyChanged(nameof(Glyph));

    public void Initialize()
    {
        try { _enum = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom(); }
        catch { Available = false; return; }
        Refresh();
    }

    /// <summary>Varsayılan çıkış aygıtını yeniden okur (aygıt değişmişse bağlantıyı yeniler).</summary>
    public void Refresh()
    {
        if (_enum == null) return;
        try
        {
            if (_enum.GetDefaultAudioEndpoint(0, 1, out var dev) != 0 || dev == null) { Detach(); Available = false; return; }
            dev.GetId(out var id);
            if (id != _currentId)
            {
                Detach();
                var iid = typeof(IAudioEndpointVolume).GUID;
                if (dev.Activate(ref iid, 23, IntPtr.Zero, out var o) != 0) { Available = false; return; }
                _vol = (IAudioEndpointVolume)o;
                _cb = new VolumeCallback(this);
                _vol.RegisterControlChangeNotify(_cb);
                _currentId = id;
                DeviceName = GetName(dev);
            }
            ReadState();
            Available = true;
        }
        catch { Available = false; }
    }

    private void Detach()
    {
        try { if (_vol != null && _cb != null) _vol.UnregisterControlChangeNotify(_cb); } catch { }
        _vol = null; _cb = null; _currentId = null;
    }

    private void ReadState()
    {
        if (_vol == null) return;
        _suppress = true;
        if (_vol.GetMasterVolumeLevelScalar(out float f) == 0) Volume = Math.Round(f * 100);
        if (_vol.GetMute(out bool m) == 0) Muted = m;
        _suppress = false;
    }

    internal void OnExternalChange() =>
        Application.Current?.Dispatcher.BeginInvoke(new Action(ReadState));

    public void SetVolume(double percent)
    {
        if (_vol == null || _suppress) return;
        percent = Math.Clamp(percent, 0, 100);
        _vol.SetMasterVolumeLevelScalar((float)(percent / 100.0), ref Unsafe_ctx);
        if (percent > 0 && Muted) SetMuted(false);
        Volume = percent;
    }
    private Guid Unsafe_ctx = Guid.Empty;

    public void SetMuted(bool mute)
    {
        if (_vol == null) return;
        _vol.SetMute(mute, ref Unsafe_ctx);
        Muted = mute;
    }

    public void ToggleMute() => SetMuted(!Muted);

    public List<AudioDevice> GetOutputDevices()
    {
        var list = new List<AudioDevice>();
        if (_enum == null) return list;
        try
        {
            if (_enum.EnumAudioEndpoints(0, 1 /*ACTIVE*/, out var col) != 0) return list;
            col.GetCount(out uint n);
            for (uint i = 0; i < n; i++)
            {
                if (col.Item(i, out var d) != 0) continue;
                d.GetId(out var id);
                list.Add(new AudioDevice(id, GetName(d), id == _currentId));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Varsayılan çıkışı değiştirir. Başarısız olursa Windows ses ayarlarını açar.</summary>
    public void SetDefaultDevice(string id)
    {
        try
        {
            var pc = (IPolicyConfig)new PolicyConfigClient();
            int hr = 0;
            for (int role = 0; role < 3; role++) hr |= pc.SetDefaultEndpoint(id, role);
            if (hr != 0) throw new InvalidOperationException();
            Refresh();
        }
        catch
        {
            ShellLauncher.OpenUri("ms-settings:sound");
        }
    }

    private static string GetName(IMMDevice dev)
    {
        try
        {
            if (dev.OpenPropertyStore(0, out var ps) != 0) return "Hoparlör";
            var key = new PROPERTYKEY { fmtid = new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), pid = 14 };
            if (ps.GetValue(ref key, out var pv) == 0 && pv.vt == 31 && pv.ptr != IntPtr.Zero)
            {
                var s = Marshal.PtrToStringUni(pv.ptr);
                Marshal.FreeCoTaskMem(pv.ptr);
                return s ?? "Hoparlör";
            }
        }
        catch { }
        return "Hoparlör";
    }

    private sealed class VolumeCallback : IAudioEndpointVolumeCallback
    {
        private readonly AudioService _s;
        public VolumeCallback(AudioService s) => _s = s;
        public int OnNotify(IntPtr data) { _s.OnExternalChange(); return 0; }
    }
}
