using System.Windows;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using MOG.Services;

namespace MOG.Views;

public sealed partial class CardVm : ObservableObject
{
    public WindowInfo Info { get; init; } = null!;
    public long Handle => Info.Handle.ToInt64();
    [ObservableProperty] private bool _isSelected;
    public Action<CardVm>? CloseRequested { get; set; }
}

public partial class WindowCard : UserControl
{
    public WindowCard()
    {
        InitializeComponent();
        MouseEnter += (_, _) => CloseBtn.Visibility = Visibility.Visible;
        MouseLeave += (_, _) => CloseBtn.Visibility = Visibility.Collapsed;
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is CardVm vm) { App.Ctx.Windows.Close(vm.Info); vm.CloseRequested?.Invoke(vm); }
        e.Handled = true;
    }
}
