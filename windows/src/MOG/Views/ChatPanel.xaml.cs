using System.Collections.Specialized;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

public sealed class ZeroToVisible : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => v is int i && i == 0 ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

public partial class ChatPanel : UserControl
{
    public ChatPanel()
    {
        Resources.Add("InvZeroVis", new ZeroToVisible());
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue is ChatViewModel vm)
                vm.Messages.CollectionChanged += (_, a) => { if (a.Action == NotifyCollectionChangedAction.Add) Dispatcher.BeginInvoke(new Action(() => Scroll.ScrollToEnd())); };
        };
    }

    private async void SaveKey_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ChatViewModel vm && await vm.SaveKeyAsync(KeyBox.Password)) KeyBox.Clear();
    }

    private void GetKey_Click(object sender, RoutedEventArgs e) => ShellLauncher.OpenUri("https://aistudio.google.com/apikey");

    private void Input_Key(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0 && DataContext is ChatViewModel vm)
        {
            vm.SendCommand.Execute(null);
            e.Handled = true;
        }
    }
}
