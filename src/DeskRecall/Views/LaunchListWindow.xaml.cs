using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskRecall.ViewModels;

namespace DeskRecall.Views;

/// <summary>
/// Programmliste des + als eigenes, aktivierbares Fenster ohne Rahmen.
/// Ein WPF-Popup kann keinen Tastaturfokus annehmen, solange das Widget selbst keinen Fokus annimmt
/// (WS_EX_NOACTIVATE); ein Klick in die Suche schickte die Liste dadurch nach hinten.
/// </summary>
public partial class LaunchListWindow : Window
{
    private readonly WidgetWindow _owner;
    private readonly WidgetViewModel _vm;
    public DesktopCardViewModel Card { get; }
    private bool _closing;
    private bool _ready;

    public LaunchListWindow(WidgetWindow owner, WidgetViewModel vm, DesktopCardViewModel card)
    {
        InitializeComponent();
        _owner = owner;
        _vm = vm;
        Card = card;
        DataContext = card;
        SourceInitialized += (_, _) =>
        {

            var hwnd = new WindowInteropHelper(this).Handle;
            // Eigenständiges Fenster, nicht an das nicht aktivierbare Widget gebunden.
            var ex = (long)GetWindowLongPtr(hwnd, -20);
            ex |= 0x00000080; // WS_EX_TOOLWINDOW
            ex &= ~0x08000000L; // kein WS_EX_NOACTIVATE
            SetWindowLongPtr(hwnd, -20, (IntPtr)ex);
        };
        Loaded += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            Activate();
            Focus();
            _ready = true;
            if (card.IsMoreOpen) FocusSearch();
        }, DispatcherPriority.Input);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern IntPtr GetWindowLong32(IntPtr hWnd, int nIndex);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr value);
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern IntPtr SetWindowLong32(IntPtr hWnd, int nIndex, IntPtr value);
    private static IntPtr GetWindowLongPtr(IntPtr h, int i) => IntPtr.Size == 8 ? GetWindowLongPtr64(h, i) : GetWindowLong32(h, i);
    private static IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v) => IntPtr.Size == 8 ? SetWindowLongPtr64(h, i, v) : SetWindowLong32(h, i, v);

    public void PlaceNextTo(FrameworkElement button)
    {
        try
        {
            UpdateLayout();
            var dpi = VisualTreeHelper.GetDpi(button);
            var origin = button.PointToScreen(new Point(0, 0));
            var size = new Size(button.ActualWidth, button.ActualHeight);
            var w = ActualWidth * dpi.DpiScaleX;
            var h = ActualHeight * dpi.DpiScaleY;
            var left = origin.X + size.Width * dpi.DpiScaleX - w;
            var top = origin.Y + size.Height * dpi.DpiScaleY + 4 * dpi.DpiScaleY;
            var area = WorkArea(origin);
            if (top + h > area.Bottom) top = origin.Y - h - 4 * dpi.DpiScaleY;
            if (top < area.Top) top = area.Top;
            if (left + w > area.Right) left = area.Right - w;
            if (left < area.Left) left = area.Left;
            Left = left / dpi.DpiScaleX;
            Top = top / dpi.DpiScaleY;
        }
        catch { }
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, uint flags);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO info);

    private static RECT WorkArea(Point screenPoint)
    {
        var mon = MonitorFromPoint(new POINT { X = (int)screenPoint.X, Y = (int)screenPoint.Y }, 2);
        var info = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
        if (mon != IntPtr.Zero && GetMonitorInfo(mon, ref info)) return info.rcWork;
        return new RECT { Left = 0, Top = 0, Right = (int)SystemParameters.PrimaryScreenWidth, Bottom = (int)SystemParameters.PrimaryScreenHeight };
    }

    public void FocusSearch()
    {
        Dispatcher.BeginInvoke(() =>
        {
            var box = FindSearchBox(this);
            if (box is null) return;
            Activate();
            box.Focus();
            Keyboard.Focus(box);
        }, DispatcherPriority.Input);
    }

    private static TextBox? FindSearchBox(DependencyObject root)
    {
        var n = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox tb && tb.Name == "LaunchSearchBox" && tb.IsVisible) return tb;
            if (FindSearchBox(child) is { } found) return found;
        }
        return null;
    }

    public void CloseList()
    {
        if (_closing) return;
        _closing = true;
        Card.IsLaunchOpen = false;
        Card.IsMoreOpen = false;
        try { Close(); } catch { }
    }

    private void Window_Deactivated(object? sender, EventArgs e)
    {
        if (!_ready || _closing) return;
        CloseList();
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            CloseList();
            e.Handled = true;
        }
    }

    private async void LaunchProgram_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LaunchProgramViewModel row) await _vm.StartLaunchProgramAsync(row);
    }

    private async void StartAllPrograms_Click(object sender, RoutedEventArgs e) => await _vm.StartAllLaunchProgramsAsync(Card);

    private async void ShowMorePrograms_Click(object sender, RoutedEventArgs e)
    {
        await _vm.ShowMoreProgramsAsync(Card);
        FocusSearch();
    }

    private void BackToFrequent_Click(object sender, RoutedEventArgs e) => _vm.BackToFrequent(Card);

    private void AssignProgram_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is LaunchProgramViewModel row) _vm.AssignProgram(row);
    }

    private void BrowseAssign_Click(object sender, RoutedEventArgs e) => _vm.BrowseAndAssign(Card);

    private void LaunchSearch_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox box)
        {
            Activate();
            box.Focus();
            Keyboard.Focus(box);
        }
    }

    private void LaunchSearch_TextChanged(object sender, TextChangedEventArgs e) => _vm.RefreshMoreList(Card);
}
