using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MOG.Models;
using MOG.Native;
using MOG.Services;
using MOG.Views;

namespace MOG.ViewModels;

public sealed record NavItem(string Key, string Title, string Glyph);

/// <summary>Alt çubuktaki sabit/çalışan uygulama girdisi.</summary>
public sealed partial class TaskbarEntry : ObservableObject
{
    public string Key { get; init; } = "";
    [ObservableProperty] private string _name = "";
    public string Path { get; set; } = "";
    public string Launch { get; set; } = "";
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private int _windowCount;
    public List<WindowInfo> Windows { get; set; } = new();
    private ImageSource? _icon; private bool _req;

    public ImageSource? Icon
    {
        get
        {
            if (_icon == null && Windows.Count > 0) _icon = Windows[0].Icon;
            if (_icon == null && !_req)
            {
                _req = true;
                var key = !string.IsNullOrEmpty(Launch) && Launch.StartsWith("shell:") ? Launch : Path;
                IconService.Request(key, 64, false, i => { _icon = i; OnPropertyChanged(nameof(Icon)); });
            }
            return _icon;
        }
    }
    public void RaiseIcon() => OnPropertyChanged(nameof(Icon));
}

public sealed partial class MainViewModel : ObservableObject
{
    private static readonly CultureInfo Tr = new("tr-TR");
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(5) };
    private readonly DispatcherTimer _dataDebounce = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _recycleTimer = new() { Interval = TimeSpan.FromSeconds(45) };
    private string _lastMinute = "";

    public MogContext Ctx { get; }
    public SystemMetrics Metrics => Ctx.Metrics;
    public AudioService Audio => Ctx.Audio;
    public ConnectivityService Net => Ctx.Connectivity;
    public MediaService Media => Ctx.Media;
    public WeatherService Weather => Ctx.Weather;
    public CatalogService Catalog => Ctx.Catalog;
    public ChatViewModel Chat { get; }
    public ObservableCollection<TaskbarEntry> Taskbar { get; } = new();
    public List<NavItem> Nav { get; } = new()
    {
        new("Desktop", "Masaüstü", "\uE80F"), new("Files", "Dosyalar", "\uE8B7"), new("Apps", "Uygulamalar", "\uE71D"),
        new("Games", "Oyunlar", "\uE7FC"), new("Projects", "Projeler", "\uE943"), new("AI", "Yapay Zekâ", "\uE99A")
    };

    [ObservableProperty] private string _timeText = "";
    [ObservableProperty] private string _dateLong = "";
    [ObservableProperty] private string _dateShort = "";
    [ObservableProperty] private int _recycleCount;
    [ObservableProperty] private string _recycleText = "Geri Dönüşüm Kutusu";
    [ObservableProperty] private string _toast = "";

    public event Action? DataChanged;

    public MainViewModel(MogContext ctx)
    {
        Ctx = ctx;
        Chat = new ChatViewModel(ctx);
        _clock.Tick += (_, _) => UpdateClock();
        _clock.Start();
        UpdateClock();
        _dataDebounce.Tick += (_, _) => { _dataDebounce.Stop(); DataChanged?.Invoke(); };
        _recycleTimer.Tick += (_, _) => RefreshRecycle();
        _recycleTimer.Start();
        RefreshRecycle();
        ctx.Catalog.Changed += () => Application.Current.Dispatcher.BeginInvoke(new Action(RaiseDataChanged));
        ctx.Catalog.Index.Changed += () => Application.Current.Dispatcher.BeginInvoke(new Action(RaiseDataChanged));
        ctx.Windows.Changed += RebuildTaskbar;
        ctx.Windows.ForegroundChanged += () => Application.Current.Dispatcher.BeginInvoke(new Action(UpdateActive));
        Catalog.Changed += () => Application.Current.Dispatcher.BeginInvoke(new Action(SeedBarPins));
    }

    public void RaiseDataChanged() { _dataDebounce.Stop(); _dataDebounce.Start(); }

    private void UpdateClock()
    {
        var n = DateTime.Now;
        var m = n.ToString("HH:mm");
        if (m == _lastMinute) return;
        _lastMinute = m;
        TimeText = m;
        DateLong = n.ToString("d MMMM dddd", Tr);
        DateShort = n.ToString("d MMMM ddd", Tr);
    }

    public void ShowToast(string msg)
    {
        Toast = msg;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        t.Tick += (_, _) => { t.Stop(); if (Toast == msg) Toast = ""; };
        t.Start();
    }

    // ---------------- Alt çubuk: sabitlenen + çalışan uygulamalar ----------------
    private void SeedBarPins()
    {
        var s = Ctx.Settings.Data;
        if (s.BarPinned.Count > 0 || Catalog.Apps.Count == 0) return;
        foreach (var key in new[] { "chrome", "edge", "firefox", "code", "discord", "steam", "spotify", "explorer", "dosya gezgini" })
        {
            var a = Catalog.Apps.FirstOrDefault(x => x.Name.Contains(key, StringComparison.OrdinalIgnoreCase) && !x.Name.Contains("Beta", StringComparison.OrdinalIgnoreCase));
            if (a == null || s.BarPinned.Any(p => p.Launch == a.Launch)) continue;
            s.BarPinned.Add(new PinnedApp { Key = KeyFor(a), Name = a.Name, Path = a.Path, Launch = a.Launch });
            if (s.BarPinned.Count >= 7) break;
        }
        if (s.BarPinned.Count == 0)
            foreach (var a in Catalog.Apps.Take(5)) s.BarPinned.Add(new PinnedApp { Key = KeyFor(a), Name = a.Name, Path = a.Path, Launch = a.Launch });
        Ctx.Settings.Save();
        RebuildTaskbar();
    }

    public static string KeyFor(MogItem a) => string.IsNullOrEmpty(a.Path) ? a.Launch.ToLowerInvariant() : a.Path.ToLowerInvariant();

    public void RebuildTaskbar()
    {
        var pins = Ctx.Settings.Data.BarPinned;
        var groups = Ctx.Windows.Windows.GroupBy(w => w.GroupKey).ToList();
        var list = new List<TaskbarEntry>();
        foreach (var p in pins)
        {
            var g = groups.FirstOrDefault(x => x.Key == p.Key || (p.Path != "" && string.Equals(x.Key, p.Path, StringComparison.OrdinalIgnoreCase)));
            var e = Taskbar.FirstOrDefault(t => t.Key == p.Key) ?? new TaskbarEntry { Key = p.Key };
            e.Name = p.Name; e.Path = p.Path; e.Launch = p.Launch; e.IsPinned = true;
            Fill(e, g?.ToList());
            list.Add(e);
        }
        var pinKeys = new HashSet<string>(pins.Select(p => p.Key));
        var pinPaths = new HashSet<string>(pins.Where(p => p.Path != "").Select(p => p.Path.ToLowerInvariant()));
        foreach (var g in groups)
        {
            if (pinKeys.Contains(g.Key) || pinPaths.Contains(g.Key)) continue;
            var first = g.First();
            var e = Taskbar.FirstOrDefault(t => t.Key == g.Key) ?? new TaskbarEntry { Key = g.Key };
            e.Name = string.IsNullOrEmpty(first.ProcessName) ? first.Title : first.ProcessName;
            e.Path = first.ExePath; e.Launch = first.ExePath; e.IsPinned = false;
            Fill(e, g.ToList());
            list.Add(e);
        }
        // Yalnızca değişiklik varsa koleksiyonu güncelle (titreşimi önler)
        bool same = list.Count == Taskbar.Count && list.Zip(Taskbar, (a, b) => ReferenceEquals(a, b)).All(x => x);
        if (!same) { Taskbar.Clear(); foreach (var e in list) Taskbar.Add(e); }
    }

    private static void Fill(TaskbarEntry e, List<WindowInfo>? ws)
    {
        e.Windows = ws ?? new();
        e.IsRunning = e.Windows.Count > 0;
        e.WindowCount = e.Windows.Count;
        e.IsActive = e.Windows.Any(w => w.IsActive);
        e.RaiseIcon();
    }

    private void UpdateActive()
    {
        foreach (var e in Taskbar) e.IsActive = e.Windows.Any(w => w.Handle == Ctx.Windows.Foreground);
    }

    public void ActivateEntry(TaskbarEntry e)
    {
        if (e.Windows.Count == 0) { if (!ShellLauncher.Start(e.Launch is { Length: > 0 } ? (e.Launch.StartsWith("shell:") ? "explorer.exe" : e.Launch) : e.Path, e.Launch.StartsWith("shell:") ? e.Launch : null)) ShowToast("Başlatılamadı: " + e.Name); return; }
        if (e.Windows.Count == 1) { Ctx.Windows.Toggle(e.Windows[0]); return; }
        var active = e.Windows.FirstOrDefault(w => w.IsActive);
        var next = active == null ? e.Windows[0] : e.Windows[(e.Windows.IndexOf(active) + 1) % e.Windows.Count];
        Ctx.Windows.Focus(next);
    }

    public void TogglePin(TaskbarEntry e)
    {
        var pins = Ctx.Settings.Data.BarPinned;
        var ex = pins.FirstOrDefault(p => p.Key == e.Key);
        if (ex != null) pins.Remove(ex);
        else pins.Add(new PinnedApp { Key = e.Key, Name = e.Name, Path = e.Path, Launch = e.Launch });
        Ctx.Settings.Save();
        RebuildTaskbar();
    }

    public void PinItem(MogItem a)
    {
        var pins = Ctx.Settings.Data.BarPinned;
        var key = KeyFor(a);
        var ex = pins.FirstOrDefault(p => p.Key == key);
        if (ex != null) { pins.Remove(ex); ShowToast($"{a.Name} görev çubuğundan kaldırıldı"); }
        else { pins.Add(new PinnedApp { Key = key, Name = a.Name, Path = a.Path, Launch = a.Launch }); ShowToast($"{a.Name} görev çubuğuna sabitlendi"); }
        Ctx.Settings.Save();
        RebuildTaskbar();
    }

    public bool IsPinnedToBar(MogItem a) => Ctx.Settings.Data.BarPinned.Any(p => p.Key == KeyFor(a));

    public void CloseEntry(TaskbarEntry e) { foreach (var w in e.Windows.ToList()) Ctx.Windows.Close(w); }

    // ---------------- Geri dönüşüm kutusu ----------------
    public void RefreshRecycle()
    {
        var info = new SHQUERYRBINFO { cbSize = (uint)Marshal.SizeOf<SHQUERYRBINFO>() };
        if (W.SHQueryRecycleBin(null, ref info) == 0)
        {
            RecycleCount = (int)info.i64NumItems;
            RecycleText = info.i64NumItems == 0 ? "Geri Dönüşüm Kutusu (boş)" : $"Geri Dönüşüm Kutusu — {info.i64NumItems} öğe, {Fmt.Size(info.i64Size)}";
        }
    }

    [RelayCommand] private void OpenRecycle() => ShellLauncher.Start("explorer.exe", "shell:RecycleBinFolder");

    [RelayCommand]
    private async Task EmptyRecycle()
    {
        if (RecycleCount == 0) { ShowToast("Geri dönüşüm kutusu zaten boş"); return; }
        if (!await Dialogs.ConfirmAsync("Geri Dönüşüm Kutusu", $"{RecycleCount} öğe kalıcı olarak silinecek. Devam edilsin mi?", "Boşalt")) return;
        W.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 /*NOCONFIRMATION*/);
        RefreshRecycle();
    }

    // ---------------- Genel komutlar ----------------
    [RelayCommand] private void StartMenu() => W.KeyPress((byte)W.VK_LWIN);
    [RelayCommand] private void WindowsSearch() => W.KeyPress((byte)W.VK_LWIN, (byte)'S');
    [RelayCommand] private void ShowDesktop() => W.KeyPress((byte)W.VK_LWIN, (byte)'D');
    [RelayCommand] private void NotificationCenter() => W.KeyPress((byte)W.VK_LWIN, (byte)'N');
    [RelayCommand] private void OpenSettings() => SettingsWindow.ShowSingleton();
    [RelayCommand] private void OpenSearch() => SearchWindow.ShowPalette();
    [RelayCommand] private void ClassicDesktop() => App.Ctx.ExitToClassic(true);
    [RelayCommand] private void ExitMog() => App.Ctx.ExitToClassic(false);
    [RelayCommand] private void OpenExplorer() => ShellLauncher.Start("explorer.exe");
}
