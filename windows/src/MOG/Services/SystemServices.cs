using System.Diagnostics;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using MOG.Native;
using Windows.Devices.Radios;
using Windows.Media.Control;
using Windows.Networking.Connectivity;

namespace MOG.Services;

/// <summary>CPU, RAM, disk, ağ, pil ve MOG'un kendi kaynak kullanımı — gerçek Windows verileri.</summary>
public sealed partial class SystemMetrics : ObservableObject
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private ulong _pIdle, _pTotal;
    private long _pBytes; private DateTime _pTime;
    private TimeSpan _pCpu; private DateTime _pCpuTime;
    private readonly Process _self = Process.GetCurrentProcess();

    [ObservableProperty] private double _cpu;
    [ObservableProperty] private double _ramUsedGb, _ramTotalGb, _ramPercent;
    [ObservableProperty] private string _diskName = "C:";
    [ObservableProperty] private double _diskUsedGb, _diskTotalGb, _diskPercent;
    [ObservableProperty] private double _netMbps;
    [ObservableProperty] private double _mogRamMb, _mogCpu;
    [ObservableProperty] private int _batteryPercent = -1;
    [ObservableProperty] private bool _onAc, _hasBattery;

    public string CpuText => $"%{Cpu:0}";
    public string RamText => $"{RamUsedGb:0.0} / {RamTotalGb:0.0} GB";
    public string DiskText => $"{DiskUsedGb:0} / {DiskTotalGb:0} GB";
    public string NetText => $"{NetMbps:0.#} Mbps";
    public string MogRamText => $"{MogRamMb:0} MB";
    public string MogCpuText => $"%{MogCpu:0.0}";
    public string BatteryGlyph => !HasBattery ? "" : OnAc ? "\uEBB5" : BatteryPercent > 80 ? "\uEBAA" : BatteryPercent > 50 ? "\uEBA6" : BatteryPercent > 20 ? "\uEBA2" : "\uEBA0";

    public void Start()
    {
        Sample();
        _timer.Tick += (_, _) => Sample();
        _timer.Start();
    }

    public void Pause(bool paused) { if (paused) _timer.Stop(); else _timer.Start(); }

    private void Sample()
    {
        try
        {
            if (W.GetSystemTimes(out var idle, out var kernel, out var user))
            {
                ulong i = idle.Value, t = kernel.Value + user.Value;
                if (_pTotal != 0 && t > _pTotal) Cpu = Math.Clamp(100.0 * (1.0 - (double)(i - _pIdle) / (t - _pTotal)), 0, 100);
                _pIdle = i; _pTotal = t;
            }
            var ms = new MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MEMORYSTATUSEX>() };
            if (W.GlobalMemoryStatusEx(ref ms))
            {
                RamTotalGb = ms.ullTotalPhys / 1073741824.0;
                RamUsedGb = (ms.ullTotalPhys - ms.ullAvailPhys) / 1073741824.0;
                RamPercent = ms.dwMemoryLoad;
            }
            try
            {
                var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                var d = new DriveInfo(sysRoot);
                DiskName = sysRoot.TrimEnd('\\');
                DiskTotalGb = d.TotalSize / 1073741824.0;
                DiskUsedGb = (d.TotalSize - d.AvailableFreeSpace) / 1073741824.0;
                DiskPercent = DiskTotalGb > 0 ? DiskUsedGb / DiskTotalGb * 100 : 0;
            }
            catch { }

            long bytes = 0;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var s = n.GetIPv4Statistics();
                bytes += s.BytesReceived + s.BytesSent;
            }
            var now = DateTime.UtcNow;
            if (_pBytes != 0 && now > _pTime && bytes >= _pBytes)
                NetMbps = (bytes - _pBytes) * 8.0 / 1_000_000 / (now - _pTime).TotalSeconds;
            _pBytes = bytes; _pTime = now;

            _self.Refresh();
            MogRamMb = _self.WorkingSet64 / 1048576.0;
            var cpu = _self.TotalProcessorTime; var nowL = DateTime.UtcNow;
            if (_pCpuTime != default) MogCpu = Math.Clamp((cpu - _pCpu).TotalMilliseconds / ((nowL - _pCpuTime).TotalMilliseconds * Environment.ProcessorCount) * 100, 0, 100);
            _pCpu = cpu; _pCpuTime = nowL;

            if (W.GetSystemPowerStatus(out var ps))
            {
                HasBattery = ps.BatteryFlag != 128 && ps.BatteryLifePercent <= 100;
                BatteryPercent = ps.BatteryLifePercent <= 100 ? ps.BatteryLifePercent : -1;
                OnAc = ps.ACLineStatus == 1;
            }
        }
        catch (Exception ex) { AppPaths.Log_("metrics: " + ex.Message); }
        OnPropertyChanged(nameof(CpuText)); OnPropertyChanged(nameof(RamText)); OnPropertyChanged(nameof(DiskText));
        OnPropertyChanged(nameof(NetText)); OnPropertyChanged(nameof(MogRamText)); OnPropertyChanged(nameof(MogCpuText)); OnPropertyChanged(nameof(BatteryGlyph));
    }
}

/// <summary>Windows Runtime ile gerçek Wi-Fi/Bluetooth radyo durumu, SSID ve sinyal.</summary>
public sealed partial class ConnectivityService : ObservableObject
{
    private List<Radio> _radios = new();
    [ObservableProperty] private string _networkName = "Bağlantı yok";
    [ObservableProperty] private bool _online;
    [ObservableProperty] private bool _isWifi;
    [ObservableProperty] private int _signalBars;
    [ObservableProperty] private bool _wifiOn, _btOn, _wifiSupported, _btSupported;

    public string NetGlyph => !Online ? "\uEB55" : IsWifi ? "\uE701" : "\uE839";

    public async void Initialize()
    {
        try { NetworkInformation.NetworkStatusChanged += _ => Application.Current?.Dispatcher.BeginInvoke(new Action(() => ReadNetwork())); } catch { }
        ReadNetwork();
        await RefreshRadios();
    }

    public void ReadNetwork()
    {
        try
        {
            var p = NetworkInformation.GetInternetConnectionProfile();
            Online = p != null && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None;
            IsWifi = p?.IsWlanConnectionProfile == true;
            NetworkName = p == null ? "Bağlantı yok" : (p.ProfileName ?? "Ağ");
            SignalBars = (int)(p?.GetSignalBars() ?? 0);
        }
        catch { }
        OnPropertyChanged(nameof(NetGlyph));
    }

    public async Task RefreshRadios()
    {
        try
        {
            var access = await Radio.RequestAccessAsync();
            if (access != RadioAccessStatus.Allowed) return;
            _radios = (await Radio.GetRadiosAsync()).ToList();
            WifiSupported = _radios.Any(r => r.Kind == RadioKind.WiFi);
            BtSupported = _radios.Any(r => r.Kind == RadioKind.Bluetooth);
            WifiOn = _radios.Any(r => r.Kind == RadioKind.WiFi && r.State == RadioState.On);
            BtOn = _radios.Any(r => r.Kind == RadioKind.Bluetooth && r.State == RadioState.On);
        }
        catch (Exception ex) { AppPaths.Log_("radios: " + ex.Message); }
    }

    public async Task ToggleAsync(RadioKind kind)
    {
        var r = _radios.FirstOrDefault(x => x.Kind == kind);
        if (r == null) { ShellLauncher.OpenUri(kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth"); return; }
        try
        {
            var res = await r.SetStateAsync(r.State == RadioState.On ? RadioState.Off : RadioState.On);
            if (res != RadioAccessStatus.Allowed) throw new InvalidOperationException();
        }
        catch { ShellLauncher.OpenUri(kind == RadioKind.WiFi ? "ms-settings:network-wifi" : "ms-settings:bluetooth"); }
        await RefreshRadios();
        ReadNetwork();
    }
}

/// <summary>Sistem medya oturumu (SMTC): çalan parça, kapak, oynat/duraklat/sonraki/önceki.</summary>
public sealed partial class MediaService : ObservableObject
{
    private GlobalSystemMediaTransportControlsSessionManager? _mgr;
    private GlobalSystemMediaTransportControlsSession? _session;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _artist = "";
    [ObservableProperty] private bool _playing;
    [ObservableProperty] private bool _hasSession;
    [ObservableProperty] private ImageSource? _cover;

    public async void Initialize()
    {
        try
        {
            _mgr = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _mgr.CurrentSessionChanged += (_, _) => Dispatch(Attach);
            Attach();
        }
        catch (Exception ex) { AppPaths.Log_("smtc: " + ex.Message); }
    }

    private static void Dispatch(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    private void Attach()
    {
        if (_session != null) { _session.MediaPropertiesChanged -= OnProps; _session.PlaybackInfoChanged -= OnPlayback; }
        _session = _mgr?.GetCurrentSession();
        HasSession = _session != null;
        if (_session == null) { Title = ""; Artist = ""; Cover = null; Playing = false; return; }
        _session.MediaPropertiesChanged += OnProps;
        _session.PlaybackInfoChanged += OnPlayback;
        OnProps(null, null); OnPlayback(null, null);
    }

    private async void OnProps(GlobalSystemMediaTransportControlsSession? s, object? a)
    {
        try
        {
            var sess = _session; if (sess == null) return;
            var p = await sess.TryGetMediaPropertiesAsync();
            ImageSource? img = null;
            if (p.Thumbnail != null)
            {
                try
                {
                    using var stream = await p.Thumbnail.OpenReadAsync();
                    using var ms = new MemoryStream();
                    using (var input = stream.AsStreamForRead()) await input.CopyToAsync(ms);
                    ms.Position = 0;
                    var bi = new BitmapImage(); bi.BeginInit(); bi.CacheOption = BitmapCacheOption.OnLoad; bi.DecodePixelWidth = 96; bi.StreamSource = ms; bi.EndInit(); bi.Freeze();
                    img = bi;
                }
                catch { }
            }
            Dispatch(() => { Title = p.Title; Artist = p.Artist; Cover = img; });
        }
        catch { }
    }

    private void OnPlayback(GlobalSystemMediaTransportControlsSession? s, object? a)
    {
        try { var st = _session?.GetPlaybackInfo()?.PlaybackStatus; Dispatch(() => Playing = st == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing); } catch { }
    }

    public async void PlayPause() { if (_session != null) await _session.TryTogglePlayPauseAsync(); else W.KeyPress((byte)W.VK_MEDIA_PLAY); }
    public async void Next() { if (_session != null) await _session.TrySkipNextAsync(); else W.KeyPress((byte)W.VK_MEDIA_NEXT); }
    public async void Previous() { if (_session != null) await _session.TrySkipPreviousAsync(); else W.KeyPress((byte)W.VK_MEDIA_PREV); }
}

/// <summary>Open-Meteo ile hava durumu (anahtar gerektirmez). Şehir ayarlandıktan sonra çalışır.</summary>
public sealed partial class WeatherService : ObservableObject
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(30) };
    [ObservableProperty] private string _city = "";
    [ObservableProperty] private string _temp = "";
    [ObservableProperty] private string _icon = "";
    [ObservableProperty] private string _status = "Şehir seçilmedi";

    public void Start()
    {
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
        _ = RefreshAsync();
    }

    public async Task<bool> SetCityAsync(string city)
    {
        try
        {
            var url = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(city)}&count=1&language=tr";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            if (!doc.RootElement.TryGetProperty("results", out var r) || r.GetArrayLength() == 0) { Status = "Şehir bulunamadı"; return false; }
            var f = r[0];
            var s = App.Ctx.Settings.Data;
            s.WeatherCity = f.GetProperty("name").GetString() ?? city;
            s.WeatherLat = f.GetProperty("latitude").GetDouble();
            s.WeatherLon = f.GetProperty("longitude").GetDouble();
            App.Ctx.Settings.Save();
            await RefreshAsync();
            return true;
        }
        catch { Status = "Bağlantı hatası"; return false; }
    }

    public async Task RefreshAsync()
    {
        var s = App.Ctx.Settings.Data;
        if (string.IsNullOrEmpty(s.WeatherCity)) { Status = "Şehir seçilmedi"; return; }
        try
        {
            City = s.WeatherCity;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var url = $"https://api.open-meteo.com/v1/forecast?latitude={s.WeatherLat.ToString(inv)}&longitude={s.WeatherLon.ToString(inv)}&current=temperature_2m,weather_code";
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(url));
            var cur = doc.RootElement.GetProperty("current");
            Temp = $"{Math.Round(cur.GetProperty("temperature_2m").GetDouble())}°C";
            int code = cur.GetProperty("weather_code").GetInt32();
            Icon = code == 0 ? "☀" : code <= 2 ? "🌤" : code == 3 ? "☁" : code <= 48 ? "🌫" : code <= 67 ? "🌧" : code <= 77 ? "❄" : code <= 82 ? "🌦" : "⛈";
            Status = City;
        }
        catch { Status = "Hava durumu alınamadı"; }
    }
}
