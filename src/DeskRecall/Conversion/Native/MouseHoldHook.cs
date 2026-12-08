using System.Runtime.InteropServices;
using System.Windows.Threading;
using DeskRecall.Conversion.Ui;
using DeskRecall.Conversion;

namespace DeskRecall.Conversion.Ui.Native;

/// <summary>
/// Beobachtet die linke Maustaste auf einem eigenen Hook-Thread, damit Windows den Hook nie
/// wegen einer blockierten Oberfläche entfernt (Timeout bei Low-Level-Hooks).
/// Ein kurzer Klick oder ein Ziehen vor Ablauf der Haltezeit bleibt unangetastet.
/// Die Ereignisse <see cref="HoldReached"/> kommen auf einem Threadpool-Thread,
/// <see cref="EscapePressed"/> und <see cref="ClickOutside"/> auf dem UI-Thread.
/// </summary>
internal sealed class MouseHoldHook : IDisposable
{
    const uint LLMHF_INJECTED = 0x01;
    const uint WM_QUIT = 0x0012;
    const uint WM_REHOOK = 0x8001;
    System.Threading.Timer? _rehookTimer;

    readonly Dispatcher _dispatcher;
    readonly NativeMethods.HookProc _mouseProc;
    readonly NativeMethods.HookProc _keyProc;
    readonly object _gate = new();
    readonly ManualResetEventSlim _started = new(false);
    Thread? _thread;
    uint _threadId;
    IntPtr _mouseHook;
    IntPtr _keyHook;
    Timer? _timer;
    volatile bool _leftDown;
    bool _armed;
    volatile bool _swallowNextUp;
    long _swallowUntilTicks;
    int _downX, _downY;
    volatile bool _paused;
    volatile bool _menuOpen;
    int _holdMs = LayoutMetrics.DefaultHoldMilliseconds;

    public bool Paused { get => _paused; set => _paused = value; }
    public int HoldMilliseconds { get => _holdMs; set => _holdMs = Math.Clamp(value, LayoutMetrics.MinHoldMilliseconds, LayoutMetrics.MaxHoldMilliseconds); }
    public bool MenuOpen => _menuOpen;
    public bool IsRunning => _mouseHook != IntPtr.Zero;
    public Func<int, int, bool>? IsPointOnMenu { get; set; }

    public event Action<int, int>? HoldReached;
    public event Action? EscapePressed;
    public event Action? ClickOutside;
    public event Action<int, int>? MenuClick;

    public int DragThresholdX { get; }
    public int DragThresholdY { get; }

    public MouseHoldHook() : this(Dispatcher.CurrentDispatcher) { }

    public MouseHoldHook(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _mouseProc = MouseProc;
        _keyProc = KeyProc;
        int cx, cy;
        try
        {
            cx = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXDRAG);
            cy = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYDRAG);
        }
        catch
        {
            cx = LayoutMetrics.DragThresholdFallback;
            cy = LayoutMetrics.DragThresholdFallback;
        }
        DragThresholdX = Math.Max(LayoutMetrics.DragThresholdFallback, cx > 0 ? cx : LayoutMetrics.DragThresholdFallback);
        DragThresholdY = Math.Max(LayoutMetrics.DragThresholdFallback, cy > 0 ? cy : LayoutMetrics.DragThresholdFallback);
    }

    public MouseHoldHook Start()
    {
        if (_thread is not null) return this;
        _thread = new Thread(HookThreadMain) { IsBackground = true, Name = "DeskControl-Umwandeln-Hook" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Priority = ThreadPriority.Highest;
        _thread.Start();
        _started.Wait(3000);
        if (_mouseHook == IntPtr.Zero)
            Log.Error("Maus-Hook konnte nicht gesetzt werden (SetWindowsHookEx).");
        else
            Log.Info("Maus-Hook aktiv.");
        // Windows entfernt langsame Low-Level-Hooks still. Deshalb regelmäßig neu setzen.
        _rehookTimer = new System.Threading.Timer(_ =>
        {
            if (_threadId != 0 && !_menuOpen && !_leftDown)
                NativeMethods.PostThreadMessage(_threadId, WM_REHOOK, UIntPtr.Zero, IntPtr.Zero);
        }, null, 15_000, 15_000);
        return this;
    }

    void HookThreadMain()
    {
        try
        {
            _threadId = NativeMethods.GetCurrentThreadId();
            var module = NativeMethods.GetModuleHandle(null);
            _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, module, 0);
            _keyHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, module, 0);
        }
        catch (Exception ex)
        {
            Log.Error("Hook-Thread konnte nicht starten.", ex);
        }
        finally
        {
            _started.Set();
        }
        if (_mouseHook == IntPtr.Zero) return;

        while (NativeMethods.GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            if (msg.Message == WM_REHOOK) { Reinstall(); continue; }
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessage(ref msg);
        }

        if (_mouseHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_mouseHook);
        if (_keyHook != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(_keyHook);
        _mouseHook = _keyHook = IntPtr.Zero;
    }

    void Reinstall()
    {
        try
        {
            var module = NativeMethods.GetModuleHandle(null);
            var m = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, module, 0);
            var k = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyProc, module, 0);
            if (m == IntPtr.Zero || k == IntPtr.Zero)
            {
                if (m != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(m);
                if (k != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(k);
                return;
            }
            var om = _mouseHook; var ok = _keyHook;
            _mouseHook = m; _keyHook = k;
            if (om != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(om);
            if (ok != IntPtr.Zero) NativeMethods.UnhookWindowsHookEx(ok);
        }
        catch (Exception ex) { Log.Error("Hook-Erneuerung fehlgeschlagen.", ex); }
    }

    IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0)
            {
                var msg = (int)wParam;
                var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                var injected = (data.Flags & LLMHF_INJECTED) != 0;
                var x = data.Pt.X;
                var y = data.Pt.Y;

                if (!injected)
                {
                    if (msg == NativeMethods.WM_LBUTTONDOWN) _leftDown = true;
                    else if (msg == NativeMethods.WM_LBUTTONUP) _leftDown = false;
                }

                if (_swallowNextUp && !injected && msg == NativeMethods.WM_LBUTTONUP)
                {
                    _swallowNextUp = false;
                    // Nur das Loslassen kurz nach dem Öffnen verschlucken; ein späterer Klick im Menü muss ankommen.
                    if (Environment.TickCount64 <= Interlocked.Read(ref _swallowUntilTicks))
                        return (IntPtr)1;
                }
                if (_swallowNextUp && !injected && msg == NativeMethods.WM_LBUTTONDOWN)
                    _swallowNextUp = false; // neuer Klick: das Loslassen vom Halten ist längst vorbei

                if (_menuOpen)
                {
                    if (!injected && (msg == NativeMethods.WM_LBUTTONDOWN || msg == NativeMethods.WM_RBUTTONDOWN))
                    {
                        var isRight = msg == NativeMethods.WM_RBUTTONDOWN;
                        _dispatcher.BeginInvoke(() =>
                        {
                            var onMenu = !isRight && (IsPointOnMenu?.Invoke(x, y) ?? false);
                            if (onMenu) MenuClick?.Invoke(x, y);
                            else ClickOutside?.Invoke();
                        });
                    }
                }
                else if (!_paused && !injected)
                {
                    if (msg == NativeMethods.WM_LBUTTONDOWN)
                    {
                        lock (_gate)
                        {
                            _armed = true;
                            _downX = x;
                            _downY = y;
                            _timer?.Dispose();
                            _timer = new Timer(OnTimer, null, _holdMs, Timeout.Infinite);
                        }
                    }
                    else if (msg == NativeMethods.WM_MOUSEMOVE)
                    {
                        if (_armed && (Math.Abs(x - _downX) >= DragThresholdX || Math.Abs(y - _downY) >= DragThresholdY))
                            CancelHold();
                    }
                    else if (msg == NativeMethods.WM_LBUTTONUP)
                        CancelHold();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Fehler im Maus-Hook.", ex);
        }
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 && _menuOpen)
            {
                var msg = (int)wParam;
                if (msg is NativeMethods.WM_KEYDOWN or NativeMethods.WM_SYSKEYDOWN)
                {
                    var data = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                    if (data.VkCode == NativeMethods.VK_ESCAPE)
                    {
                        _dispatcher.BeginInvoke(() => EscapePressed?.Invoke());
                        return (IntPtr)1;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Fehler im Tastatur-Hook.", ex);
        }
        return NativeMethods.CallNextHookEx(_keyHook, nCode, wParam, lParam);
    }

    void OnTimer(object? state)
    {
        int x, y;
        lock (_gate)
        {
            if (!_armed || !_leftDown) return;
            _armed = false;
            x = _downX;
            y = _downY;
        }
        try { HoldReached?.Invoke(x, y); }
        catch (Exception ex) { Log.Error("Fehler beim Öffnen des Menüs.", ex); }
    }

    void CancelHold()
    {
        lock (_gate)
        {
            _armed = false;
            _timer?.Dispose();
            _timer = null;
        }
    }

    /// <summary>
    /// Menü ist offen. Hält der Nutzer die Taste noch, wird sie künstlich losgelassen, damit das
    /// Menü die Mausereignisse bekommt. Das echte Loslassen wird danach verschluckt.
    /// </summary>
    public void NotifyMenuOpened()
    {
        if (_menuOpen) return;
        CancelHold();
        _menuOpen = true;
        if (_leftDown)
        {
            Interlocked.Exchange(ref _swallowUntilTicks, Environment.TickCount64 + 8000);
            _swallowNextUp = true;
            NativeMethods.SynthesizeLeftUp();
        }
    }

    public void NotifyMenuClosed()
    {
        _menuOpen = false;
        _swallowNextUp = false;
    }

    public void Dispose()
    {
        CancelHold();
        _rehookTimer?.Dispose();
        if (_thread is not null && _threadId != 0)
            NativeMethods.PostThreadMessage(_threadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        _thread?.Join(1000);
        _thread = null;
        GC.SuppressFinalize(this);
    }
}
