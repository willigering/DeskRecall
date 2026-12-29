using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DeskRecall.Core.Abstractions;
using DeskRecall.Core.Logging;
using DeskRecall.Core.Models;
using DeskRecall.Core.Profiles;
using DeskRecall.Core.Recording;
using DeskRecall.Core.Desktops;
using DeskRecall.Core.Session;
using DeskRecall.Core.Settings;
using DeskRecall.Core.Storage;
using DeskRecall.Platform.Services;

namespace DeskRecall.Services;

/// <summary>Aktueller Zustand für die Oberfläche: Desktops, aktiver Desktop und alle Programmfenster.</summary>
public sealed record LiveState(IReadOnlyList<DesktopInfo> Desktops, Guid? CurrentDesktopId, IReadOnlyList<WindowRecord> Windows, DateTimeOffset Time);

/// <summary>
/// Steuert den Ablauf: Änderungserkennung, automatische Sicherung, Fensterverteilung,
/// Live-Regeln und Vollbilderkennung. Läuft dauerhaft im Hintergrund, ohne Eingaben abzufangen.
/// </summary>
public sealed class AppController : IDisposable
{
    private const string Src = "Steuerung";
    private readonly ISettingsService _settings;
    private readonly ISessionStore _store;
    private readonly IProfileManager _profiles;
    private readonly SessionRecorder _recorder;
    private readonly WindowDistributor _distributor;
    private readonly SemaphoreSlim _distributionLock = new(1, 1);
    private readonly IWindowManager _windows;
    private readonly IVirtualDesktopService _vd;
    private readonly IDialogService _dialogs;
    private readonly ILogService _log;
    private readonly IconService _icons;
    private readonly ProgramUsageTracker _usage;
    private readonly ProgramUsageStore _usageStore;
    private Timer? _usageSaveTimer;
    private readonly Dispatcher _ui;
    private const int MinUiRefreshMs = 250;

    private WinEventMonitor? _events;
    private ChangeDebouncer? _saveDebouncer;
    private ChangeDebouncer? _uiDebouncer;
    private Timer? _saveTimer;
    private DispatcherTimer? _fullscreenTimer;
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly HashSet<long> _liveRuleHandled = new();
    private int _refreshing;
    private bool _refreshPending;
    private int _quietUi;
    private bool _shutdownSaved;
    private bool _fullscreen;
    private long _lastRefreshTick;
    private long _lastFullscreenCheck;
    private CancellationTokenSource? _restoreCts;

    public AppController(ISettingsService settings, ISessionStore store, IProfileManager profiles, SessionRecorder recorder, WindowDistributor distributor,
        IWindowManager windows, IVirtualDesktopService vd, IDialogService dialogs, ILogService log, IconService icons,
        AppDataPaths paths)
    {
        _usageStore = new ProgramUsageStore(Path.Combine(paths.Root, "program-usage.json"));
        _usage = new ProgramUsageTracker();
        _usage.Load(_usageStore.Load());
        _settings = settings; _store = store; _profiles = profiles; _recorder = recorder; _distributor = distributor;
        _windows = windows; _vd = vd; _dialogs = dialogs; _log = log; _icons = icons;
        _ui = Application.Current.Dispatcher;
        _settings.Changed += _ => _ui.BeginInvoke(ApplySettings);
    }

    public LiveState? Current { get; private set; }
    /// <summary>Lokale Zählung, welche Programme auf welchem Desktop neu geöffnet werden.</summary>
    public ProgramUsageTracker Usage => _usage;
    public event Action? LiveStateChanged;
    public event Action? StatusChanged;
    public event Action<bool>? FullscreenChanged;
    public event Action<string, string>? Notification;

    public bool IsRestoring => _restoreCts is not null;
    public string? RestoreStatus { get; private set; }
    public DistributionReport? LastReport { get; private set; }
    /// <summary>Dauer der letzten Zustandserfassung inklusive etwaiger UI-Aktualisierung.</summary>
    public TimeSpan LastRefreshDuration { get; private set; }
    public int LastRefreshWindowCount { get; private set; }
    public bool LastRefreshSkippedUi { get; private set; }
    public DateTimeOffset? LastSavedAt => _store.LastSavedAt;
    public bool LastSaveFailed { get; private set; }
    public bool IsFullscreen => _fullscreen;
    /// <summary>Vom Widget gesetzt: nur wenn die Oberfläche sichtbar ist, wird sie laufend aktualisiert.</summary>
    public bool UiActive { get => _widgetUiActive || StripUiActive; set => _widgetUiActive = value; }
    private bool _widgetUiActive = true;
    /// <summary>Die Leiste in der Taskleiste ist sichtbar und braucht laufend aktuelle Desktops.</summary>
    public bool StripUiActive { get; set; }
    public IntPtr WidgetHandle { get; set; }
    // ---------------------------------------------------------------- Start

    public void Start()
    {
        _events = new WinEventMonitor(); // auf dem UI-Thread (Nachrichtenschleife)
        _events.WindowChanged += OnWindowChanged;
        _events.ForegroundChanged += _ => RequestFullscreenCheck();
        _events.WindowShown += OnWindowShown;
        _events.WindowDestroyed += hwnd => _liveRuleHandled.Remove((long)hwnd);
        _uiDebouncer = new ChangeDebouncer(TimeSpan.FromMilliseconds(120), TimeSpan.FromMilliseconds(250), () => _ = RefreshAsync());
        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
        _fullscreenTimer.Tick += (_, _) => CheckFullscreen();
        _fullscreenTimer.Start();
        ApplySettings();
        _events.WindowDestroyed += hwnd => _usage.NoteDestroyed((long)hwnd);
        _usageSaveTimer = new Timer(_ => SaveUsage(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        _ = RefreshAsync();
    }

    /// <summary>Schreibt die Zählung nur, wenn sich etwas geändert hat.</summary>
    public void SaveUsage()
    {
        if (!_usage.IsDirty) return;
        if (_usageStore.Save(_usage.Entries)) _usage.MarkSaved();
    }

    public void ApplySettings()
    {
        var s = _settings.Current;
        _store.MaxHistory = s.Backup.HistoryCount;
        _saveDebouncer?.Dispose();
        _saveDebouncer = s.Backup.Mode == SaveMode.OnChange
            ? new ChangeDebouncer(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(45), () => _ = SaveAsync(SessionKind.Auto))
            : null;
        _saveTimer?.Dispose();
        _saveTimer = s.Backup.Interval is { } interval
            ? new Timer(_ => _ = SaveAsync(SessionKind.Auto), null, interval, interval)
            : null;
        if (_log is LoggingService ls) ls.Verbose = s.Diagnostics.VerboseLogging;
    }

    // ---------------------------------------------------------------- Ereignisse

    private void OnWindowChanged(IntPtr hwnd, uint ev)
    {
        if (hwnd == WidgetHandle) return;
        if (UiActive && !_fullscreen) _uiDebouncer?.Signal(); else _refreshPending = true;
        if (ev != 0x0003 /* Vordergrund ändert die Sitzung nicht */) _saveDebouncer?.Signal();
    }

    private async void OnWindowShown(IntPtr hwnd)
    {
        _ = CountShownWindowAsync((long)hwnd);
        var settings = _settings.Current;
        if (!settings.General.AssignNewWindows && !settings.Rules.Any(r => r.Enabled && r.ApplyLive)) return;
        var handle = (long)hwnd;
        if (!_liveRuleHandled.Add(handle)) return;
        var assigned = false;
        try
        {
            // Windows muss das Hauptfenster erst in die virtuelle Desktop-Verwaltung aufnehmen.
            await Task.Delay(1200);
            if (_events is null || !_windows.IsAlive(handle) || !_vd.CanManage) return;
            await _distributionLock.WaitAsync();
            try
            {
                if (_events is null || !_liveRuleHandled.Contains(handle)) return;
                settings = _settings.Current;
                var profile = settings.General.AssignNewWindows && settings.ActiveProfile != SessionProfile.DefaultName
                    ? _profiles.Get(settings.ActiveProfile)?.Snapshot : null;
                var report = await Task.Run(() => _distributor.Distribute(profile, settings, CancellationToken.None, newWindow: handle));
                assigned = report.Items.Any(i => i.Status is DistributionStatus.Moved or DistributionStatus.AlreadyAssigned);
                foreach (var item in report.Items.Where(i => i.Status is DistributionStatus.Moved or DistributionStatus.Failed))
                    _log.Info("Regeln", $"{item.Window.FriendlyName}: {item.Description}");
            }
            finally { _distributionLock.Release(); }
        }
        catch (Exception ex) { _log.Warn("Regeln", "Neues Fenster konnte nicht zugeordnet werden", ex); }
        finally { if (!assigned) _liveRuleHandled.Remove(handle); }
    }

    private async Task CountShownWindowAsync(long handle)
    {
        try
        {
            // Kurz warten, bis Windows das Fenster einem virtuellen Desktop zugeordnet hat.
            await Task.Delay(1500);
            if (_events is null || !_windows.IsAlive(handle)) return;
            var state = Current;
            var desktops = state?.Desktops ?? Array.Empty<DesktopInfo>();
            var active = state?.CurrentDesktopId ?? _vd.GetCurrentDesktopId() ?? Guid.Empty;
            var w = await Task.Run(() => _windows.EnumerateAppWindows(detailed: false).FirstOrDefault(x => x.Handle == handle));
            if (w is null) return;
            if (w.DesktopId == Guid.Empty && _vd.GetWindowDesktopId(handle) is { } id) w.DesktopId = id;
            _usage.NoteShown(w, desktops, active, DateTimeOffset.Now);
        }
        catch (Exception ex) { _log.Debug(Src, "Programmzählung fehlgeschlagen: " + ex.Message); }
    }

    private void RequestFullscreenCheck()
    {
        var now = Environment.TickCount64;
        if (now - _lastFullscreenCheck < MinUiRefreshMs) return;
        _lastFullscreenCheck = now;
        _ui.BeginInvoke(CheckFullscreen, DispatcherPriority.Background);
    }

    private void CheckFullscreen()
    {
        bool fs;
        try { fs = FullscreenDetector.IsFullscreenActive(WidgetHandle, out _); } catch { fs = false; }
        if (fs == _fullscreen) return;
        _fullscreen = fs;
        FullscreenChanged?.Invoke(fs);
        if (!fs && _refreshPending) _ = RefreshAsync();
    }

    /// <summary>
    /// Unterdrückt UI-Aktualisierungen während eines Desktop-Wechsels, damit die Karten
    /// nicht mitten in der Animation neu aufgebaut werden. Nach <paramref name="hold"/>
    /// wird eine ausstehende Aktualisierung nachgeholt.
    /// </summary>
    public IDisposable QuietUi(TimeSpan hold)
    {
        Interlocked.Increment(ref _quietUi);
        return new QuietScope(this, hold);
    }

    private sealed class QuietScope : IDisposable
    {
        private readonly AppController _owner;
        private readonly TimeSpan _hold;
        private int _disposed;
        public QuietScope(AppController owner, TimeSpan hold) { _owner = owner; _hold = hold; }
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
            _ = _owner.ReleaseQuietAsync(_hold);
        }
    }

    private async Task ReleaseQuietAsync(TimeSpan hold)
    {
        try { if (hold > TimeSpan.Zero) await Task.Delay(hold); }
        catch { }
        if (Interlocked.Decrement(ref _quietUi) == 0)
        {
            _refreshPending = true;
            if (UiActive && !_fullscreen) SchedulePendingRefresh();
        }
    }

    // ---------------------------------------------------------------- Live-Zustand

    public async Task RefreshAsync()
    {
        if (Interlocked.Exchange(ref _refreshing, 1) == 1) { _refreshPending = true; return; }
        try
        {
            if (Volatile.Read(ref _quietUi) > 0)
            {
                _refreshPending = true;
                return;
            }
            var wait = _lastRefreshTick == 0 ? 0 : MinUiRefreshMs - (Environment.TickCount64 - _lastRefreshTick);
            if (wait > 0)
            {
                _refreshPending = true;
                return;
            }

            _refreshPending = false;
            var previous = Current;
            var sw = Stopwatch.StartNew();
            var state = await Task.Run(() =>
            {
                var desktops = _vd.IsAvailable ? _vd.GetDesktops() : Array.Empty<DesktopInfo>();
                var current = _vd.IsAvailable ? _vd.GetCurrentDesktopId() : null;
                var excluded = _settings.Current.Exclusions.ProcessNames.Select(AppIdentity.NormalizeProcessName).ToHashSet();
                var windows = _windows.EnumerateAppWindows(detailed: false)
                    .Where(w => !excluded.Contains(AppIdentity.NormalizeProcessName(w.ProcessName))).ToList();
                var indexById = new Dictionary<Guid, int>(desktops.Count);
                for (var i = 0; i < desktops.Count; i++) indexById[desktops[i].Id] = i;
                foreach (var w in windows)
                    w.DesktopIndex = w.IsPinned ? -1 : (indexById.TryGetValue(w.DesktopId, out var idx) ? idx : -1);

                if (!UnchangedForUi(previous, desktops, current, windows))
                {
                    foreach (var w in windows)
                        _icons.Prefetch(w.Handle, w.ExecutablePath, w.AppUserModelId);
                }
                return new LiveState(desktops, current, windows, DateTimeOffset.Now);
            });

            var skipUi = UnchangedForUi(previous, state.Desktops, state.CurrentDesktopId, state.Windows);
            Current = state;
            try { _usage.Observe(state.Windows, state.Desktops, state.CurrentDesktopId ?? Guid.Empty, DateTimeOffset.Now); }
            catch (Exception ex) { _log.Debug(Src, "Programmzählung fehlgeschlagen: " + ex.Message); }
            LastRefreshWindowCount = state.Windows.Count;
            LastRefreshSkippedUi = skipUi;
            if (!skipUi)
                await _ui.InvokeAsync(() => LiveStateChanged?.Invoke(), DispatcherPriority.Background);
            LastRefreshDuration = sw.Elapsed;
            _lastRefreshTick = Environment.TickCount64;
            _log.Debug(Src, $"Aktualisierung {LastRefreshDuration.TotalMilliseconds:0} ms, {state.Windows.Count} Fenster{(skipUi ? ", unverändert" : "")}");
        }
        catch (Exception ex) { _log.Warn(Src, "Aktualisierung fehlgeschlagen", ex); }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
            if (_refreshPending && UiActive && !_fullscreen && Volatile.Read(ref _quietUi) == 0) SchedulePendingRefresh();
        }
    }

    private void SchedulePendingRefresh()
    {
        var wait = MinUiRefreshMs - (Environment.TickCount64 - _lastRefreshTick);
        if (wait <= 0)
        {
            _refreshPending = false;
            _ = RefreshAsync();
            return;
        }
        var delay = (int)Math.Clamp(wait, 1, MinUiRefreshMs);
        _ = Task.Delay(delay).ContinueWith(_ =>
        {
            if (_refreshPending && UiActive && !_fullscreen)
            {
                _refreshPending = false;
                _ = RefreshAsync();
            }
        });
    }

    private static bool UnchangedForUi(LiveState? previous, IReadOnlyList<DesktopInfo> desktops, Guid? current, IReadOnlyList<WindowRecord> windows)
    {
        if (previous is null) return false;
        if (previous.CurrentDesktopId != current || previous.Desktops.Count != desktops.Count || previous.Windows.Count != windows.Count)
            return false;
        for (var i = 0; i < desktops.Count; i++)
        {
            var a = previous.Desktops[i]; var b = desktops[i];
            if (a.Id != b.Id || a.Name != b.Name) return false;
        }
        for (var i = 0; i < windows.Count; i++)
        {
            var a = previous.Windows[i]; var b = windows[i];
            if (a.Handle != b.Handle || a.Title != b.Title || a.DesktopId != b.DesktopId
                || a.State != b.State || a.IsPinned != b.IsPinned || a.ZOrder != b.ZOrder
                || a.ProcessName != b.ProcessName)
                return false;
        }
        return true;
    }

    public void MarkDirty() { if (_refreshPending) _ = RefreshAsync(); }

    // ---------------------------------------------------------------- Sichern

    public async Task<SaveOutcome> SaveAsync(SessionKind kind)
    {
        // Nach dem Herunterfahren-Knopf darf keine spätere, schon halb geschlossene Sicherung die gute überschreiben.
        if (_shutdownSaved) return SaveOutcome.Rejected;
        if (kind is SessionKind.Auto)
        {
            if (IsRestoring) return SaveOutcome.Rejected;
            if (_settings.Current.Backup.Mode == SaveMode.ManualOnly) return SaveOutcome.Rejected;
        }
        if (!await _saveLock.WaitAsync(kind is SessionKind.Manual or SessionKind.Shutdown ? 10000 : 0)) return SaveOutcome.Rejected;
        try
        {
            var outcome = await Task.Run(() =>
            {
                var snap = _recorder.Capture(kind);
                return _store.Save(snap, force: kind == SessionKind.Manual);
            });
            LastSaveFailed = outcome == SaveOutcome.Failed;
            _ = _ui.BeginInvoke(() => StatusChanged?.Invoke());
            return outcome;
        }
        catch (Exception ex)
        {
            LastSaveFailed = true;
            _log.Error(Src, "Sicherung fehlgeschlagen", ex);
            _ = _ui.BeginInvoke(() => StatusChanged?.Invoke());
            return SaveOutcome.Failed;
        }
        finally { _saveLock.Release(); }
    }

    /// <summary>Synchron (WM_QUERYENDSESSION / SessionEnding): schnell sichern, Herunterfahren nie blockieren.</summary>
    public void SaveOnShutdown()
    {
        if (_shutdownSaved || !_settings.Current.Backup.SaveOnShutdown) return;
        _shutdownSaved = true;
        try
        {
            if (IsRestoring) { _restoreCts?.Cancel(); _log.Info(Src, "Herunterfahren während der Fensterverteilung – keine neue Sicherung."); return; }
            var snap = _recorder.Capture(SessionKind.Shutdown);
            var prev = _store.LoadLast();
            if (!ShutdownSnapshotPolicy.ShouldAccept(prev, snap))
            {
                _log.Info(Src, $"Sicherung beim Herunterfahren verworfen ({snap.Windows.Count} statt {prev?.Windows.Count} Fenster – Programme schlossen bereits).");
                return;
            }
            var r = _store.Save(snap);
            _log.Info(Src, $"Sicherung beim Herunterfahren: {r}");
        }
        catch (Exception ex) { _log.Error(Src, "Sicherung beim Herunterfahren fehlgeschlagen", ex); }
    }

    // ---------------------------------------------------------------- Fenster verteilen

    public async Task<DistributionReport?> DistributeAsync(SessionSnapshot? snapshot, string label, bool preview = false)
    {
        if (IsRestoring) return null;
        using var cancellation = new CancellationTokenSource();
        _restoreCts = cancellation;
        RestoreStatus = preview ? "Vorschau läuft …" : "Fenster werden verteilt …";
        StatusChanged?.Invoke();
        try
        {
            await _distributionLock.WaitAsync(cancellation.Token);
            try
            {
                var settings = _settings.Current;
                var report = await Task.Run(() => _distributor.Distribute(snapshot, settings, cancellation.Token, preview));
                LastReport = report;
                _log.Info(Src, $"„{label}“: {report.Summary}");
                if (!preview) Notification?.Invoke("Fenster verteilt", report.Summary);
                return report;
            }
            finally { _distributionLock.Release(); }
        }
        catch (OperationCanceledException)
        {
            Notification?.Invoke("Verteilung abgebrochen", "Bereits verschobene Fenster bleiben auf ihren Ziel-Desktops.");
            return null;
        }
        catch (Exception ex)
        {
            _log.Warn(Src, "Fenster konnten nicht verteilt werden", ex);
            Notification?.Invoke("Verteilung fehlgeschlagen", ex.Message);
            return null;
        }
        finally
        {
            _restoreCts = null;
            RestoreStatus = null;
            StatusChanged?.Invoke();
            _ = RefreshAsync();
        }
    }

    public void CancelRestore() => _restoreCts?.Cancel();

    /// <summary>Aktuelle Fensterliste direkt vom System (ohne die Drosselung der Widget-Aktualisierung).</summary>
    public IReadOnlyList<WindowRecord> EnumerateWindowsNow() => _windows.EnumerateAppWindows(detailed: false);

    public Task<DistributionReport?> RestoreLastAsync() => DistributeAsync(_store.LoadLast(), "Letzte Sitzung");

    public Task<DistributionReport?> RestoreProfileAsync(string name)
    {
        if (name == SessionProfile.DefaultName) return RestoreLastAsync();
        var profile = _profiles.Get(name);
        if (profile?.Snapshot is { } snapshot) return DistributeAsync(snapshot, name);
        Notification?.Invoke("Desk Control", $"Profil „{name}“ wurde nicht gefunden.");
        return Task.FromResult<DistributionReport?>(null);
    }

    public Task<DistributionReport?> RestoreHistoryAsync(string file)
    {
        var snapshot = _store.LoadHistory(file);
        if (snapshot is not null) return DistributeAsync(snapshot, "Sicherung vom " + snapshot.CreatedAt.ToString("dd.MM.yyyy HH:mm"));
        Notification?.Invoke("Desk Control", "Diese Sicherung ist nicht mehr lesbar.");
        return Task.FromResult<DistributionReport?>(null);
    }

    public SessionSnapshot CaptureForProfile() => _recorder.Capture(SessionKind.Profile);

    /// <summary>
    /// Speichert den aktuellen Zustand als benanntes Profil für die Fensterverteilung.
    /// </summary>
    public async Task<bool> TakeSnapshotAsync()
    {
        var current = _settings.Current.ActiveProfile;
        var suggested = current == SessionProfile.DefaultName ? "Arbeitsplatz" : current;
        var raw = _dialogs.Prompt(
            "Profil speichern",
            "Das Profil merkt sich, welche geöffneten Fenster zu welchem virtuellen Desktop gehören.",
            suggested,
            "Speichern");
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string name;
        try { name = ProfileManager.ValidateName(raw); }
        catch (ArgumentException ex) { _dialogs.Info("Profil", ex.Message); return false; }

        if (_profiles.Exists(name))
        {
            if (!_dialogs.Confirm("Profil ersetzen", $"Profil „{name}“ gibt es schon. Mit dem aktuellen Zustand ersetzen?", "Ersetzen", "Abbrechen"))
                return false;
        }

        SessionSnapshot snap;
        try { snap = await Task.Run(() => _recorder.Capture(SessionKind.Profile)); }
        catch (Exception ex)
        {
            _log.Error(Src, "Profil konnte nicht erfasst werden", ex);
            _dialogs.Info("Profil", "Der Zustand konnte nicht erfasst werden: " + ex.Message);
            return false;
        }
        if (snap.Windows.Count == 0 && !_dialogs.Confirm("Leeres Profil", "Es ist kein Programmfenster geöffnet. Ein leeres Profil speichern?", "Trotzdem speichern", "Abbrechen"))
            return false;

        try
        {
            if (_profiles.Exists(name)) _profiles.Update(name, snap);
            else _profiles.Create(name, snap);
        }
        catch (Exception ex)
        {
            _log.Error(Src, "Profil konnte nicht gespeichert werden", ex);
            _dialogs.Info("Profil", ex.Message);
            return false;
        }
        _settings.Update(s => s.ActiveProfile = name);
        var omitted = _recorder.LastOmissions;
        var omittedNote = omitted.Count == 0 ? "" : " Nicht gespeichert: " + string.Join(", ", omitted.Take(4)) + (omitted.Count > 4 ? " …" : "") + ".";
        _log.Info(Src, $"Profil „{name}“: {snap.Windows.Count} Fenster auf {snap.Desktops.Count} Desktops.");
        Notification?.Invoke("Profil gespeichert", $"„{name}“ ({snap.Windows.Count} Fenster, {snap.Desktops.Count} Desktops).{omittedNote}");
        StatusChanged?.Invoke();
        return true;
    }

    public void Dispose()
    {
        _events?.Dispose();
        _events = null;
        _saveDebouncer?.Dispose();
        _uiDebouncer?.Dispose();
        _saveTimer?.Dispose();
        _fullscreenTimer?.Stop();
        _usageSaveTimer?.Dispose();
        SaveUsage();
    }
}
