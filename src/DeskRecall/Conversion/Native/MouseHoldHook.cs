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
    const uint WM_MIDDLE_REPLAY = 0x8002;
    const uint LLMHF_LOWER_IL_INJECTED = 0x02;
    /// <summary>Kennung an selbst nachgespielten Mittelklicks, damit der Hook sie nicht erneut abfängt.</summary>
    static readonly UIntPtr ReplayMarker = new(0x44434D43);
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
    readonly MenuLock _menuLock = new();
    int _holdMs = LayoutMetrics.DefaultHoldMilliseconds;
    volatile bool _middleEnabled = true;
    volatile bool _middleDownSwallowed;
    volatile bool _middlePending;
    volatile bool _disposed;

    /// <summary>Mittelklick auf eine Datei im Explorer oder auf dem Desktop öffnet das Menü.</summary>
    public bool MiddleClickEnabled { get => _middleEnabled; set => _middleEnabled = value; }
    /// <summary>Prüft schnell (ohne Warten), ob unter dem Punkt ein Explorer-Fenster oder der Desktop liegt.</summary>
    public Func<int, int, bool>? IsExplorerOrDesktopPoint { get; set; }

    public bool Paused { get => _paused; set => _paused = value; }
    public int HoldMilliseconds { get => _holdMs; set => _holdMs = Math.Clamp(value, LayoutMetrics.MinHoldMilliseconds, LayoutMetrics.MaxHoldMilliseconds); }
    public bool MenuOpen =>  _menuLock.IsOpen;
    public bool IsRunning => _mouseHook != IntPtr.Zero && _thread is { IsAlive: true };
    public Func<int, int, bool>? IsPointOnMenu { get; set; }

    public event Action<int, int>? HoldReached;
    public event Action? EscapePressed;
    public event Action? ClickOutside;
    public event Action<int, int>? MenuClick;
    /// <summary>Mittelklick im Explorer oder auf dem Desktop. Läuft auf einem Threadpool-Thread. Ergebnis: true = Datei gefunden und behandelt, false = Mittelklick nachspielen.</summary>
    public event Func<int, int, bool>? MiddleClicked;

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
        if (_thread is { IsAlive: true }) return this;
        if (_thread is not null)
        {
            Log.Info("Hook-Thread war beendet und wird neu gestartet.");
            _thread = null;
            _threadId = 0;
            _mouseHook = _keyHook = IntPtr.Zero;
            _started.Reset();
        }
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
        if (_rehookTimer is not null) return this;
        _rehookTimer = new System.Threading.Timer(_ =>
        {
            if (_disposed) return;
            if (_thread is { IsAlive: false })
            {
                try { Start(); } catch (Exception ex) { Log.Error("Hook-Thread konnte nicht neu gestartet werden.", ex); }
                return;
            }
            // Auch bei gedrückter Taste erneuern: bleibt „gedrückt“ fälschlich hängen, würde der Hook sonst nie erneuert.
            if (_threadId != 0)
                NativeMethods.PostThreadMessage(_threadId, WM_REHOOK, UIntPtr.Zero, IntPtr.Zero);
        }, null, 5_000, 5_000);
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
            if (msg.Message == WM_REHOOK) { Reinstall(); SyncButtonState(); continue; }
            if (msg.Message == WM_MIDDLE_REPLAY) { NativeMethods.SynthesizeMiddleClick(); continue; }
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

    /// <summary>Gleicht gemerkte Tastenzustände mit dem echten Zustand ab, falls ein Loslassen verloren ging.</summary>
    void SyncButtonState()
    {
        try
        {
            if (_leftDown && !NativeMethods.IsKeyDown(NativeMethods.VK_LBUTTON))
            {
                _leftDown = false;
                CancelHold();
            }
            if (_middleDownSwallowed && !NativeMethods.IsKeyDown(NativeMethods.VK_MBUTTON))
                _middleDownSwallowed = false;
        }
        catch { }
    }

    /// <summary>Nach einem Fehler oder einer beendeten Umwandlung: Sperren lösen und Hook sicher neu setzen.</summary>
    public void Recover()
    {
        try
        {
            _menuLock.Close();
            _swallowNextUp = false;
            CancelHold();
            SyncButtonState();
            if (_thread is { IsAlive: false }) { Start(); return; }
            if (_threadId != 0)
                NativeMethods.PostThreadMessage(_threadId, WM_REHOOK, UIntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex) { Log.Error("Maus-Überwachung konnte nicht zurückgesetzt werden.", ex); }
    }

    /// <summary>Spielt einen abgefangenen Mittelklick nach, wenn unter dem Zeiger keine Datei lag.</summary>
    public void ReplayMiddleClick()
    {
        _middlePending = false;
        if (_threadId != 0 && _thread is { IsAlive: true })
            NativeMethods.PostThreadMessage(_threadId, WM_MIDDLE_REPLAY, UIntPtr.Zero, IntPtr.Zero);
        else
            NativeMethods.SynthesizeMiddleClick();
    }

    public void MiddleClickHandled() => _middlePending = false;

    IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var swallow = false;
        try
        {
            if (nCode >= 0)
            {
                var msg = (int)wParam;
                var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
                var injected = (data.Flags & (LLMHF_INJECTED | LLMHF_LOWER_IL_INJECTED)) != 0;
                var ownReplay = injected && data.DwExtraInfo == ReplayMarker;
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

                if (msg is NativeMethods.WM_MBUTTONDOWN or NativeMethods.WM_MBUTTONUP)
                {
                    swallow = HandleMiddle(msg, x, y, injected, ownReplay);
                }
                else if ( _menuLock.IsOpen)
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
        if (swallow) return (IntPtr)1;
        return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    /// <summary>
    /// Mittelklick: nur im Explorer oder auf dem Desktop abfangen, und nur wenn die Dateisuche eingeschaltet ist.
    /// Ob wirklich eine Datei unter dem Zeiger liegt, klärt ein Threadpool-Thread; liegt keine dort, wird der Klick nachgespielt.
    /// </summary>
    bool HandleMiddle(int msg, int x, int y, bool injected, bool ownReplay)
    {
        if (ownReplay) return false;
        if (msg == NativeMethods.WM_MBUTTONUP)
        {
            if (!_middleDownSwallowed) return false;
            _middleDownSwallowed = false;
            return true;
        }
        // WM_MBUTTONDOWN
        if (injected || _paused || !_middleEnabled ||  _menuLock.IsOpen || _middlePending) return false;
        bool candidate;
        try { candidate = IsExplorerOrDesktopPoint?.Invoke(x, y) ?? false; }
        catch { candidate = false; }
        if (!candidate) return false;
        _middleDownSwallowed = true;
        _middlePending = true;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var handled = false;
            try { handled = MiddleClicked?.Invoke(x, y) ?? false; }
            catch (Exception ex) { Log.Error("Mittelklick konnte nicht ausgewertet werden.", ex); }
            if (!handled) ReplayMiddleClick();
            else _middlePending = false;
        });
        return true;
    }

    IntPtr KeyProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            if (nCode >= 0 &&  _menuLock.IsOpen)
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
        if ( _menuLock.IsOpen) return;
        CancelHold();
        _menuLock.Open();
        if (_leftDown)
        {
            Interlocked.Exchange(ref _swallowUntilTicks, Environment.TickCount64 + 8000);
            _swallowNextUp = true;
            NativeMethods.SynthesizeLeftUp();
        }
    }

    public void NotifyMenuClosed()
    {
        _menuLock.Close();
        _swallowNextUp = false;
    }

    public void Dispose()
    {
        _disposed = true;
        CancelHold();
        _rehookTimer?.Dispose();
        if (_thread is not null && _threadId != 0)
            NativeMethods.PostThreadMessage(_threadId, WM_QUIT, UIntPtr.Zero, IntPtr.Zero);
        _thread?.Join(1000);
        _thread = null;
        GC.SuppressFinalize(this);
    }
}
