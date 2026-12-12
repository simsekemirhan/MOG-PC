using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MOG.Models;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

/// <summary>Boş metni Görünür, doluyu Gizli yapar (şehir seç düğmesi için).</summary>
public sealed class EmptyToVisible : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => string.IsNullOrEmpty(v?.ToString()) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public partial class DashboardView : UserControl
{
    public DashboardView() { InitializeComponent(); }

    private async void City_Click(object sender, RoutedEventArgs e)
    {
        var city = await Dialogs.PromptAsync("Hava durumu", "Şehir adı (ör. İstanbul)", "", "Ayarla");
        if (city == null) return;
        if (!await App.Ctx.Weather.SetCityAsync(city)) App.Ctx.Main.ShowToast("Şehir bulunamadı veya internet yok.");
    }

    private void AddQuick_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MonitorViewModel mon) return;
        var cat = App.Ctx.Catalog;
        var cm = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        var already = new HashSet<string>(mon.Profile.QuickAccess);
        var groups = cat.Apps.Concat(cat.Games).Where(i => !already.Contains(i.Id)).GroupBy(i => i.Kind == ItemKind.Game ? "Oyunlar" : i.Category).OrderBy(g => g.Key);
        foreach (var g in groups)
        {
            var sub = MenuKit.Sub(g.Key, null, g.OrderBy(i => i.Name).Take(60).Select(i => (object)MenuKit.Item(i.Name, () => mon.AddQuickAccess(new[] { i }))).ToArray());
            cm.Items.Add(sub);
        }
        cm.Items.Add(new Separator());
        cm.Items.Add(MenuKit.Item("Dosya / klasör seç…", () =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Hızlı erişime ekle", CheckFileExists = true };
            if (dlg.ShowDialog() == true) mon.AddCustom(dlg.FileName);
        }, "\uE838"));
        if (cm.Items.Count == 1) cm.Items.Insert(0, MenuKit.Item("Uygulama listesi henüz taranıyor…", null, null, null, false));
        cm.IsOpen = true;
    }
}
