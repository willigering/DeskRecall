using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskRecall.Core.Geometry;
using DeskRecall.Core.Models;
using DeskRecall.Core.Settings;
using DeskRecall.Services;
using DeskRecall.ViewModels;
using static DeskRecall.Services.UiNative;

namespace DeskRecall.Views;

/// <summary>
/// Das Widget am Bildschirmrand. Es lässt sich an allen vier Rändern entlangziehen,
/// eingeklappt und aufgeklappt, und bleibt dabei am Rand. Es nimmt niemals den Fokus
/// (WS_EX_NOACTIVATE + Toolfenster), erscheint nicht in Alt-Tab/Taskleiste und blendet
/// sich bei Vollbild-Anwendungen aus.
/// </summary>
public partial class WidgetWindow : Window
{
    private enum Presentation { Expanded, Strip, Edge }

    private readonly WidgetViewModel _vm;
    private readonly AppController _controller;
    private readonly ISettingsService _settings;
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(650) };
    private IntPtr _hwnd;
    private Presentation _presentation = Presentation.Expanded;
    private bool _userCollapsed;
    private bool _hiddenForFullscreen;
    private bool _keyboardMode;
    private bool _acrylicActive;
    private Point _dragStart;
    private AppRowViewModel? _dragRow;
    private bool _suppressRenameClicks;
    private int _appliedOpacity = -1;
    private bool _appliedAcrylicWanted;
    private uint _appliedTint;
    private bool _sizeInitialized;
    private bool _dragArmed;
    private bool _dragging;
    private Point _dragGrab;
    private double _pressLeft, _pressTop;
    private Point _pressScreen;
    private WidgetDock? _dragDock;
    private double? _dragAlong;
    private bool _stripHorizontal;

    public event Action? SettingsRequested;

    public WidgetWindow(WidgetViewModel vm, AppController controller, ISettingsService settings)
    {
        InitializeComponent();
        _vm = vm; _controller = controller; _settings = settings;
        DataContext = vm;
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); if (!IsMouseOver && !IsAnyPopupOpen()) ApplyPresentation(Presentation.Edge); };
        _settings.Changed += _ => Dispatcher.BeginInvoke(ApplySettings);
        _settings.Previewed += _ => Dispatcher.BeginInvoke(PreviewAppearance);
        _controller.FullscreenChanged += OnFullscreenChanged;
        SourceInitialized += OnSourceInitialized;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WidgetViewModel.StatusOk)) UpdateStatusDot();
            if (e.PropertyName == nameof(WidgetViewModel.IsStatusOpen)) StatusChevron.Text = _vm.IsStatusOpen ? "\uE70E" : "\uE70D";
        };
        IsVisibleChanged += (_, _) => { _controller.UiActive = IsVisible && !_hiddenForFullscreen; if (IsVisible) _controller.MarkDirty(); };
        // Browser-Tabs nur lesen, solange die Liste wirklich zu sehen ist
        IsVisibleChanged += (_, _) => UpdateTabReading();
        ExpandedPanel.IsVisibleChanged += (_, _) => UpdateTabReading();
        PreviewMouseLeftButtonDown += Root_PreviewMouseLeftButtonDown;
        // Höhe folgt dem Inhalt: jede Größenänderung eines Bereichs passt das Fenster an.
        foreach (var fe in new FrameworkElement[] { StatusCard, NoticeHost, CardsHost, BottomPanel })
            fe.SizeChanged += (_, _) => QueueHeightUpdate();
    }

    public bool IsWidgetVisible => IsVisible;

    private void UpdateTabReading() => _vm.TabReadingActive = IsVisible && ExpandedPanel.IsVisible && !_hiddenForFullscreen;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        _controller.WidgetHandle = _hwnd;
        SetNoActivate(true);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        ApplySettings();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // Klicks aktivieren das Widget nicht – das Spiel/Programm im Vordergrund behält den Fokus.
        if (msg == WM_MOUSEACTIVATE && !_keyboardMode) { handled = true; return (IntPtr)MA_NOACTIVATE; }
        if (msg is WM_DISPLAYCHANGE or WM_DPICHANGED || (msg == WM_SETTINGCHANGE && (int)wParam == 0x2F)) Dispatcher.BeginInvoke(PositionWindow, DispatcherPriority.Background);
        return IntPtr.Zero;
    }

    private void SetNoActivate(bool on)
    {
        if (_hwnd == IntPtr.Zero) return;
        var ex = (long)GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
        ex |= WS_EX_TOOLWINDOW;
        ex &= ~WS_EX_APPWINDOW;
        ex = on ? ex | WS_EX_NOACTIVATE : ex & ~WS_EX_NOACTIVATE;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)ex);
    }

    // ------------------------------------------------------------ Einstellungen / Darstellung

    public void ApplySettings()
    {
        var w = _settings.Current.Widget;
        Topmost = w.AlwaysOnTop;
        var scale = Math.Clamp(w.ScalePercent, 75, 150) / 100.0;
        RootScale.ScaleX = RootScale.ScaleY = scale;
        UpdateExpandGlyph(w.Dock);
        CollapseButton.Visibility = w.Mode == WidgetDisplayMode.AlwaysExpanded ? Visibility.Collapsed : Visibility.Visible;
        CollapseButton.ToolTip = w.Mode == WidgetDisplayMode.TrayOnly ? "Ausblenden (Infobereich)" : "Einklappen";
        ApplyBackground();
        var target = w.Mode switch
        {
            WidgetDisplayMode.AlwaysExpanded => Presentation.Expanded,
            WidgetDisplayMode.AutoHide => IsMouseOver ? Presentation.Expanded : Presentation.Edge,
            WidgetDisplayMode.Collapsible => _userCollapsed ? Presentation.Strip : Presentation.Expanded,
            _ => Presentation.Expanded,
        };
        ApplyPresentation(target);
    }

    public void PreviewAppearance()
    {
        ApplyBackground(forceAcrylic: false);
        PositionWindow();
    }

    private void ApplyBackground(bool forceAcrylic = false)
    {
        var w = _settings.Current.Widget;
        var wantAcrylic = w.Acrylic && _hwnd != IntPtr.Zero && _presentation != Presentation.Edge;
        var tint = WidgetAppearance.AcrylicTintAbgr(w.OpacityPercent);

        if (wantAcrylic)
        {
            if (forceAcrylic || !_acrylicActive || _appliedTint != tint || !_appliedAcrylicWanted)
                _acrylicActive = EnableAcrylic(_hwnd, tint);
        }
        else if (_hwnd != IntPtr.Zero && (_acrylicActive || forceAcrylic))
        {
            DisableAcrylic(_hwnd);
            _acrylicActive = false;
        }
        _appliedAcrylicWanted = wantAcrylic;
        _appliedTint = tint;

        if (_appliedOpacity != w.OpacityPercent || forceAcrylic)
        {
            var panelAlpha = WidgetAppearance.PanelAlpha(w.OpacityPercent, _acrylicActive);
            var brush = new SolidColorBrush(Color.FromArgb(panelAlpha, 0x1E, 0x1B, 0x26));
            brush.Freeze();
            ExpandedPanel.Background = brush;
            StripPanel.Background = brush;
            _appliedOpacity = w.OpacityPercent;
        }
        // Region nur bei Größenwechsel – nicht bei jedem Transparenz-Tick.
    }

    private void ApplyPresentation(Presentation p)
    {
        _presentation = p;
        ExpandedPanel.Visibility = p == Presentation.Expanded ? Visibility.Visible : Visibility.Collapsed;
        StripPanel.Visibility = p == Presentation.Strip ? Visibility.Visible : Visibility.Collapsed;
        EdgeTrigger.Visibility = p == Presentation.Edge ? Visibility.Visible : Visibility.Collapsed;
        _vm.IsExpanded = p == Presentation.Expanded;
        if (p == Presentation.Edge && _hwnd != IntPtr.Zero) DisableAcrylic(_hwnd);
        else if (_hwnd != IntPtr.Zero && _settings.Current.Widget.Acrylic && !_acrylicActive) ApplyBackground();
        PositionWindow();
    }

    /// <summary>Oben und unten bleibt je dieser Anteil der Arbeitsfläche frei, damit das ausgeklappte Widget nicht den ganzen Monitor füllt.</summary>
    private const double FreeFraction = 0.15;
    private const double MinExpandedHeight = 220;
    private const double EdgeThickness = 4;
    private const double EdgeSpan = 156;
    private const double EdgeMargin = 8;
    private const double DragSlop = 5;
    private bool _heightUpdateQueued;

    /// <summary>Setzt das Widget an den gespeicherten Rand und an die gespeicherte Stelle entlang dieses Rands.</summary>
    public void PositionWindow()
    {
        if (_dragging) return;
        var widget = _settings.Current.Widget;
        LayoutAt(widget.Dock, widget.Along, GetWorkArea(), allowAnimation: true);
    }

    private void LayoutAt(WidgetDock dock, double along, Rect work, bool allowAnimation)
    {
        var widget = _settings.Current.Widget;
        OrientStrip(dock);
        var (width, height) = SizeFor(dock, work);
        var margin = _presentation == Presentation.Edge ? 0 : EdgeMargin;
        var slot = WidgetPlacement.Place(ToWork(work), dock, along, width, height, margin);
        UpdateExpandGlyph(dock);
        var animate = allowAnimation && widget.Animations && _sizeInitialized && _presentation == Presentation.Expanded
                      && (Math.Abs(Width - width) > 0.5 || Math.Abs(Left - slot.Left) > 0.5 || Math.Abs(Top - slot.Top) > 0.5);
        ApplyBounds(width, height, slot.Left, slot.Top, animate);
        _sizeInitialized = true;
    }

    private (double Width, double Height) SizeFor(WidgetDock dock, Rect work)
    {
        var widget = _settings.Current.Widget;
        var scale = RootScale.ScaleX <= 0 ? 1 : RootScale.ScaleX;
        var maxHeight = MaxBandHeight(work);
        return _presentation switch
        {
            Presentation.Expanded => (Math.Clamp(widget.ExpandedWidth, 180, 420) * scale, ExpandedTargetHeight(maxHeight)),
            Presentation.Strip => MeasureStrip(dock, scale, Math.Max(44, WidgetPlacement.IsVertical(dock) ? work.Height : work.Width)),
            _ => WidgetPlacement.IsVertical(dock) ? (EdgeThickness, EdgeSpan * scale) : (EdgeSpan * scale, EdgeThickness),
        };
    }

    private void ApplyBounds(double width, double height, double left, double top, bool animate)
    {
        if (animate)
        {
            AnimateLayout(width, height, left, top);
            return;
        }
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        Width = width;
        Height = height;
        Left = left;
        Top = top;
        UpdateRegion();
    }

    private void UpdateExpandGlyph(WidgetDock dock)
    {
        ExpandGlyph.Text = dock switch
        {
            WidgetDock.Right => "\uE76B",
            WidgetDock.Left => "\uE76C",
            WidgetDock.Top => "\uE70D",
            _ => "\uE70E",
        };
    }

    /// <summary>Senkrechte Leiste links und rechts, waagerechte Leiste oben und unten.</summary>
    private void OrientStrip(WidgetDock dock)
    {
        var horizontal = !WidgetPlacement.IsVertical(dock);
        if (_stripHorizontal == horizontal) return;
        _stripHorizontal = horizontal;
        StripStack.Orientation = horizontal ? Orientation.Horizontal : Orientation.Vertical;
        StripPanel.Padding = horizontal ? new Thickness(10, 0, 10, 0) : new Thickness(0, 10, 0, 10);
        StripPanel.Width = horizontal ? double.NaN : 44;
        StripPanel.Height = horizontal ? 44 : double.NaN;
        StripLogo.Margin = horizontal ? new Thickness(0, 0, 8, 0) : new Thickness(0, 0, 0, 8);
        StripDot.Margin = horizontal ? new Thickness(0, 0, 8, 0) : new Thickness(0, 0, 0, 8);
        StripAdd.Margin = horizontal ? new Thickness(6, 0, 0, 0) : new Thickness(0, 6, 0, 0);
        StripExpand.Margin = horizontal ? new Thickness(2, 0, 0, 0) : new Thickness(0, 2, 0, 0);
        StripChips.ItemsPanel = (ItemsPanelTemplate)FindResource(horizontal ? "HorizontalStripPanel" : "VerticalStripPanel");
    }

    private static double MaxBandHeight(Rect work) => Math.Max(MinExpandedHeight, work.Height * (1 - 2 * FreeFraction));

    /// <summary>Höhe des ausgeklappten Widgets: fester Rahmen (Kopf, Status, Profil, Tasten) plus Karten, begrenzt auf das mittlere Band.</summary>
    private double ExpandedTargetHeight(double maxHeight)
    {
        var scale = RootScale.ScaleY;
        if (!ExpandedPanel.IsLoaded || !ExpandedPanel.IsVisible || ExpandedPanel.ActualHeight <= 0 || CardsScroll.ActualHeight <= 0 && CardsHost.ActualHeight <= 0)
            return Math.Min(maxHeight, 560 * scale); // noch nicht gemessen: Schätzwert, die Korrektur folgt über SizeChanged
        var chrome = ExpandedPanel.ActualHeight - CardsScroll.ActualHeight;
        var content = CardsHost.ActualHeight + CardsHost.Margin.Top + CardsHost.Margin.Bottom;
        var wanted = (chrome + content) * scale;
        return Math.Clamp(wanted, Math.Min(MinExpandedHeight, maxHeight), maxHeight);
    }

    private void QueueHeightUpdate()
    {
        if (_heightUpdateQueued || _dragging || _presentation != Presentation.Expanded) return;
        _heightUpdateQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _heightUpdateQueued = false;
            if (_dragging || _presentation != Presentation.Expanded || _hwnd == IntPtr.Zero || !IsVisible) return;
            var work = GetWorkArea();
            var widget = _settings.Current.Widget;
            var height = ExpandedTargetHeight(MaxBandHeight(work));
            var slot = WidgetPlacement.Place(ToWork(work), widget.Dock, widget.Along, Width, height, EdgeMargin);
            if (Math.Abs(Height - height) < 0.75 && Math.Abs(Top - slot.Top) < 0.75 && Math.Abs(Left - slot.Left) < 0.75) return;
            BeginAnimation(HeightProperty, null);
            BeginAnimation(TopProperty, null);
            BeginAnimation(LeftProperty, null);
            Height = height;
            Top = slot.Top;
            Left = slot.Left;
            UpdateRegion();
        }, DispatcherPriority.Background);
    }

    private void AnimateLayout(double width, double height, double left, double top)
    {
        void Run(DependencyProperty dp, double to, Action? done = null)
        {
            var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            };
            anim.Completed += (_, _) => { SetValue(dp, to); done?.Invoke(); };
            BeginAnimation(dp, anim);
        }
        Run(WidthProperty, width);
        Run(HeightProperty, height);
        Run(LeftProperty, left);
        Run(TopProperty, top, UpdateRegion);
    }

    private (double Width, double Height) MeasureStrip(WidgetDock dock, double scale, double maxAlong)
    {
        OrientStrip(dock);
        StripPanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var horizontal = !WidgetPlacement.IsVertical(dock);
        if (horizontal)
        {
            var width = Math.Min(Math.Max(120, StripPanel.DesiredSize.Width * scale + 4), maxAlong);
            return (width, 44 * scale);
        }
        var height = Math.Min(Math.Max(160, StripPanel.DesiredSize.Height * scale + 4), maxAlong);
        return (44 * scale, height);
    }

    private static WorkRect ToWork(Rect work) => new(work.Left, work.Top, work.Right, work.Bottom);

    /// <summary>Arbeitsbereich des Monitors, auf dem das Widget liegt (bzw. unter dem Zeiger) – in WPF-Einheiten.</summary>
    private Rect GetWorkArea(POINT? atPhysical = null)
    {
        try
        {
            IntPtr mon;
            if (atPhysical is POINT p)
                mon = MonitorFromPoint(p, 2 /* NEAREST */);
            else if (_firstPlacement)
            {
                mon = MonitorFromPoint(new POINT(), 1);
                _firstPlacement = false;
            }
            else
                mon = _hwnd != IntPtr.Zero ? MonitorFromWindow(_hwnd, 1 /* PRIMARY */) : MonitorFromPoint(new POINT(), 1);
            var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(mon, ref mi))
            {
                GetDpiForMonitor(mon, 0, out var dx, out var dy);
                var sx = dx == 0 ? 1 : dx / 96.0; var sy = dy == 0 ? 1 : dy / 96.0;
                return new Rect(mi.rcWork.Left / sx, mi.rcWork.Top / sy, (mi.rcWork.Right - mi.rcWork.Left) / sx, (mi.rcWork.Bottom - mi.rcWork.Top) / sy);
            }
        }
        catch { }
        return SystemParameters.WorkArea;
    }
    private bool _firstPlacement = true;

    /// <summary>Abgerundete Fensterregion, damit die Acryl-Unschärfe nicht über die Ecken hinausragt.</summary>
    private void UpdateRegion()
    {
        if (_hwnd == IntPtr.Zero) return;
        try
        {
            var dpi = GetDpiForWindow(_hwnd) / 96.0;
            if (dpi <= 0) dpi = 1;
            var w = (int)Math.Ceiling(Width * dpi); var h = (int)Math.Ceiling(Height * dpi);
            var r = (int)Math.Round(24 * dpi * RootScale.ScaleX);
            var rgn = _acrylicActive && _presentation != Presentation.Edge ? CreateRoundRectRgn(0, 0, w + 1, h + 1, r, r) : IntPtr.Zero;
            SetWindowRgn(_hwnd, rgn, true); // Region gehört danach dem System
        }
        catch { }
    }

    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int l, int t, int r, int b, int w, int h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool redraw);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ReleaseCapture();

    private void UpdateStatusDot()
    {
        var b = (Brush)FindResource(_vm.StatusOk ? "GreenBrush" : "DangerBrush");
        StatusDot.Fill = b; StripDot.Fill = b;
    }

    // ------------------------------------------------------------ Vollbild

    private void OnFullscreenChanged(bool fullscreen)
    {
        if (_settings.Current.Widget.Fullscreen != FullscreenBehavior.AutoHide) return;
        if (fullscreen && IsVisible) { _hiddenForFullscreen = true; Hide(); }
        else if (!fullscreen && _hiddenForFullscreen) { _hiddenForFullscreen = false; if (_settings.Current.Widget.Mode != WidgetDisplayMode.TrayOnly || _trayShown) ShowWidget(); }
        _controller.UiActive = IsVisible && !_hiddenForFullscreen;
    }

    private bool _trayShown;

    /// <summary>Zeigt das Widget ohne es zu aktivieren.</summary>
    public void ShowWidget()
    {
        if (_controller.IsFullscreen && _settings.Current.Widget.Fullscreen == FullscreenBehavior.AutoHide) { _hiddenForFullscreen = true; return; }
        if (!IsVisible) Show();
        PositionWindow();
        _controller.UiActive = true;
    }

    /// <summary>Klick auf das Tray-Symbol.</summary>
    public void ToggleFromTray()
    {
        var mode = _settings.Current.Widget.Mode;
        if (mode == WidgetDisplayMode.TrayOnly)
        {
            if (IsVisible) { _trayShown = false; Hide(); }
            else { _trayShown = true; ShowWidget(); ApplyPresentation(Presentation.Expanded); }
            return;
        }
        if (!IsVisible) { ShowWidget(); return; }
        if (_presentation != Presentation.Expanded) { _userCollapsed = false; ApplyPresentation(Presentation.Expanded); }
        else if (mode == WidgetDisplayMode.Collapsible) { _userCollapsed = true; ApplyPresentation(Presentation.Strip); }
    }

    private bool IsAnyPopupOpen() => _vm.IsHistoryOpen || ProfileCombo.IsDropDownOpen || _menuOpen || _keyboardMode || DragActive;
    private bool _menuOpen;
    private bool DragActive => _dragRow is not null;

    // ------------------------------------------------------------ Kopf / Ein- und Ausklappen

    private void Settings_Click(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        var mode = _settings.Current.Widget.Mode;
        if (mode == WidgetDisplayMode.TrayOnly) { _trayShown = false; Hide(); return; }
        if (mode == WidgetDisplayMode.AutoHide) { ApplyPresentation(Presentation.Edge); return; }
        _userCollapsed = true;
        ApplyPresentation(Presentation.Strip);
    }

    private void Expand_Click(object sender, RoutedEventArgs e)
    {
        _userCollapsed = false;
        ApplyPresentation(Presentation.Expanded);
    }

    private void Expand_Click(object sender, MouseButtonEventArgs e) => Expand_Click(sender, (RoutedEventArgs)e);

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2 && _settings.Current.Widget.Mode == WidgetDisplayMode.Collapsible)
        {
            EndDrag(commit: false);
            Collapse_Click(sender, e);
            return;
        }
        if (IsInteractiveControl(e.OriginalSource as DependencyObject)) return;
        ArmDrag(e);
    }

    private void Strip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveControl(e.OriginalSource as DependencyObject)) return;
        ArmDrag(e);
    }

    private void Edge_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => ArmDrag(e);

    private void ArmDrag(MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left) return;
        _dragArmed = true;
        _dragging = false;
        _dragDock = null;
        _dragAlong = null;
        _dragGrab = e.GetPosition(this);
        _pressLeft = Left;
        _pressTop = Top;
        try { _pressScreen = PointToScreen(_dragGrab); }
        catch { _pressScreen = new Point(_pressLeft + _dragGrab.X, _pressTop + _dragGrab.Y); }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        if (!_dragArmed) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndDrag(commit: _dragging);
            return;
        }
        Point screen;
        try { screen = PointToScreen(e.GetPosition(this)); }
        catch { return; }
        var dpi = DpiScale();
        var dx = (screen.X - _pressScreen.X) / dpi;
        var dy = (screen.Y - _pressScreen.Y) / dpi;
        if (!_dragging)
        {
            if (dx * dx + dy * dy < DragSlop * DragSlop) return;
            _dragging = true;
            _hideTimer.Stop();
            FreezeLayout();
            if (!CaptureMouse() && _hwnd != IntPtr.Zero) SetCapture(_hwnd);
            Cursor = Cursors.SizeAll;
        }

        var cursorX = _pressLeft + _dragGrab.X + dx;
        var cursorY = _pressTop + _dragGrab.Y + dy;
        GetCursorPos(out var physical);
        var work = GetWorkArea(physical);
        var current = _dragDock ?? _settings.Current.Widget.Dock;
        var grabX = Math.Clamp(_dragGrab.X, 0, Math.Max(0, Width));
        var grabY = Math.Clamp(_dragGrab.Y, 0, Math.Max(0, Height));
        var desiredLeft = cursorX - grabX;
        var desiredTop = cursorY - grabY;
        // Seite nur am Zeiger festmachen. Die Widget-Größe dreht sich mit der Kante,
        // und ein Rechteck in der Ecke läge abwechselnd an beiden Rändern.
        var edge = WidgetPlacement.NearestEdge(ToWork(work), cursorX, cursorY, current);
        var (width, height) = SizeFor(edge, work);
        if (Math.Abs(Width - width) > 0.5 || Math.Abs(Height - height) > 0.5)
        {
            Width = width;
            Height = height;
            grabX = Math.Clamp(_dragGrab.X, 0, Math.Max(0, width));
            grabY = Math.Clamp(_dragGrab.Y, 0, Math.Max(0, height));
            desiredLeft = cursorX - grabX;
            desiredTop = cursorY - grabY;
        }
        var along = WidgetPlacement.AlongFromCenter(ToWork(work), edge, desiredLeft + width / 2, desiredTop + height / 2);
        var margin = _presentation == Presentation.Edge ? 0 : EdgeMargin;
        var slot = WidgetPlacement.Place(ToWork(work), edge, along, width, height, margin);
        _dragDock = edge;
        _dragAlong = along;
        UpdateExpandGlyph(edge);
        ApplyBounds(width, height, slot.Left, slot.Top, animate: false);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        if (!_dragArmed) return;
        var moved = _dragging;
        EndDrag(commit: moved);
        if (moved) e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging) EndDrag(commit: true);
    }

    private void EndDrag(bool commit)
    {
        if (!_dragArmed && !_dragging) return;
        var dock = _dragDock;
        var along = _dragAlong;
        var moved = _dragging;
        _dragArmed = false;
        _dragging = false;
        _dragDock = null;
        _dragAlong = null;
        Cursor = null;
        if (moved)
        {
            if (IsMouseCaptured) ReleaseMouseCapture();
            ReleaseCapture();
        }
        if (!commit || !moved || dock is not WidgetDock edge || along is not double offset) return;
        _settings.Update(s =>
        {
            s.Widget.Dock = edge;
            s.Widget.Along = offset;
        });
    }

    private void FreezeLayout()
    {
        var left = Left;
        var top = Top;
        var width = Width;
        var height = Height;
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        BeginAnimation(WidthProperty, null);
        BeginAnimation(HeightProperty, null);
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    private double DpiScale()
    {
        if (_hwnd == IntPtr.Zero) return 1;
        var dpi = GetDpiForWindow(_hwnd) / 96.0;
        return dpi <= 0 ? 1 : dpi;
    }

    private static bool IsInteractiveControl(DependencyObject? source)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase or TextBoxBase or Selector) return true;
        return false;
    }

    private void Status_MouseLeftButtonUp(object sender, MouseButtonEventArgs e) => _vm.ToggleStatusCommand.Execute(null);

    private void Panel_MouseEnter(object sender, MouseEventArgs e) => _hideTimer.Stop();

    private void Panel_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_dragging || _dragArmed) return;
        if (_settings.Current.Widget.Mode == WidgetDisplayMode.AutoHide && _presentation == Presentation.Expanded) _hideTimer.Start();
    }

    private void Edge_MouseEnter(object sender, MouseEventArgs e)
    {
        if (_dragging || _dragArmed) return;
        if (_settings.Current.Widget.Mode == WidgetDisplayMode.AutoHide) ApplyPresentation(Presentation.Expanded);
    }


    /// <summary>
    /// WS_EX_NOACTIVATE: LostFocus feuert oft nicht. Ein Klick außerhalb des Umbenennen-Feldes übernimmt den Namen.
    /// </summary>
    private void Root_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_suppressRenameClicks) return;
        if (e.OriginalSource is DependencyObject d && FindParent<TextBox>(d, tb => tb.Name is "RenameBox" or "TabRenameBox") is not null) return;
        foreach (var c in _vm.Cards.Where(c => c.IsEditing).ToList())
            _vm.CommitRenameCommand.Execute(c);
        CommitTabEdits();
    }

    // ------------------------------------------------------------ Karten

    private static T? Ctx<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    private void CardHeader_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_suppressRenameClicks) return;
        if (Ctx<DesktopCardViewModel>(sender) is not { } card) return;
        var src = e.OriginalSource as DependencyObject;
        var onBox = src is not null && FindParent<TextBox>(src) is not null;
        var onButton = src is not null && FindParent<Button>(src) is not null;
        var onName = src is not null && FindParent<TextBlock>(src, tb => tb.Name == "NameLabel") is not null;
        var action = onName
            ? DesktopCardInput.OnNameClick(card.IsEditing, isDoubleClick: false, onBox, onButton)
            : DesktopCardInput.OnHeaderChromeClick(card.IsEditing, onBox, onButton);
        if (action == DesktopCardInput.HeaderAction.None) return;
        if (action == DesktopCardInput.HeaderAction.CommitRename)
        {
            _vm.CommitRenameCommand.Execute(card);
            e.Handled = true;
            return;
        }
        if (action == DesktopCardInput.HeaderAction.Switch)
        {
            // Sofort wechseln (keine Doppelklick-Wartezeit mehr); auf der aktiven Karte bleibt der Name-Klick frei für den Doppelklick.
            if (!onName || DesktopCardInput.NameClickSwitchesImmediately(card.IsActive)) _vm.SwitchDesktopCommand.Execute(card);
            e.Handled = true;
        }
    }

    protected override void OnPreviewMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDoubleClick(e);
        if (e.OriginalSource is not DependencyObject d) return;
        if (FindParent<Border>(d, b => b.Name == "TabRow") is { DataContext: TabRowViewModel tab })
        {
            if (!tab.IsEditing && FindParent<TextBox>(d) is null) { BeginTabRename(tab); e.Handled = true; }
            return;
        }
        if (FindParent<Grid>(d, g => g.Name == "CardHeader") is not { DataContext: DesktopCardViewModel card }) return;
        var onButton = FindParent<Button>(d) is not null;
        var onBox = FindParent<TextBox>(d) is not null;
        var action = DesktopCardInput.OnNameClick(card.IsEditing, isDoubleClick: true, onBox, onButton);
        if (action != DesktopCardInput.HeaderAction.BeginRename) return;
        BeginRenameLikeContextMenu(card);
        e.Handled = true;
    }

    /// <summary>Gleicher Fokus-Pfad wie das Kontextmenü „Umbenennen“: Fenster kurz aktivieren, dann Tastaturfokus und alles auswählen.</summary>
    private void BeginRenameLikeContextMenu(DesktopCardViewModel card)
    {
        _suppressRenameClicks = true;
        _vm.BeginRenameCommand.Execute(card);
        Dispatcher.BeginInvoke(() =>
        {
            try { FocusRenameBox(); }
            finally { _suppressRenameClicks = false; }
        }, DispatcherPriority.Input);
    }

    /// <summary>Tab umbenennen: gleicher Ablauf wie bei Desktops (Tastaturmodus, Text komplett ausgewählt).</summary>
    private void BeginTabRename(TabRowViewModel tab)
    {
        _suppressRenameClicks = true;
        _vm.BeginTabRenameCommand.Execute(tab);
        Dispatcher.BeginInvoke(() =>
        {
            try { FocusRenameBox("TabRenameBox"); }
            finally { _suppressRenameClicks = false; }
        }, DispatcherPriority.Input);
    }

    private void FocusRenameBox(string name = "RenameBox")
    {
        EnterKeyboardMode();
        TextBox? box = null;
        foreach (var tb in FindRenameBoxes(this))
            if (tb.IsVisible && tb.Name == name) { box = tb; break; }
        if (box is null) return;
        box.Focusable = true;
        box.Focus();
        Keyboard.Focus(box);
        box.SelectAll();
    }

    static IEnumerable<TextBox> FindRenameBoxes(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBox tb) yield return tb;
            foreach (var x in FindRenameBoxes(child)) yield return x;
        }
    }

    private void StripChip_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (Ctx<DesktopCardViewModel>(sender) is { } card) _vm.SwitchDesktopCommand.Execute(card);
    }

    private void Card_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not DesktopCardViewModel card || fe.ContextMenu is not { } menu) return;
        if (e.OriginalSource is DependencyObject d && FindParent<Border>(d, b => b.Name is "Row" or "SubRow" or "TabRow") is not null) { e.Handled = true; return; } // Zeilen haben eigenes Menü
        menu.Items.Clear();
        menu.Items.Add(Item("Zu diesem Desktop wechseln", "\uE8A7", () => _vm.SwitchDesktopCommand.Execute(card)));
        menu.Items.Add(Item("Umbenennen", "\uE70F", () => _vm.BeginRenameCommand.Execute(card), _vm.CanManageDesktops));
        menu.Items.Add(Item(card.IsExpanded ? "Einklappen" : "Ausklappen", card.IsExpanded ? "\uE70E" : "\uE70D", () => _vm.ToggleCardCommand.Execute(card)));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Programm zuordnen …", "\uE710", () => _vm.AddAppCommand.Execute(card)));
        menu.Items.Add(Item("Fensteranordnung wiederherstellen", "\uE8A5", () => _vm.RestoreArrangementCommand.Execute(card), card.HasArrangement));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Neuer Desktop", "\uE710", () => _vm.AddDesktopCommand.Execute(null), _vm.CanManageDesktops));
        menu.Items.Add(Item("Desktop duplizieren", "\uE8C8", () => _vm.DuplicateDesktopCommand.Execute(card), _vm.CanManageDesktops));
        menu.Items.Add(Item("Desktop schließen …", "\uE74D", () => _vm.DeleteDesktopCommand.Execute(card), _vm.CanManageDesktops && _vm.Cards.Count > 1));
        HookMenu(menu);
    }

    private void Row_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.DataContext is not AppRowViewModel row || fe.ContextMenu is not { } menu) return;
        menu.Items.Clear();
        if (!row.IsRunning)
            menu.Items.Add(Item("Starten", "\uE768", () => _vm.ActivateAppCommand.Execute(row)));
        if (row.Windows.Count > 1)
        {
            var wins = new MenuItem { Header = "Fenster", Icon = Glyph("\uE737") };
            foreach (var w in row.Windows)
            {
                var win = w;
                wins.Items.Add(Item(string.IsNullOrWhiteSpace(w.Title) ? "(ohne Titel)" : Trim(w.Title, 48), null, () => _vm.ActivateWindowCommand.Execute(win)));
            }
            menu.Items.Add(wins);
        }
        menu.Items.Add(Item("Umbenennen …", "\uE70F", () => Dispatcher.BeginInvoke(() => _vm.RenameApp(row), DispatcherPriority.ApplicationIdle)));
        if (row.HasCustomName)
            menu.Items.Add(Item("Ursprünglichen Namen wiederherstellen", "\uE7A7", () => _vm.ResetAppName(row)));
        var move = new MenuItem { Header = "Verschieben nach", Icon = Glyph("\uE8DE"), IsEnabled = _vm.CanManageDesktops };
        foreach (var c in _vm.Cards)
        {
            var target = c;
            move.Items.Add(Item($"{c.Number}  {c.DisplayName}", c.Id == row.DesktopId ? "\uE73E" : null, () => _ = _vm.MoveAppAsync(row, target), c.Id != row.DesktopId));
        }
        move.Items.Add(new Separator());
        move.Items.Add(Item("Neuer Desktop", "\uE710", () => _ = _vm.CreateDesktopAndMoveAsync(row)));
        menu.Items.Add(move);
        menu.Items.Add(Item("Auf allen Desktops anzeigen", "\uE718", () => _vm.PinAppCommand.Execute(row), _vm.CanManageDesktops));
        menu.Items.Add(Item("Minimieren", "\uE921", () => _vm.MinimizeAppCommand.Execute(row)));
        menu.Items.Add(new Separator());
        if (row.IsPinnedEntry)
            menu.Items.Add(Item("Desktop-Zuordnung entfernen", "\uE738", () => _vm.RemovePinnedAppCommand.Execute(row)));
        if (row.IsRunning)
            menu.Items.Add(Item("Beenden", "\uE711", () => _vm.CloseAppCommand.Execute(row)));
        HookMenu(menu);
    }

    private void SubRow_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.ContextMenu is not { } menu) { e.Handled = true; return; }
        menu.Items.Clear();
        if (fe.DataContext is TabRowViewModel tab)
        {
            menu.Items.Add(Item("Tab anzeigen", "\uE8A7", () => _vm.ActivateTabCommand.Execute(tab)));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Umbenennen …", "\uE70F", () => Dispatcher.BeginInvoke(() => _vm.RenameTab(tab), DispatcherPriority.ApplicationIdle)));
            menu.Items.Add(Item("Ursprünglichen Namen wiederherstellen", "\uE7A7", () => _vm.ResetTabAliasCommand.Execute(tab), tab.HasAlias));
        }
        else if (fe.DataContext is WindowItemViewModel win)
        {
            if (!win.HasTabs) { e.Handled = true; return; } // ein Klick holt das Fenster ohnehin nach vorn
            menu.Items.Add(Item(win.IsTabsExpanded ? "Tabs einklappen" : "Tabs anzeigen", win.IsTabsExpanded ? "\uE70E" : "\uE70D", () => _vm.ToggleWindowTabsCommand.Execute(win)));
        }
        else { e.Handled = true; return; }
        HookMenu(menu);
    }

    private void HookMenu(ContextMenu menu)
    {
        _menuOpen = true;
        menu.Closed -= Menu_Closed;
        menu.Closed += Menu_Closed;
    }

    private void Menu_Closed(object sender, RoutedEventArgs e) => _menuOpen = false;

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    private static TextBlock Glyph(string g) => new() { Text = g, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = 12 };

    private static MenuItem Item(string header, string? glyph, Action action, bool enabled = true)
    {
        var mi = new MenuItem { Header = header, IsEnabled = enabled };
        if (glyph is not null) mi.Icon = Glyph(glyph);
        mi.Click += (_, _) => action();
        return mi;
    }

    // ------------------------------------------------------------ Zeilen: Klick und Drag & Drop

    private void Row_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject src && FindParent<Button>(src) is not null)
        {
            _pressedRow = null;
            return;
        }
        _dragStart = e.GetPosition(this);
        _pressedRow = Ctx<AppRowViewModel>(sender);
    }
    private AppRowViewModel? _pressedRow;

    private void Row_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressedRow is null || !_vm.CanManageDesktops) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragRow = _pressedRow;
        _pressedRow = null;
        try { DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(typeof(AppRowViewModel), _dragRow), DragDropEffects.Move); }
        finally
        {
            _dragRow = null;
            foreach (var c in _vm.Cards) c.IsDropTarget = false;
        }
    }

    private void Row_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedRow is null || !ReferenceEquals(_pressedRow, Ctx<AppRowViewModel>(sender))) return;
        var row = _pressedRow;
        _pressedRow = null;
        var onToggle = e.OriginalSource is DependencyObject d && IsToggleChrome(d);
        switch (AppRowInput.OnAppRowClick(row.WindowCount, onToggleChrome: onToggle, tabCount: row.TabCount))
        {
            case AppRowInput.RowAction.ToggleWindows:
                _vm.ToggleAppWindows(row);
                break;
            case AppRowInput.RowAction.ActivateApp:
                _vm.ActivateAppCommand.Execute(row);
                break;
        }
        e.Handled = true;
    }

    private void WindowSubRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _pressedRow = null;
        e.Handled = true;
        if (Ctx<WindowItemViewModel>(sender) is not { } win) return;
        var onToggle = e.OriginalSource is DependencyObject d && IsToggleChrome(d);
        if (AppRowInput.OnWindowRowClick(win.Tabs.Count, onToggle) == AppRowInput.WindowRowAction.ToggleTabs) _vm.ToggleWindowTabsCommand.Execute(win);
        else _vm.ActivateWindowCommand.Execute(win);
    }

    private void TabRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _pressedRow = null;
        e.Handled = true;
        if (_suppressRenameClicks) return;
        if (Ctx<TabRowViewModel>(sender) is not { } tab) return;
        if (tab.IsEditing || (e.OriginalSource is DependencyObject d && FindParent<TextBox>(d) is not null)) return;
        if (e.ClickCount > 1) return; // Doppelklick = umbenennen
        _vm.ActivateTabCommand.Execute(tab);
    }

    private void TabRenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (tb.IsVisible)
            Dispatcher.BeginInvoke(() => { if (tb.IsVisible) FocusRenameBox("TabRenameBox"); }, DispatcherPriority.Input);
        else LeaveKeyboardModeIfIdle();
    }

    private void TabRenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (Ctx<TabRowViewModel>(sender) is not { } tab) return;
        if (e.Key == Key.Enter) { _vm.CommitTabRenameCommand.Execute(tab); e.Handled = true; }
        else if (e.Key == Key.Escape) { _vm.CancelTabRenameCommand.Execute(tab); e.Handled = true; }
    }

    private void TabRenameBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Ctx<TabRowViewModel>(sender) is { IsEditing: true } tab) _vm.CommitTabRenameCommand.Execute(tab);
    }

    private void CommitTabEdits()
    {
        if (!_vm.IsEditingAnyTab) return;
        foreach (var t in _vm.Cards.SelectMany(c => c.Apps).SelectMany(a => a.WindowItems).SelectMany(w => w.Tabs).Where(t => t.IsEditing).ToList())
            _vm.CommitTabRenameCommand.Execute(t);
    }

    private void LeaveKeyboardModeIfIdle()
    {
        if (!_vm.Cards.Any(c => c.IsEditing) && !_vm.IsEditingAnyTab) LeaveKeyboardMode();
    }

    private static AppRowViewModel? Dragged(DragEventArgs e) => e.Data.GetDataPresent(typeof(AppRowViewModel)) ? e.Data.GetData(typeof(AppRowViewModel)) as AppRowViewModel : null;

    private void Card_DragEnter(object sender, DragEventArgs e) => Card_DragOver(sender, e);

    private void Card_DragOver(object sender, DragEventArgs e)
    {
        var row = Dragged(e);
        var card = Ctx<DesktopCardViewModel>(sender);
        var files = HasAppFiles(e);
        var ok = card is not null && ((row is not null && row.DesktopId != card.Id) || files);
        e.Effects = files ? DragDropEffects.Copy : ok ? DragDropEffects.Move : DragDropEffects.None;
        if (card is not null) card.IsDropTarget = ok;
        e.Handled = true;
    }

    private void Card_DragLeave(object sender, DragEventArgs e)
    {
        if (Ctx<DesktopCardViewModel>(sender) is { } card) card.IsDropTarget = false;
    }

    private async void Card_Drop(object sender, DragEventArgs e)
    {
        var row = Dragged(e);
        var card = Ctx<DesktopCardViewModel>(sender);
        if (card is not null) card.IsDropTarget = false;
        if (card is null) return;
        e.Handled = true;
        if (TryGetDroppedApps(e) is { Count: > 0 } apps)
        {
            foreach (var app in apps) _vm.PinEntry(app, card);
            return;
        }
        if (row is null) return;
        await _vm.MoveAppAsync(row, card);
    }

    private static bool HasAppFiles(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f && f.Length > 0;

    private List<DeskRecall.Core.Apps.InstalledAppEntry> TryGetDroppedApps(DragEventArgs e)
    {
        var list = new List<DeskRecall.Core.Apps.InstalledAppEntry>();
        if (!HasAppFiles(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return list;
        foreach (var path in files)
        {
            var entry = _vm.ResolveDropped(path);
            if (entry is not null) list.Add(entry);
        }
        return list;
    }


    // ------------------------------------------------------------ Umbenennen (braucht kurzzeitig Tastatur)

    private void RenameBox_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not TextBox tb) return;
        if (tb.IsVisible)
            Dispatcher.BeginInvoke(() => { if (tb.IsVisible) FocusRenameBox(); }, DispatcherPriority.Input);
        else LeaveKeyboardModeIfIdle();
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (Ctx<DesktopCardViewModel>(sender) is not { } card) return;
        if (e.Key == Key.Enter) { _vm.CommitRenameCommand.Execute(card); e.Handled = true; }
        else if (e.Key == Key.Escape) { _vm.CancelRenameCommand.Execute(card); e.Handled = true; }
    }

    private void RenameBox_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Ctx<DesktopCardViewModel>(sender) is { IsEditing: true } card) _vm.CommitRenameCommand.Execute(card);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        foreach (var c in _vm.Cards.Where(c => c.IsEditing).ToList()) _vm.CommitRenameCommand.Execute(c);
        CommitTabEdits();
    }

    private IntPtr _previousForeground;

    private void EnterKeyboardMode()
    {
        if (_keyboardMode) return;
        _keyboardMode = true;
        _previousForeground = GetForegroundWindow();
        SetNoActivate(false);
        Activate();
    }

    private void LeaveKeyboardMode()
    {
        if (!_keyboardMode) return;
        _keyboardMode = false;
        SetNoActivate(true);
        // Fokus an das vorherige Programm zurückgeben
        if (_previousForeground != IntPtr.Zero && _previousForeground != _hwnd) SetForegroundWindow(_previousForeground);
        _previousForeground = IntPtr.Zero;
    }

    private static bool IsToggleChrome(DependencyObject? d)
    {
        while (d is not null)
        {
            if (d is FrameworkElement fe && AppRowInput.IsToggleChromeName(fe.Name)) return true;
            if (d is FrameworkElement { Name: "Row" or "SubRow" }) return false;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static T? FindParent<T>(DependencyObject? d, Func<T, bool>? predicate = null) where T : DependencyObject
    {
        while (d is not null)
        {
            if (d is T t && (predicate is null || predicate(t))) return t;
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return null;
    }
}
