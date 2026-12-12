using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MOG.Models;
using MOG.Services;

namespace MOG.ViewModels;

/// <summary>Bir sayfanın (Uygulamalar/Oyunlar/Projeler/Dosyalar) bu monitöre özel öğe listesi.</summary>
public sealed partial class ItemsPageViewModel : ObservableObject
{
    private readonly MonitorViewModel _mon;
    private readonly DispatcherTimer _debounce = new() { Interval = TimeSpan.FromMilliseconds(180) };
    public ItemKind Kind { get; }
    public ObservableCollection<MogItem> Items { get; } = new();
    public ObservableCollection<string> Filters { get; } = new();

    [ObservableProperty] private string _filter = "Tümü";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _showHidden;
    [ObservableProperty] private string _countText = "";

    public string Title => Kind switch { ItemKind.App => "Uygulamalar", ItemKind.Game => "Oyunlar", ItemKind.Project => "Projeler", _ => "Dosyalar" };
    public string Placeholder => Kind switch { ItemKind.App => "Uygulama ara…", ItemKind.Game => "Oyun ara…", ItemKind.Project => "Proje ara…", _ => "Dosya ara…" };
    public bool IsList => Kind == ItemKind.File;
    public bool IsCovers => Kind == ItemKind.Game;

    public ItemsPageViewModel(MonitorViewModel mon, ItemKind kind)
    {
        _mon = mon; Kind = kind;
        _debounce.Tick += (_, _) => { _debounce.Stop(); Refresh(); };
    }

    [RelayCommand] private void SetFilter(string f) => Filter = f;

    partial void OnSearchChanged(string value) { _debounce.Stop(); _debounce.Start(); }
    partial void OnFilterChanged(string value) => Refresh();
    partial void OnShowHiddenChanged(bool value) => Refresh();

    public void Refresh()
    {
        var cat = App.Ctx.Catalog;
        var sort = _mon.Profile.SortMode;
        IEnumerable<MogItem> src;
        var ordered = new List<MogItem>();
        switch (Kind)
        {
            case ItemKind.App: src = cat.Apps; break;
            case ItemKind.Game: src = cat.Games; break;
            case ItemKind.Project: src = cat.Index.Projects; break;
            default:
            {
                HashSet<string>? group = null;
                if (Filter.StartsWith("▣ ") && App.Ctx.Settings.Data.Groups.TryGetValue(Filter[2..], out var g)) group = new(g, StringComparer.OrdinalIgnoreCase);
                Func<MogItem, bool>? f = Filter switch
                {
                    "Belgeler" => x => x.FileCat == FileCategory.Document, "Görseller" => x => x.FileCat == FileCategory.Image, "Videolar" => x => x.FileCat == FileCategory.Video,
                    "Müzik" => x => x.FileCat == FileCategory.Audio, "Arşiv" => x => x.FileCat == FileCategory.Archive, "Kurulum" => x => x.FileCat is FileCategory.Installer or FileCategory.Uninstaller,
                    "Masaüstü" => x => x.Path.StartsWith(AppPaths.Desktop, StringComparison.OrdinalIgnoreCase),
                    _ => group != null ? x => group.Contains(x.Path) : null
                };
                ordered = cat.Index.QueryFiles(Search, x => _mon.IsVisible(x, ShowHidden) && (f == null || f(x)), sort, 500);
                src = ordered;
                break;
            }
        }
        if (Kind != ItemKind.File)
        {
            var q = src.Where(x => _mon.IsVisible(x, ShowHidden));
            if (Filter != "Tümü") q = q.Where(x => x.Category == Filter || x.Source == Filter);
            if (!string.IsNullOrWhiteSpace(Search)) q = q.Where(x => x.Name.Contains(Search, StringComparison.CurrentCultureIgnoreCase));
            ordered = (sort switch
            {
                "Date" => q.OrderByDescending(x => x.Modified),
                "Size" => q.OrderByDescending(x => x.SizeBytes),
                "Type" => q.OrderBy(x => x.Category).ThenBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase),
                _ => q.OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase)
            }).ToList();
        }

        // Filtre çipleri (dinamik)
        var chips = new List<string> { "Tümü" };
        switch (Kind)
        {
            case ItemKind.App: chips.AddRange(Categorizer.AppCategories.Where(c => cat.Apps.Any(a => a.Category == c))); break;
            case ItemKind.Game: chips.AddRange(cat.Games.Select(g => g.Source).Distinct().OrderBy(s => s)); break;
            case ItemKind.Project: chips.AddRange(cat.Index.Projects.Select(p => p.Category).Distinct().OrderBy(s => s)); break;
            default:
                chips.AddRange(new[] { "Masaüstü", "Belgeler", "Görseller", "Videolar", "Müzik", "Arşiv", "Kurulum" });
                chips.AddRange(App.Ctx.Settings.Data.Groups.Keys.Select(k => "▣ " + k));
                break;
        }
        if (!chips.SequenceEqual(Filters)) { Filters.Clear(); foreach (var c in chips) Filters.Add(c); }

        Diff(Items, ordered);
        CountText = Kind == ItemKind.File ? $"{ordered.Count} gösteriliyor · {cat.Index.FileCount} dosya dizinlendi" : $"{ordered.Count} öğe";
    }

    /// <summary>Koleksiyonu minimum değişiklikle günceller (kaydırma/seçim korunur).</summary>
    private static void Diff(ObservableCollection<MogItem> target, List<MogItem> src)
    {
        if (target.SequenceEqual(src)) return;
        var set = new HashSet<MogItem>(src);
        for (int i = target.Count - 1; i >= 0; i--) if (!set.Contains(target[i])) target.RemoveAt(i);
        for (int i = 0; i < src.Count; i++)
        {
            if (i < target.Count && ReferenceEquals(target[i], src[i])) continue;
            int existing = target.IndexOf(src[i]);
            if (existing >= 0) target.Move(existing, Math.Min(i, target.Count - 1)); else target.Insert(Math.Min(i, target.Count), src[i]);
        }
    }
}

/// <summary>Bir monitörün tüm durumu: sayfa, profil, panel listeleri. Her monitör bağımsızdır.</summary>
public sealed partial class MonitorViewModel : ObservableObject
{
    public MonitorInfo Info { get; set; }
    public MonitorProfile Profile { get; }
    public MainViewModel Main { get; }

    public ItemsPageViewModel Apps { get; }
    public ItemsPageViewModel Games { get; }
    public ItemsPageViewModel Projects { get; }
    public ItemsPageViewModel Files { get; }

    public ObservableCollection<MogItem> QuickAccess { get; } = new();
    public ObservableCollection<MogItem> DashProjects { get; } = new();
    public ObservableCollection<MogItem> DashGames { get; } = new();
    public ObservableCollection<MogItem> DashFiles { get; } = new();
    public ObservableCollection<MogItem> Recent { get; } = new();
    public List<string> FileFilters { get; } = new() { "Tümü", "Belgeler", "Görseller", "Videolar", "Müzik", "Arşiv", "Kurulum" };

    [ObservableProperty] private string _page;
    [ObservableProperty] private string _fileFilter = "Tümü";
    [ObservableProperty] private int _recentCount;
    [ObservableProperty] private string _wallpaper;

    public MonitorViewModel(MonitorInfo info, MonitorProfile profile, MainViewModel main)
    {
        Info = info; Profile = profile; Main = main;
        _page = profile.Page is "Desktop" or "Files" or "Apps" or "Games" or "Projects" or "AI" ? profile.Page : "Desktop";
        _wallpaper = profile.Wallpaper;
        Apps = new(this, ItemKind.App); Games = new(this, ItemKind.Game); Projects = new(this, ItemKind.Project); Files = new(this, ItemKind.File);
        main.DataChanged += RefreshAll;
    }

    public void Detach() => Main.DataChanged -= RefreshAll;

    partial void OnPageChanged(string value) { Profile.Page = value; App.Ctx.Settings.Save(); PageRefresh(); }
    partial void OnFileFilterChanged(string value) => RefreshDashFiles();

    [RelayCommand] private void Navigate(string page) => Page = page;
    [RelayCommand] private void SetFilter(string f) => FileFilter = f;

    public void NextPage(int dir)
    {
        var keys = Main.Nav.Select(n => n.Key).ToList();
        int i = keys.IndexOf(Page);
        Page = keys[((i + dir) % keys.Count + keys.Count) % keys.Count];
    }

    public void SetWallpaper(string key) { Profile.Wallpaper = key; Wallpaper = key; App.Ctx.Settings.Save(); }

    // Panel görünürlükleri
    public bool ShowSystem { get => Profile.ShowSystem; set { Profile.ShowSystem = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public bool ShowQuickAccess { get => Profile.ShowQuickAccess; set { Profile.ShowQuickAccess = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public bool ShowProjects { get => Profile.ShowProjects; set { Profile.ShowProjects = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public bool ShowGames { get => Profile.ShowGames; set { Profile.ShowGames = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public bool ShowFiles { get => Profile.ShowFiles; set { Profile.ShowFiles = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public bool ShowRecent { get => Profile.ShowRecent; set { Profile.ShowRecent = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public bool ShowAi { get => Profile.ShowAi; set { Profile.ShowAi = value; OnPropertyChanged(); App.Ctx.Settings.Save(); } }
    public void RaisePanels() { foreach (var n in new[] { "ShowSystem", "ShowQuickAccess", "ShowProjects", "ShowGames", "ShowFiles", "ShowRecent", "ShowAi" }) OnPropertyChanged(n); }

    /// <summary>Öğe bu monitörde görünür mü? (gizli değil ve başka monitöre atanmamış)</summary>
    public bool IsVisible(MogItem it, bool includeHidden = false)
    {
        if (!includeHidden && Profile.Hidden.Contains(it.Id)) return false;
        return !App.Ctx.Settings.Data.Placement.TryGetValue(it.Id, out var m) || m == Info.Id;
    }

    public void RefreshAll()
    {
        Seed();
        var cat = App.Ctx.Catalog;
        var s = App.Ctx.Settings.Data;

        // Hızlı erişim: kayıtlı kimlikler (uygulama/oyun) + özel eklenenler
        var qa = new List<MogItem>();
        foreach (var id in Profile.QuickAccess.ToList())
        {
            var it = cat.Apps.Concat(cat.Games).FirstOrDefault(x => x.Id == id) ?? CustomFor(id);
            if (it != null && IsVisible(it)) qa.Add(it);
        }
        Sync(QuickAccess, qa);
        Sync(DashProjects, cat.Index.Projects.Where(p => IsVisible(p)).OrderByDescending(p => p.Modified).Take(8).ToList());
        Sync(DashGames, cat.Games.Where(g => IsVisible(g)).OrderByDescending(g => g.SizeBytes).ThenBy(g => g.Name).Take(6).ToList());
        RefreshDashFiles();
        var recent = cat.Index.QueryFiles(null, f => IsVisible(f) && f.FileCat != FileCategory.Other, "Date", 5);
        Sync(Recent, recent);
        RecentCount = cat.Index.RecentCount(TimeSpan.FromDays(7));
        PageRefresh();
    }

    private void PageRefresh()
    {
        switch (Page)
        {
            case "Apps": Apps.Refresh(); break;
            case "Games": Games.Refresh(); break;
            case "Projects": Projects.Refresh(); break;
            case "Files": Files.Refresh(); break;
        }
    }

    private void RefreshDashFiles()
    {
        Func<MogItem, bool>? f = FileFilter switch
        {
            "Belgeler" => x => x.FileCat == FileCategory.Document, "Görseller" => x => x.FileCat == FileCategory.Image, "Videolar" => x => x.FileCat == FileCategory.Video,
            "Müzik" => x => x.FileCat == FileCategory.Audio, "Arşiv" => x => x.FileCat == FileCategory.Archive, "Kurulum" => x => x.FileCat is FileCategory.Installer or FileCategory.Uninstaller,
            _ => x => x.FileCat != FileCategory.Other
        };
        Sync(DashFiles, App.Ctx.Catalog.Index.QueryFiles(null, x => IsVisible(x) && f(x), "Date", 8));
    }

    private MogItem? CustomFor(string id)
    {
        if (!id.StartsWith("custom:")) return null;
        var path = id[7..];
        if (!File.Exists(path) && !Directory.Exists(path)) return null;
        var isDir = Directory.Exists(path);
        return new MogItem { Id = id, Kind = isDir ? ItemKind.Project : ItemKind.File, Name = Path.GetFileNameWithoutExtension(path) is { Length: > 0 } n ? n : Path.GetFileName(path), Path = path, Launch = path, IconKey = path, Category = "Özel" };
    }

    private static void Sync(ObservableCollection<MogItem> target, List<MogItem> src)
    {
        if (target.Count == src.Count && target.Zip(src, ReferenceEquals).All(x => x)) return;
        target.Clear();
        foreach (var i in src) target.Add(i);
    }

    /// <summary>İlk kurulumda ekranın boş kalmaması için hızlı erişimi gerçek verilerle doldurur.</summary>
    private void Seed()
    {
        if (Profile.Seeded) return;
        var cat = App.Ctx.Catalog;
        if (cat.Apps.Count == 0 && cat.Games.Count == 0) return;
        var ids = new List<string>();
        string[] prefer = { "code", "discord", "steam", "epic", "riot", "xbox", "photoshop", "premiere", "blender", "spotify", "chrome", "edge", "firefox", "whatsapp", "telegram", "vlc", "terminal", "notepad" };
        if (Info.Index == 0)
        {
            foreach (var p in prefer)
            {
                var a = cat.Apps.FirstOrDefault(x => x.Name.Contains(p, StringComparison.OrdinalIgnoreCase));
                if (a != null && !ids.Contains(a.Id)) ids.Add(a.Id);
                if (ids.Count >= 9) break;
            }
            foreach (var a in cat.Apps) { if (ids.Count >= 9) break; if (!ids.Contains(a.Id)) ids.Add(a.Id); }
        }
        else
        {   // ikinci ve sonraki monitörler: oyun + üretkenlik karışımı
            foreach (var g in cat.Games.Take(5)) ids.Add(g.Id);
            foreach (var a in cat.Apps.Where(x => x.Category is "Geliştirme" or "Tasarım" or "Medya" or "İletişim")) { if (ids.Count >= 9) break; ids.Add(a.Id); }
            foreach (var a in cat.Apps) { if (ids.Count >= 9) break; if (!ids.Contains(a.Id)) ids.Add(a.Id); }
        }
        Profile.QuickAccess = ids;
        Profile.Seeded = true;
        App.Ctx.Settings.Save();
    }

    // ---- Öğe yönetimi ----
    public void ToggleQuickAccess(MogItem it)
    {
        if (!Profile.QuickAccess.Remove(it.Id)) Profile.QuickAccess.Add(it.Id);
        App.Ctx.Settings.Save();
        RefreshAll();
    }

    public void AddQuickAccess(IEnumerable<MogItem> items)
    {
        foreach (var it in items) if (!Profile.QuickAccess.Contains(it.Id)) Profile.QuickAccess.Add(it.Id);
        App.Ctx.Settings.Save();
        RefreshAll();
    }

    public void AddCustom(string path)
    {
        var id = "custom:" + path;
        if (!Profile.QuickAccess.Contains(id)) Profile.QuickAccess.Add(id);
        App.Ctx.Settings.Save();
        RefreshAll();
    }

    public void SetHidden(IEnumerable<MogItem> items, bool hidden)
    {
        foreach (var it in items)
        {
            if (hidden) { if (!Profile.Hidden.Contains(it.Id)) Profile.Hidden.Add(it.Id); }
            else Profile.Hidden.Remove(it.Id);
        }
        App.Ctx.Settings.Save();
        RefreshAll();
    }
}
