using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using MOG.Models;

namespace MOG.Services;

/// <summary>Uygulama/oyun/proje/dosya kataloğu: ortak veri yönetimi, önbellek, olay tabanlı güncelleme.</summary>
public sealed class CatalogService
{
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly List<FileSystemWatcher> _sourceWatchers = new();
    private bool _refreshing;

    public ObservableCollection<MogItem> Apps { get; } = new();
    public ObservableCollection<MogItem> Games { get; } = new();
    public FileIndexer Index { get; } = new();
    public List<UninstallEntry> Installed { get; private set; } = new();
    public bool Loaded { get; private set; }
    public event Action? Changed;

    public CatalogService()
    {
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await RefreshAppsAsync(); };
    }

    public IEnumerable<MogItem> All => Apps.Concat(Games).Concat(Index.Projects);

    public MogItem? Find(string id) => All.FirstOrDefault(i => i.Id == id);

    public async Task RefreshAllAsync()
    {
        await RefreshAppsAsync();
        var s = App.Ctx.Settings.Data;
        await Index.ScanAsync(s.ScanRoots, s.ExcludedFolders);
        Loaded = true;
        WatchSources();
        Changed?.Invoke();
        GC.Collect(2, GCCollectionMode.Optimized, false);
    }

    public async Task RefreshAppsAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var (apps, games, inst) = await Task.Run(() =>
            {
                var i = AppScanner.ReadUninstall();
                var a = AppScanner.ScanApps(i);
                var g = GameScanner.Scan(a, i);
                return (a, g, i);
            });
            Installed = inst;
            var ov = App.Ctx.Settings.Data.CategoryOverrides;
            foreach (var it in apps.Concat(games)) if (ov.TryGetValue(it.Id, out var c)) it.Category = c;
            Sync(Apps, apps); Sync(Games, games);
            Changed?.Invoke();
            _ = Task.Run(() => FillGameSizes());
        }
        catch (Exception ex) { AppPaths.Log_("catalog: " + ex.Message); }
        finally { _refreshing = false; }
    }

    private static void Sync(ObservableCollection<MogItem> target, List<MogItem> fresh)
    {
        var map = fresh.ToDictionary(f => f.Id, f => f, StringComparer.OrdinalIgnoreCase);
        for (int i = target.Count - 1; i >= 0; i--) if (!map.ContainsKey(target[i].Id)) target.RemoveAt(i);
        var have = new HashSet<string>(target.Select(t => t.Id), StringComparer.OrdinalIgnoreCase);
        foreach (var f in fresh.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase))
            if (!have.Contains(f.Id)) target.Add(f);
    }

    private void FillGameSizes()
    {
        foreach (var g in Games.ToList().Where(g => g.SizeBytes <= 0 && Directory.Exists(g.Path is { Length: > 0 } p && File.Exists(p) ? Path.GetDirectoryName(p)! : g.Path)))
        {
            var dir = File.Exists(g.Path) ? Path.GetDirectoryName(g.Path)! : g.Path;
            var size = GameScanner.DirSize(dir);
            Application.Current?.Dispatcher.BeginInvoke(new Action(() => { g.SizeBytes = size; g.RaiseMeta(); }));
        }
    }

    /// <summary>Yeni uygulama/oyun kurulumlarını yakalamak için Başlat menüsü ve oyun platformu klasörlerini izler.</summary>
    private void WatchSources()
    {
        foreach (var w in _sourceWatchers) w.Dispose();
        _sourceWatchers.Clear();
        var dirs = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu) + "\\Programs",
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu) + "\\Programs",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Manifests")
        };
        var steam = (Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)?.Replace('/', '\\');
        if (steam != null) dirs.Add(Path.Combine(steam, "steamapps"));
        foreach (var d in dirs.Where(Directory.Exists))
        {
            try
            {
                var w = new FileSystemWatcher(d) { IncludeSubdirectories = !d.Contains("steamapps") && !d.Contains("Manifests"), NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                FileSystemEventHandler h = (_, _) => Application.Current?.Dispatcher.BeginInvoke(new Action(() => { _debounce.Stop(); _debounce.Start(); }));
                w.Created += h; w.Deleted += h; w.Renamed += (s, e) => h(s, e);
                w.EnableRaisingEvents = true;
                _sourceWatchers.Add(w);
            }
            catch { }
        }
    }
}
