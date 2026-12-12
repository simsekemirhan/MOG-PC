using System.Windows;
using System.Windows.Controls;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

public partial class TopBarWindow : BarWindowBase
{
    public TopBarWindow(MonitorViewModel vm) : base(vm, true, 40)
    {
        InitializeComponent();
    }

    private void Search_Click(object sender, RoutedEventArgs e) => SearchWindow.ShowPalette();

    private void Quick_Click(object sender, RoutedEventArgs e) => QuickSettingsWindow.Toggle(this);

    private void Avatar_Click(object sender, RoutedEventArgs e)
    {
        var m = Vm.Main;
        var cm = new ContextMenu { PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        cm.Items.Add(MenuKit.Item("MOG Ayarları", () => SettingsWindow.ShowSingleton(), "\uE713"));
        cm.Items.Add(MenuKit.Item("Dosya Gezgini", () => ShellLauncher.Start("explorer.exe"), "\uE838"));
        cm.Items.Add(MenuKit.Item("Windows Ayarları", () => ShellLauncher.OpenUri("ms-settings:"), "\uE713"));
        cm.Items.Add(new Separator());
        cm.Items.Add(MenuKit.Item("Klasik masaüstüne dön", () => App.Ctx.ExitToClassic(true), "\uE80F"));
        cm.Items.Add(MenuKit.Item("MOG'dan çık", () => App.Ctx.ExitToClassic(false), "\uE7E8"));
        HoldOpen(true);
        cm.Closed += (_, _) => HoldOpen(false);
        cm.IsOpen = true;
    }
}
