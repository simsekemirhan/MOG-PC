using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using MOG.ViewModels;

namespace MOG.Views;

public partial class ItemsPageView : UserControl
{
    private ItemsPageViewModel? _vm;

    public ItemsPageView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            _vm = e.NewValue as ItemsPageViewModel;
            if (_vm == null) return;
            TileList.ItemTemplate = (DataTemplate)FindResource(_vm.IsList ? "RowTemplate" : _vm.IsCovers ? "CoverTemplate" : "TileTemplate");
            if (_vm.IsList) TileList.ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(StackPanel)));
            _vm.Items.CollectionChanged += (_, _) => EmptyText.Visibility = _vm.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var sort = ItemBehavior.GetMonitor(this)?.Profile.SortMode ?? "Name";
            SortBox.SelectedIndex = sort switch { "Type" => 1, "Date" => 2, "Size" => 3, _ => 0 };
            _vm.Refresh();
        };
    }

    private void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SortBox.SelectedItem is not ComboBoxItem it || it.Tag is not string mode) return;
        var mon = ItemBehavior.GetMonitor(this);
        if (mon == null || mon.Profile.SortMode == mode) return;
        mon.Profile.SortMode = mode;
        App.Ctx.Settings.Save();
        _vm?.Refresh();
    }
}
