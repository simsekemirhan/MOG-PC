using System.Windows;
using System.Windows.Controls;
using MOG.Models;

namespace MOG.Views;

public partial class AiPageView : UserControl
{
    public AiPageView() { InitializeComponent(); }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not ActionRecord r) return;
        var (ok, msg) = App.Ctx.History.Undo(r);
        App.Ctx.Main.ShowToast(msg);
        // Koleksiyondaki öğeyi yenile (Undone görünümü)
        var items = App.Ctx.History.Items; int i = items.IndexOf(r);
        if (i >= 0) { items.RemoveAt(i); items.Insert(i, r); }
    }
}
