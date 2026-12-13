using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskRecall.Services;
using DeskRecall.ViewModels;

namespace DeskRecall.Views;

/// <summary>
/// Kleine Leiste in der Windows-Taskleiste (neben dem Infobereich): ein Feld pro Desktop („1 2 3 4 …“),
/// der aktive Desktop ist hervorgehoben. Ein Klick wechselt den Desktop, der Pfeil am Ende zeigt oder versteckt das Widget.
/// Die Leiste nimmt nie den Fokus und blendet sich bei Vollbild-Anwendungen aus.
/// </summary>
public sealed class TaskbarStripWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    private const uint SWP_NOSIZE = 0x1, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);

    private readonly WidgetViewModel _vm;
    private readonly AppController _controller;
    private readonly Action _toggleWidget;
    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };
    private string _signature = "";
    private bool _hiddenForFullscreen;

    public TaskbarStripWindow(WidgetViewModel vm, AppController controller, Action toggleWidget)
    {
        _vm = vm; _controller = controller; _toggleWidget = toggleWidget;
        Title = "Desk Control Leiste";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowsTransparency = false;
        Background = new SolidColorBrush(Color.FromRgb(0x1C, 0x1B, 0x26));
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = new Border { Padding = new Thickness(3), Child = _panel };
        UseLayoutRounding = true;

        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(h)?.AddHook(WndProc);
        };
        Loaded += (_, _) => Rebuild(force: true);
        _controller.LiveStateChanged += OnLiveState;
        _controller.FullscreenChanged += OnFullscreen;
        _timer.Tick += (_, _) => Reposition();
        IsVisibleChanged += (_, _) =>
        {
            _controller.StripUiActive = IsVisible;
            if (IsVisible) { _timer.Start(); _controller.MarkDirty(); } else _timer.Stop();
        };
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE) { handled = true; return (IntPtr)MA_NOACTIVATE; }
        return IntPtr.Zero;
    }

    private void OnLiveState() => Dispatcher.BeginInvoke(() => Rebuild(force: false), DispatcherPriority.Background);

    private void OnFullscreen(bool fullscreen)
    {
        Dispatcher.BeginInvoke(() =>
        {
            if (fullscreen && IsVisible) { _hiddenForFullscreen = true; Hide(); }
            else if (!fullscreen && _hiddenForFullscreen) { _hiddenForFullscreen = false; Show(); Reposition(); }
        });
    }

    private void Rebuild(bool force)
    {
        var cards = _vm.Cards;
        var sig = string.Join("|", cards.Select(c => $"{c.Index}:{c.IsActive}:{c.DisplayName}"));
        if (!force && sig == _signature) return;
        _signature = sig;
        _panel.Children.Clear();
        foreach (var card in cards)
        {
            var c = card;
            var label = new TextBlock
            {
                Text = c.ShortNumber, FontSize = 13, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = c.IsActive ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xB8, 0xB6, 0xC8)),
            };
            var b = MakeButton(label, c.IsActive ? new SolidColorBrush(Color.FromRgb(0x8B, 0x6C, 0xF0)) : Brushes.Transparent, c.DisplayName);
            b.MouseLeftButtonUp += (_, e) => { _vm.SwitchDesktopCommand.Execute(c); e.Handled = true; };
            _panel.Children.Add(b);
        }
        var open = new TextBlock
        {
            Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons"), FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xB8, 0xB6, 0xC8)),
        };
        var more = MakeButton(open, Brushes.Transparent, "Widget zeigen oder verstecken");
        more.MouseLeftButtonUp += (_, e) => { _toggleWidget(); e.Handled = true; };
        _panel.Children.Add(more);
        UpdateLayout();
        Reposition();
    }

    private static Border MakeButton(UIElement content, Brush background, string tip)
    {
        var b = new Border
        {
            Width = 26, Height = 26, Margin = new Thickness(1, 0, 1, 0), CornerRadius = new CornerRadius(5),
            Background = background, Child = content, Cursor = Cursors.Hand, ToolTip = tip,
        };
        var normal = background;
        b.MouseEnter += (_, _) => { if (Equals(normal, Brushes.Transparent)) b.Background = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)); };
        b.MouseLeave += (_, _) => b.Background = normal;
        return b;
    }

    /// <summary>Setzt die Leiste in die Taskleiste, links neben den Infobereich, und hält sie über der Taskleiste.</summary>
    private void Reposition()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        var tray = FindWindow("Shell_TrayWnd", null);
        if (tray == IntPtr.Zero || !GetWindowRect(tray, out var tb)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        var w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var h = (int)Math.Ceiling(ActualHeight * dpi.DpiScaleY);
        if (w <= 0 || h <= 0) return;

        var notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        var notifyLeft = tb.Right - (int)(220 * dpi.DpiScaleX);
        if (notify != IntPtr.Zero && GetWindowRect(notify, out var nr) && nr.Right - nr.Left > 10 && nr.Left > tb.Left) notifyLeft = nr.Left;

        int x, y;
        if (tb.Right - tb.Left >= tb.Bottom - tb.Top)
        {
            // Taskleiste unten oder oben: links vom Infobereich, senkrecht mittig
            x = notifyLeft - w - (int)(8 * dpi.DpiScaleX);
            y = tb.Top + (tb.Bottom - tb.Top - h) / 2;
        }
        else
        {
            // Taskleiste links oder rechts: unten, oberhalb des Infobereichs
            x = tb.Left + (tb.Right - tb.Left - w) / 2;
            y = tb.Bottom - h - (int)(120 * dpi.DpiScaleY);
        }
        SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void Remove()
    {
        _controller.LiveStateChanged -= OnLiveState;
        _controller.FullscreenChanged -= OnFullscreen;
        _controller.StripUiActive = false;
        _timer.Stop();
        Close();
    }
}
