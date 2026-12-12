using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using MOG.Models;
using MOG.Native;
using MOG.Services;

namespace MOG.Views;

public sealed class SearchResult
{
    public string Title { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Glyph { get; init; } = "";
    public ImageSource? Icon => Item?.Icon;
    public MogItem? Item { get; init; }
    public Action? Run { get; init; }
}

/// <summary>Her yerde ara (Ctrl+K): uygulama, oyun, proje, dosya, pencere ve komutlar.</summary>
public partial class SearchWindow : Window
{
    private static SearchWindow? _instance;

    public static void ShowPalette()
    {
        if (_instance != null) { _instance.Close(); return; }
        _instance = new SearchWindow();
        _instance.Show();
        _instance.Activate();
    }

    public SearchWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            W.ToolWindowNoActivate(h, false); W.RoundCorners(h);
            W.GetCursorPos(out var p);
            var m = App.Ctx.Monitors.FromPoint(p.X, p.Y) ?? App.Ctx.Monitors.Primary;
            var dpi = VisualTreeHelper.GetDpi(this);
            int w = (int)(680 * dpi.DpiScaleX);
            W.SetWindowPos(h, W.HWND_TOPMOST, m.Bounds.Left + (m.Bounds.Width - w) / 2, m.Bounds.Top + (int)(m.Bounds.Height * 0.16), 0, 0, W.SWP_NOSIZE);
        };
        Loaded += (_, _) => { Box.Focus(); Fill(""); };
        Deactivated += (_, _) => Close();
        Closed += (_, _) => _instance = null;
    }

    private void Box_Changed(object s, TextChangedEventArgs e) => Fill(Box.Text.Trim());

    private void Fill(string q)
    {
        var cat = App.Ctx.Catalog;
        var list = new List<SearchResult>();
        if (q.Length == 0)
        {
            foreach (var a in cat.Apps.Take(6)) list.Add(FromItem(a));
        }
        else
        {
            foreach (var a in cat.Apps.Where(x => x.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).OrderBy(x => !x.Name.StartsWith(q, StringComparison.CurrentCultureIgnoreCase)).Take(6)) list.Add(FromItem(a));
            foreach (var g in cat.Games.Where(x => x.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(4)) list.Add(FromItem(g));
            foreach (var p in cat.Index.Projects.Where(x => x.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(4)) list.Add(FromItem(p));
            foreach (var f in cat.Index.QueryFiles(q, null, "Date", 8)) list.Add(FromItem(f));
            foreach (var w in App.Ctx.Windows.Windows.Where(x => x.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)).Take(3))
            {
                var ww = w;
                list.Add(new SearchResult { Title = ww.Title, Subtitle = ww.ProcessName, Kind = "Açık pencere", Glyph = "🗔", Run = () => App.Ctx.Windows.Focus(ww) });
            }
            list.Add(new SearchResult { Title = $"Gemini'ye sor: “{q}”", Subtitle = "Yapay zekâ asistanı", Kind = "Gemini", Glyph = "✦", Run = () => AskGemini(q) });
        }
        foreach (var cmd in new (string t, string k, Action a)[]
        {
            ("MOG Ayarları", "ayar", () => SettingsWindow.ShowSingleton()), ("Klasik masaüstüne dön", "klasik masaüstü kapat", () => App.Ctx.ExitToClassic(true)),
            ("Dosyaları yeniden tara", "tara yenile", () => _ = App.Ctx.Catalog.RefreshAllAsync())
        })
            if (q.Length > 1 && cmd.k.Contains(q, StringComparison.CurrentCultureIgnoreCase) || cmd.t.Contains(q, StringComparison.CurrentCultureIgnoreCase) && q.Length > 1)
                list.Add(new SearchResult { Title = cmd.t, Subtitle = "MOG komutu", Kind = "Komut", Glyph = "⚙", Run = cmd.a });
        Results.ItemsSource = list;
        if (list.Count > 0) Results.SelectedIndex = 0;
    }

    private static SearchResult FromItem(MogItem it) => new()
    {
        Title = it.Name, Item = it, Glyph = it.Glyph, Run = () => ItemActions.Open(it),
        Subtitle = it.Kind is ItemKind.File or ItemKind.Project ? it.Path : it.Source,
        Kind = it.Kind switch { ItemKind.App => "Uygulama", ItemKind.Game => "Oyun", ItemKind.Project => "Proje", _ => "Dosya" }
    };

    private static void AskGemini(string q)
    {
        var host = App.Ctx.Hosts.FirstOrDefault(h => h.Info.IsPrimary) ?? App.Ctx.Hosts.FirstOrDefault();
        if (host != null) host.Vm.Page = "AI";
        App.Ctx.Main.Chat.QuickCommand.Execute(q);
    }

    private void Run()
    {
        var r = Results.SelectedItem as SearchResult;
        Close();
        r?.Run?.Invoke();
    }

    private void Box_Key(object s, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Close(); e.Handled = true; break;
            case Key.Enter: Run(); e.Handled = true; break;
            case Key.Down: Results.SelectedIndex = Math.Min(Results.Items.Count - 1, Results.SelectedIndex + 1); Results.ScrollIntoView(Results.SelectedItem); e.Handled = true; break;
            case Key.Up: Results.SelectedIndex = Math.Max(0, Results.SelectedIndex - 1); Results.ScrollIntoView(Results.SelectedItem); e.Handled = true; break;
        }
    }

    private void Results_Double(object s, MouseButtonEventArgs e) => Run();
}
