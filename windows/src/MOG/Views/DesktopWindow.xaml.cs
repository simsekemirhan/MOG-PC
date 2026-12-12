using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using MOG.Models;
using MOG.Native;
using MOG.Services;
using MOG.ViewModels;

namespace MOG.Views;

/// <summary>
/// Monitörün tamamını kaplayan, diğer programların ARKASINDA kalan masaüstü penceresi.
/// Normal üst düzey pencere olarak HWND_BOTTOM'da tutulur (Progman'a gömülmez) → tıklama engeli / siyah ekran riski yok.
/// </summary>
public partial class DesktopWindow : Window
{
    private readonly MonitorViewModel _vm;
    private readonly Dictionary<string, UIElement> _views = new();
    private IntPtr _hwnd;
    private double _stripX = double.NaN;

    public DesktopWindow(MonitorViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        ItemBehavior.SetMonitor(this, vm);
        Wall.DecodeWidth = vm.Info.PixelWidth;
        Left = vm.Info.Bounds.Left / vm.Info.Scale; Top = vm.Info.Bounds.Top / vm.Info.Scale;
        Width = vm.Info.PixelWidth / vm.Info.Scale; Height = vm.Info.PixelHeight / vm.Info.Scale;
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MonitorViewModel.Page)) ShowPage(vm.Page, true); };
        SourceInitialized += OnSourceInit;
        DpiChanged += (_, _) => Place();
        Activated += (_, _) => PushBottom();
        StateChanged += (_, _) => { if (WindowState != WindowState.Normal) { WindowState = WindowState.Normal; Place(); } };
        Loaded += (_, _) => ShowPage(vm.Page, false);
    }

    private void OnSourceInit(object? s, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        W.ToolWindowNoActivate(_hwnd, false);         // Alt+Tab / görev çubuğunda görünmez
        HwndSource.FromHwnd(_hwnd)?.AddHook(Hook);
        Place();
    }

    public void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        var b = _vm.Info.Bounds;
        W.SetWindowPos(_hwnd, W.HWND_BOTTOM, b.Left, b.Top, b.Width, b.Height, W.SWP_NOACTIVATE | W.SWP_SHOWWINDOW);
    }

    private void PushBottom() => W.SetWindowPos(_hwnd, W.HWND_BOTTOM, 0, 0, 0, 0, W.SWP_NOMOVE | W.SWP_NOSIZE | W.SWP_NOACTIVATE);

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wp, IntPtr lp, ref bool handled)
    {
        if (msg == (int)W.WM_WINDOWPOSCHANGING)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lp);
            if ((pos.flags & W.SWP_NOZORDER) == 0)
            {
                pos.hwndInsertAfter = W.HWND_BOTTOM;
                Marshal.StructureToPtr(pos, lp, false);
            }
        }
        else if (msg == (int)W.WM_SYSCOMMAND && (wp.ToInt32() & 0xFFF0) == W.SC_MINIMIZE) handled = true;
        return IntPtr.Zero;
    }

    // ---------- Sayfalar ----------
    private UIElement Create(string page) => page switch
    {
        "Files" => new ItemsPageView { DataContext = _vm.Files },
        "Apps" => new ItemsPageView { DataContext = _vm.Apps },
        "Games" => new ItemsPageView { DataContext = _vm.Games },
        "Projects" => new ItemsPageView { DataContext = _vm.Projects },
        "AI" => new AiPageView(),
        _ => new DashboardView()
    };

    private void ShowPage(string page, bool animate)
    {
        if (!_views.TryGetValue(page, out var view)) _views[page] = view = Create(page);
        if (page != "Desktop" && view is FrameworkElement { DataContext: ItemsPageViewModel ip }) ip.Refresh();
        ItemActions.ClearSelection();
        PageHost.Content = view;
        if (animate) PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)));
    }

    // ---------- Masaüstü etkileşimi ----------
    private void Desk_Down(object sender, MouseButtonEventArgs e)
    {
        ItemActions.ClearSelection();
        Keyboard.ClearFocus();
        Focus();
    }

    private void Desk_Right(object sender, MouseButtonEventArgs e)
    {
        var cm = DesktopMenu.Build(_vm);
        cm.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        cm.IsOpen = true;
        e.Handled = true;
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (Keyboard.FocusedElement is TextBox) { if (ctrl && e.Key == Key.K) { SearchWindow.ShowPalette(); e.Handled = true; } return; }
        if (ctrl && e.Key == Key.K) SearchWindow.ShowPalette();
        else if (ctrl && e.Key == Key.V) { int n = FileOps.Paste(AppPaths.Desktop); _vm.Main.ShowToast(n > 0 ? $"{n} öğe masaüstüne yapıştırıldı" : "Panoda dosya yok"); }
        else if (ctrl && e.Key == Key.Z) { var l = App.Ctx.History.LastUndoable(); if (l != null) _vm.Main.ShowToast(App.Ctx.History.Undo(l).message); }
        else if (ctrl && (e.Key == Key.C || e.Key == Key.X)) FileOps.CopyToClipboard(ItemActions.Selected.Where(i => i.Kind is ItemKind.File or ItemKind.Project).Select(i => i.Path), e.Key == Key.X);
        else if (e.Key == Key.F5) _ = App.Ctx.Catalog.RefreshAllAsync();
        else if (e.Key == Key.Escape) ItemActions.ClearSelection();
        else if (e.Key == Key.Enter) ItemActions.Selected.ToList().ForEach(ItemActions.Open);
        else if (e.Key == Key.Delete) _ = ItemActions.DeleteAsync(ItemActions.Selected.ToList());
        else if (e.Key == Key.F2 && ItemActions.Selected.Count == 1 && ItemActions.Selected[0].Kind == ItemKind.File) _ = ItemActions.RenameAsync(ItemActions.Selected[0]);
        else if (ctrl && e.Key == Key.Right) _vm.NextPage(1);
        else if (ctrl && e.Key == Key.Left) _vm.NextPage(-1);
        else return;
        e.Handled = true;
    }

    // ---------- Sayfa kaydırma ----------
    private void Strip_Down(object s, MouseButtonEventArgs e) => _stripX = e.GetPosition(this).X;
    private void Strip_Up(object s, MouseButtonEventArgs e)
    {
        if (double.IsNaN(_stripX)) return;
        var dx = e.GetPosition(this).X - _stripX; _stripX = double.NaN;
        if (Math.Abs(dx) > 70) _vm.NextPage(dx < 0 ? 1 : -1);
    }
    private void Strip_Wheel(object s, MouseWheelEventArgs e) => _vm.NextPage(e.Delta < 0 ? 1 : -1);
    private void Strip_Manip(object s, ManipulationCompletedEventArgs e)
    {
        var dx = e.TotalManipulation.Translation.X;
        if (Math.Abs(dx) > 70) _vm.NextPage(dx < 0 ? 1 : -1);
    }
}
