using System.Text.Json.Serialization;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using MOG.Services;

namespace MOG.Models;

public enum ItemKind { App, Game, Project, File }
public enum FileCategory { Document, Image, Video, Audio, Archive, Installer, Uninstaller, Code, Other }

/// <summary>Uygulama, oyun, proje veya dosya — arayüzde ortak gösterilen öğe.</summary>
public sealed partial class MogItem : ObservableObject
{
    public string Id { get; init; } = "";
    public string Name { get; set; } = "";
    public ItemKind Kind { get; init; }
    public string Source { get; set; } = "";
    public string Category { get; set; } = "";
    public FileCategory FileCat { get; set; } = FileCategory.Other;
    /// <summary>exe / klasör / dosya yolu.</summary>
    public string Path { get; set; } = "";
    /// <summary>Başlatma hedefi: yol, protokol (steam://...) veya shell:AppsFolder\AUMID.</summary>
    public string Launch { get; set; } = "";
    public string? Arguments { get; set; }
    public string? WorkingDir { get; set; }
    public long SizeBytes { get; set; }
    public DateTime Modified { get; set; }
    public string? CoverPath { get; set; }
    public string? CoverUrl { get; set; }
    public string? IconKey { get; set; }
    public string? Family { get; set; }
    public string? Subtype { get; set; }
    public string? Publisher { get; set; }
    public string? RelatedApp { get; set; }
    public string? UninstallString { get; set; }

    [ObservableProperty] private int _familyCount;
    [ObservableProperty] private bool _isSelected;

    private ImageSource? _icon, _cover;
    private bool _iconReq, _coverReq;

    public ImageSource? Icon
    {
        get
        {
            if (_icon == null && !_iconReq)
            {
                _iconReq = true;
                IconService.Request(IconKey ?? Path, 96, Kind == ItemKind.File, img => { _icon = img; OnPropertyChanged(nameof(Icon)); });
            }
            return _icon;
        }
    }

    public ImageSource? Cover
    {
        get
        {
            if (_cover == null && !_coverReq && Kind == ItemKind.Game)
            {
                _coverReq = true;
                CoverService.Request(this, img => { _cover = img; OnPropertyChanged(nameof(Cover)); });
            }
            return _cover;
        }
    }

    public string SizeText => SizeBytes <= 0 ? "" : Fmt.Size(SizeBytes);
    public string AgeText => Modified == default ? "" : Fmt.Ago(Modified);
    public string VersionBadge => FamilyCount > 1 ? $"{FamilyCount} sürüm" : "";
    public string Glyph => Kind switch
    {
        ItemKind.Game => "🎮",
        ItemKind.Project => "📁",
        ItemKind.App => "▣",
        _ => FileCat switch
        {
            FileCategory.Image => "🖼", FileCategory.Video => "🎬", FileCategory.Audio => "🎵", FileCategory.Archive => "🗜",
            FileCategory.Installer => "📦", FileCategory.Uninstaller => "🗑", FileCategory.Code => "⌨", _ => "📄"
        }
    };

    public void RaiseMeta()
    {
        OnPropertyChanged(nameof(SizeText)); OnPropertyChanged(nameof(AgeText)); OnPropertyChanged(nameof(VersionBadge));
    }
}

public sealed class MonitorProfile
{
    public string Id { get; set; } = "";
    public string Wallpaper { get; set; } = "preset:aurora";
    public string Page { get; set; } = "Desktop";
    public bool Seeded { get; set; }
    public bool ShowSystem { get; set; } = true;
    public bool ShowQuickAccess { get; set; } = true;
    public bool ShowProjects { get; set; } = true;
    public bool ShowGames { get; set; } = true;
    public bool ShowFiles { get; set; } = true;
    public bool ShowRecent { get; set; } = true;
    public bool ShowAi { get; set; } = true;
    public string SortMode { get; set; } = "Name";
    public List<string> QuickAccess { get; set; } = new();
    public List<string> Hidden { get; set; } = new();
}

public sealed class PinnedApp
{
    public string Key { get; set; } = "";     // exe yolu (küçük harf) veya ItemId
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string Launch { get; set; } = "";
}

public sealed class CustomItem
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    public string MonitorId { get; set; } = "";
}

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    // Görünüm
    public string Theme { get; set; } = "Gece";
    public string Accent { get; set; } = "#5B8CFF";
    public double PanelOpacity { get; set; } = 0.74;
    public double IconSize { get; set; } = 56;
    public double CornerRadius { get; set; } = 14;
    // Sistem
    public bool Autostart { get; set; } = true;
    public bool HideDesktopIcons { get; set; } = true;
    public bool HideWindowsTaskbar { get; set; } = false;
    public bool AutoHideBars { get; set; } = true;
    public bool UseMogAltTab { get; set; } = true;
    public bool SuppressBarsInFullscreen { get; set; } = true;
    public bool FirstRunDone { get; set; }
    // Tarama
    public List<string> ScanRoots { get; set; } = new();
    public List<string> ExcludedFolders { get; set; } = new();
    // Yerleşimler
    public Dictionary<string, MonitorProfile> Monitors { get; set; } = new();
    public Dictionary<string, string> Placement { get; set; } = new();   // öğe -> monitör (yoksa tüm ekranlar)
    public Dictionary<string, string> CategoryOverrides { get; set; } = new();
    public Dictionary<string, List<string>> Groups { get; set; } = new();  // YZ sanal grupları (dosya taşımaz)
    public List<string> Pinned { get; set; } = new();                       // öğe kimlikleri (sabitlenenler)
    public List<PinnedApp> BarPinned { get; set; } = new();
    public List<CustomItem> CustomItems { get; set; } = new();
    // Hava durumu
    public string WeatherCity { get; set; } = "";
    public double WeatherLat { get; set; }
    public double WeatherLon { get; set; }
    // Gemini
    public string GeminiKeyProtected { get; set; } = "";
    public string GeminiModel { get; set; } = "";
    public bool GeminiFreeTier { get; set; } = true;
    public bool GeminiAllowFileContent { get; set; } = false;
    public string LastInteractionId { get; set; } = "";
}

public sealed class ActionRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateTime Time { get; set; } = DateTime.Now;
    public string Kind { get; set; } = "";   // Move, Rename, CreateFolder, CreateFile
    public string Description { get; set; } = "";
    public string From { get; set; } = "";
    public string To { get; set; } = "";
    public string Source { get; set; } = "Kullanıcı";
    public bool Undone { get; set; }
    [JsonIgnore] public string TimeText => Time.ToString("HH:mm:ss");
}

public static class Fmt
{
    public static string Size(long b)
    {
        double v = b; string[] u = { "B", "KB", "MB", "GB", "TB" }; int i = 0;
        while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
        return (i >= 3 ? v.ToString("0.#") : v.ToString("0")) + " " + u[i];
    }

    public static string Ago(DateTime t)
    {
        var d = DateTime.Now - t;
        if (d.TotalSeconds < 45) return "az önce";
        if (d.TotalMinutes < 60) return $"{(int)Math.Max(1, d.TotalMinutes)} dk önce";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours} sa önce";
        if (d.TotalDays < 30) return $"{(int)d.TotalDays} gün önce";
        return t.ToString("dd.MM.yyyy");
    }
}
