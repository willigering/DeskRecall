using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskRecall.Core.Settings;
using DeskRecall.Services;
using DeskRecall.ViewModels;

namespace DeskRecall.Views;

/// <summary>
/// Kleine Leiste in der Windows-Taskleiste (neben dem Infobereich): eine weiß umrandete Kachel pro Desktop („1 2 3 4 …“),
/// der aktive Desktop ist hervorgehoben. Ein Klick wechselt den Desktop, der Pfeil am Ende zeigt oder versteckt das Widget.
/// Die Leiste nimmt nie den Fokus und blendet sich bei Vollbild-Anwendungen aus.
/// </summary>
public sealed class TaskbarStripWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private const int WM_MOUSEACTIVATE = 0x0021, MA_NOACTIVATE = 3;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string cls, string? title);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr h, uint cmd);
    private const uint GW_HWNDPREV = 3;
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);

    private readonly WidgetViewModel _vm;
    private readonly AppController _controller;
    private readonly Action _toggleWidget;
    private readonly StackPanel _panel = new() { Orientation = Orientation.Horizontal };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly List<(DesktopCardViewModel Card, Border Box, TextBlock Label)> _items = new();
    private readonly ISettingsService _settings;
    private Brush _activeBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x8B, 0x6C, 0xF0)));
    private Brush _activeText = Brushes.White;
    private DesktopCardViewModel? _activeCard;
    private double _cell = 24;
    private static readonly Brush DimBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xB8, 0xB6, 0xC8)));
    private int _tick, _lastX = int.MinValue, _lastY = int.MinValue;
    private IntPtr _hwnd;

    // Fast unsichtbar, aber nicht durchsichtig: sonst klickt man bei einem Fenster mit Transparenz einfach hindurch
    private static readonly Brush HitBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x01, 0, 0, 0)));
    private static readonly Brush HoverBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)));

    private void Highlight(DesktopCardViewModel active)
    {
        _activeCard = active;
        foreach (var (card, box, label) in _items)
        {
            var on = ReferenceEquals(card, active);
            box.Background = on ? _activeBrush : HitBrush;
            label.Foreground = on ? _activeText : DimBrush;
        }
    }

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
    private string _signature = "";
    private bool _hiddenForFullscreen;

    public TaskbarStripWindow(WidgetViewModel vm, AppController controller, ISettingsService settings, Action toggleWidget)
    {
        _settings = settings;
        _vm = vm; _controller = controller; _toggleWidget = toggleWidget;
        Title = "Desk Control Leiste";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowsTransparency = true;
        Background = HitBrush; // nur die kleinen Kacheln sind sichtbar, die Taskleiste scheint durch
        SizeToContent = SizeToContent.Width; // die Höhe richtet sich nach der Taskleiste
        Content = _panel;
        UseLayoutRounding = true;

        SourceInitialized += (_, _) =>
        {
            var h = _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(h, GWL_EXSTYLE, (IntPtr)(ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            HwndSource.FromHwnd(h)?.AddHook(WndProc);
        };
        Loaded += (_, _) => { ApplyColor(); Rebuild(force: true); };
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemColors;
        _controller.LiveStateChanged += OnLiveState;
        _controller.FullscreenChanged += OnFullscreen;
        _timer.Tick += (_, _) =>
        {
            // Z-Reihenfolge alle 250 ms sichern (die Taskleiste schiebt sich beim Anklicken nach vorn), Position nur alle 2 s neu berechnen
            if (++_tick % 8 == 0) Reposition();
            else if (_hwnd != IntPtr.Zero && GetWindow(_hwnd, GW_HWNDPREV) != IntPtr.Zero) SetWindowPos(_hwnd, new IntPtr(-1), 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE); // nur wenn etwas darüber liegt: sonst flackert es
        };
        IsVisibleChanged += (_, _) =>
        {
            _controller.StripUiActive = IsVisible;
            if (IsVisible) { _timer.Start(); _controller.MarkDirty(); } else _timer.Stop();
        };
    }

    private void OnSystemColors(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
            Dispatcher.BeginInvoke(() => ApplyColor());
    }

    /// <summary>Liest die gewählte Farbe (Windows-Akzentfarbe, Vorgabe oder eigene) und färbt den aktiven Desktop um.</summary>
    public void ApplyColor()
    {
        var w = _settings.Current.Widget;
        byte r = 0x8B, g = 0x6C, b = 0xF0;
        if (w.StripColor == StripColors.Windows) { if (!TrySystemAccent(out r, out g, out b)) { r = 0x8B; g = 0x6C; b = 0xF0; } }
        else if (w.StripColor == StripColors.Custom) { if (!StripColors.TryParseHex(w.StripCustomColor, out r, out g, out b)) { r = 0x8B; g = 0x6C; b = 0xF0; } }
        else
        {
            var preset = StripColors.Presets.FirstOrDefault(p => p.Key == w.StripColor);
            if (string.IsNullOrEmpty(preset.Hex) || !StripColors.TryParseHex(preset.Hex, out r, out g, out b)) { r = 0x8B; g = 0x6C; b = 0xF0; }
        }
        _activeBrush = Freeze(new SolidColorBrush(Color.FromRgb(r, g, b)));
        _activeText = StripColors.NeedsDarkText(r, g, b) ? Freeze(new SolidColorBrush(Color.FromRgb(0x1C, 0x1B, 0x26))) : Brushes.White;
        if (_activeCard is not null) Highlight(_activeCard);
    }

    private static bool TrySystemAccent(out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (key?.GetValue("AccentColor") is int abgr) // 0xAABBGGRR
            {
                r = (byte)(abgr & 0xFF); g = (byte)((abgr >> 8) & 0xFF); b = (byte)((abgr >> 16) & 0xFF);
                return true;
            }
            var c = SystemParameters.WindowGlassColor;
            r = c.R; g = c.G; b = c.B;
            return true;
        }
        catch { return false; }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_MOUSEACTIVATE) { handled = true; return (IntPtr)MA_NOACTIVATE; }
        return IntPtr.Zero;
    }

    private void OnLiveState() => Dispatcher.BeginInvoke(() => Rebuild(force: false), DispatcherPriority.Normal);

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
        _lastX = int.MinValue; // Größe kann sich geändert haben: Position neu setzen
        _panel.Children.Clear();
        _items.Clear();
        _activeCard = cards.FirstOrDefault(c => c.IsActive);
        foreach (var card in cards)
        {
            var c = card;
            var label = new TextBlock
            {
                Text = c.ShortNumber, FontSize = 12, FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Foreground = c.IsActive ? _activeText : DimBrush,
            };
            var b = MakeButton(label, c.IsActive ? _activeBrush : HitBrush, c.DisplayName);
            // sofort beim Drücken reagieren und die Hervorhebung ohne Wartezeit setzen
            b.MouseLeftButtonDown += (_, e) => { Highlight(c); _vm.SwitchDesktopCommand.Execute(c); e.Handled = true; };
            _items.Add((c, b, label));
            _panel.Children.Add(b);
        }
        var open = new TextBlock
        {
            Text = "", FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe Fluent Icons"), FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = DimBrush,
        };
        var more = MakeButton(open, HitBrush, "Widget zeigen oder verstecken");
        more.BorderBrush = Brushes.Transparent; more.Tag = "more"; more.Margin = new Thickness(0);
        more.MouseLeftButtonDown += (_, e) => { _toggleWidget(); e.Handled = true; };
        _panel.Children.Add(more);
        UpdateLayout();
        Reposition();
    }

    private static Border MakeButton(UIElement content, Brush background, string tip)
    {
        var b = new Border
        {
            Width = 24, Height = 24, Margin = new Thickness(3, 0, 3, 0), CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center,
            BorderBrush = Brushes.White, BorderThickness = new Thickness(1.5),
            Background = background, Child = content, Cursor = Cursors.Hand, ToolTip = tip,
        };
        b.MouseEnter += (_, _) => { if (ReferenceEquals(b.Background, HitBrush)) b.Background = HoverBrush; };
        b.MouseLeave += (_, _) => { if (ReferenceEquals(b.Background, HoverBrush)) b.Background = HitBrush; };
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
        // Genau so hoch wie die Taskleiste (bei senkrechter Taskleiste eine feste Höhe)
        var horizontal = tb.Right - tb.Left >= tb.Bottom - tb.Top;
        var wantHeight = horizontal ? (tb.Bottom - tb.Top) / dpi.DpiScaleY : 36;
        if (Math.Abs(Height - wantHeight) > 0.5 || double.IsNaN(Height))
        {
            Height = wantHeight;
            _cell = Math.Clamp(Math.Round(wantHeight * 0.56), 20, 30); // kleine, quadratische Kacheln
            foreach (var child in _panel.Children)
                if (child is Border cell) { { var more = cell.Tag as string == "more"; cell.Height = more ? wantHeight : _cell; cell.Width = more ? Math.Round(_cell * 1.3) : _cell; } }
            UpdateLayout();
            _lastX = int.MinValue;
        }
        var w = (int)Math.Ceiling(ActualWidth * dpi.DpiScaleX);
        var h = horizontal ? tb.Bottom - tb.Top : (int)Math.Ceiling(wantHeight * dpi.DpiScaleY);
        if (w <= 0 || h <= 0) return;

        var notify = FindWindowEx(tray, IntPtr.Zero, "TrayNotifyWnd", null);
        var notifyLeft = tb.Right - (int)(220 * dpi.DpiScaleX);
        if (notify != IntPtr.Zero && GetWindowRect(notify, out var nr) && nr.Right - nr.Left > 10 && nr.Left > tb.Left) notifyLeft = nr.Left;

        int x, y;
        if (horizontal)
        {
            // Taskleiste unten oder oben: links vom Infobereich, senkrecht mittig
            x = notifyLeft - w - (int)(28 * dpi.DpiScaleX);
            y = tb.Top;
        }
        else
        {
            // Taskleiste links oder rechts: unten, oberhalb des Infobereichs
            x = tb.Left + (tb.Right - tb.Left - w) / 2;
            y = tb.Bottom - h - (int)(120 * dpi.DpiScaleY);
        }
        // Nur bewegen, wenn sich die Position wirklich geändert hat: jeder unnötige Aufruf kann ein Flackern auslösen
        if (x == _lastX && y == _lastY && IsVisible) return;
        _lastX = x; _lastY = y;
        SetWindowPos(hwnd, new IntPtr(-1), x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    public void Remove()
    {
        _controller.LiveStateChanged -= OnLiveState;
        _controller.FullscreenChanged -= OnFullscreen;
        _controller.StripUiActive = false;
        _timer.Stop();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemColors;
        Close();
    }
}
