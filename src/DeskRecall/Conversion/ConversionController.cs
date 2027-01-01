using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using DeskRecall.Conversion.Ui.Native;
using DeskRecall.Conversion.Ui.Services;
using DeskRecall.Conversion.Ui.Views;
using DeskRecall.Core.Logging;
using DeskRecall.Core.Settings;
using DeskRecall.Views;
using Microsoft.Win32;

namespace DeskRecall.Conversion.Ui;

/// <summary>Schnittstelle für die Einstellungsseite „Umwandeln“ (auch für die Vorschau ohne laufenden Hook).</summary>
public interface IConversionHost
{
    string FfmpegStatusText();
    bool FfmpegFound { get; }
    string HookStatusText { get; }
    bool IsBusy { get; }
    Task<bool> DownloadFfmpegAsync();
    void ChooseAndConvertFile();
    event Action? StatusChanged;
}

/// <summary>
/// Die frühere App „Convy“ als Teil von Desk Control: Maus gedrückt halten auf einer Datei im Explorer oder auf dem Desktop
/// öffnet das Kachelmenü, ein Profil wandelt die Datei um. Läuft im selben Prozess und mit demselben Symbol im Infobereich.
/// </summary>
public sealed class ConversionController : IConversionHost, IDisposable
{
    readonly ISettingsService _settings;
    readonly ILogService _log;
    readonly List<CancellationTokenSource> _jobs = [];
    ConversionService _conversion = null!;
    MouseHoldHook? _hook;
    RadialMenuWindow? _menu;
    ProgressCard? _card;
    int _locating;
    long _locatingSince;
    bool _contextMenuRegistered;
    bool _started;

    /// <summary>Öffnet die Einstellungen auf der Seite „Umwandeln“.</summary>
    public event Action? SettingsRequested;

    public ConversionController(ISettingsService settings, ILogService log)
    {
        _settings = settings;
        _log = log;
    }

    ConversionSettings S => _settings.Current.Conversion;

    public event Action? StatusChanged;

    public bool IsEnabled => S.Enabled;
    public bool IsBusy => _jobs.Count > 0;
    public bool HookRunning => _hook?.IsRunning ?? false;
    public string? BusyText { get; private set; }

    public string HookStatusText => !_started ? "Wird gestartet …"
        : !S.Enabled ? "Pausiert – das Menü erscheint nicht."
        : HookRunning ? "Bereit – Datei im Explorer oder auf dem Desktop gedrückt halten."
        : "Die Maus-Überwachung konnte nicht gestartet werden (Details unter Diagnose).";

    System.Windows.Threading.DispatcherTimer? _menuWatchdog;

    public void Start(IReadOnlyList<string> args)
    {
        Log.Sink = _log;
        AppPaths.DataDirectory = AppInfo.Paths.Root;
        ImportConvySettingsOnce();
        _conversion = new ConversionService(AppPaths.AppDirectory, AppPaths.DataDirectory, () => S.FfmpegPath);

        _hook = new MouseHoldHook
        {
            HoldMilliseconds = S.HoldMilliseconds,
            Paused = !S.Enabled,
            MiddleClickEnabled = S.MiddleClickOpensMenu,
            IsPointOnMenu = (x, y) => _menu is { IsVisible: true } && _menu.HitTestPhysical(x, y),
            IsExplorerOrDesktopPoint = FileLocator.IsExplorerOrDesktopAt
        };
        _hook.HoldReached += OnHoldReached;
        _hook.MiddleClicked += OnMiddleClicked;
        _hook.EscapePressed += () => Dispatch(CloseMenu);
        _hook.ClickOutside += () => Dispatch(CloseMenu);
        _hook.MenuClick += (x, y) => Dispatch(() => { if (_menu is { IsVisible: true } menu) menu.ClickPhysical(x, y); });
        _hook.Start();
        _started = true;
        // Wächter: Steht der Hook auf „Menü offen“, obwohl keines zu sehen ist, würde das Gedrückthalten nie mehr reagieren
        _menuWatchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _menuWatchdog.Tick += (_, _) =>
        {
            try
            {
                if (_hook is { MenuOpen: true } && (_menu is null || !_menu.IsVisible))
                {
                    Log.Info("Menü-Sperre des Hooks war hängen geblieben und wurde gelöst.");
                    _hook.NotifyMenuClosed();
                }
                if (_hook is { IsRunning: false } && _started)
                {
                    Log.Info("Maus-Überwachung lief nicht mehr und wird neu gestartet.");
                    _hook.Recover();
                }
            }
            catch (Exception ex) { Log.Error("Prüfung der Maus-Überwachung fehlgeschlagen.", ex); }
        };
        _menuWatchdog.Start();
        Log.Info($"Umwandeln bereit. Haltezeit={S.HoldMilliseconds} ms, aktiv={S.Enabled}, Hook={_hook.IsRunning}");

        SyncContextMenu();
        ShellIntegration.Listen(path => Dispatch(() => OpenFromShell(path)));
        var open = ShellIntegration.PathFromArgs(args);
        if (!string.IsNullOrWhiteSpace(open)) Dispatch(() => OpenFromShell(open));
        StatusChanged?.Invoke();
    }

    /// <summary>Nach jeder Änderung der Einstellungen (UI-Thread).</summary>
    public void ApplySettings()
    {
        if (!_started) return;
        if (_hook is not null)
        {
            _hook.HoldMilliseconds = S.HoldMilliseconds;
            _hook.Paused = !S.Enabled;
            _hook.MiddleClickEnabled = S.MiddleClickOpensMenu;
        }
        if (!S.Enabled) CloseMenu();
        SyncContextMenu();
        StatusChanged?.Invoke();
    }

    void SyncContextMenu()
    {
        var want = S.ContextMenuEntry && S.Enabled;
        if (want) { ShellIntegration.Register(AppPaths.ExePath); _contextMenuRegistered = true; }
        else if (_contextMenuRegistered || !want) { ShellIntegration.Unregister(); _contextMenuRegistered = false; }
    }

    public void TogglePause() => _settings.Update(s => s.Conversion.Enabled = !s.Conversion.Enabled);

    static void Dispatch(Action a) => Application.Current?.Dispatcher.BeginInvoke(a);

    // ---- Menü

    /// <summary>
    /// Mittelklick im Explorer oder auf dem Desktop (Threadpool-Thread). true, wenn eine umwandelbare Datei unter dem
    /// Zeiger lag und das Menü geöffnet wird; false, damit der Hook den Mittelklick unverändert nachspielt.
    /// </summary>
    bool OnMiddleClicked(int physicalX, int physicalY)
    {
        if (!S.Enabled || !S.MiddleClickOpensMenu) return false;
        try
        {
            var located = FileLocator.TryGetFileAt(physicalX, physicalY);
            if (located is null || !FileClassifier.IsSupported(located.Path)) return false;
            Dispatch(() =>
            {
                try
                {
                    if (!S.Enabled || !S.MiddleClickOpensMenu) return;
                    OpenMenuAt(located.Path, located.BoundsPhysical, located.BoundsAreExact, physicalX, physicalY);
                }
                catch (Exception ex)
                {
                    Log.Error("Umwandeln-Menü nach Mittelklick fehlgeschlagen.", ex);
                    RecoverAfterFailure();
                }
            });
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("Datei-Erkennung beim Mittelklick fehlgeschlagen.", ex);
            return false;
        }
    }

    /// <summary>Nach einem Fehler: Menü schließen, Sperren lösen und die Maus-Überwachung neu setzen.</summary>
    void RecoverAfterFailure()
    {
        // Ein inzwischen neu geöffnetes Menü nicht schließen.
        if (_menu is null || !_menu.IsVisible)
        {
            try { CloseMenu(); } catch (Exception ex) { Log.Error("Menü konnte nicht geschlossen werden.", ex); }
            try { _hook?.Recover(); } catch (Exception ex) { Log.Error("Maus-Überwachung konnte nicht zurückgesetzt werden.", ex); }
        }
        Interlocked.Exchange(ref _locating, 0);
    }

    /// <summary>Läuft auf einem Threadpool-Thread: die Suche nach der Datei darf die Oberfläche nicht blockieren.</summary>
    void OnHoldReached(int physicalX, int physicalY)
    {
        if (!S.Enabled) return;
        if (Interlocked.Exchange(ref _locating, 1) == 1 && Environment.TickCount64 - Interlocked.Read(ref _locatingSince) < 5000) return;
        Interlocked.Exchange(ref _locatingSince, Environment.TickCount64);
        try
        {
            var located = FileLocator.TryGetFileAt(physicalX, physicalY);
            if (located is null) return;
            if (!FileClassifier.IsSupported(located.Path))
            {
                // z. B. PDF: in Desk Control 2.1 bewusst ohne Umwandeln-Menü
                Log.Info("Dateityp wird nicht umgewandelt: " + Path.GetExtension(located.Path));
                return;
            }
            Dispatch(() =>
            {
                if (!S.Enabled) return;
                OpenMenuAt(located.Path, located.BoundsPhysical, located.BoundsAreExact, physicalX, physicalY);
            });
        }
        catch (Exception ex) { Log.Error("Datei-Erkennung fehlgeschlagen.", ex); }
        finally { Interlocked.Exchange(ref _locating, 0); }
    }

    void OpenMenuAt(string path, RectD boundsPhysical, bool exact, int cursorX, int cursorY)
    {
        if (!NativeMethods.TryGetWorkArea(cursorX, cursorY, out var workPhys, out var dpi))
        {
            dpi = 96;
            workPhys = new NativeMethods.RECT { Left = 0, Top = 0, Right = 1920, Bottom = 1080 };
        }
        var scale = 96.0 / dpi;
        var work = new RectD(workPhys.Left * scale, workPhys.Top * scale, (workPhys.Right - workPhys.Left) * scale, (workPhys.Bottom - workPhys.Top) * scale);
        var center = exact
            ? new RectD(boundsPhysical.X * scale, boundsPhysical.Y * scale, boundsPhysical.Width * scale, boundsPhysical.Height * scale)
            : RectD.FromCenter(cursorX * scale, cursorY * scale, 64, 80);
        OpenMenu(path, center, work, drawPlaceholder: false);
    }

    public void OpenFromShell(string path)
    {
        if (!File.Exists(path)) return;
        if (!S.Enabled)
        {
            Dialogs.Show("Umwandeln ist pausiert", "Das Umwandeln ist gerade pausiert. Du kannst es im Menü des Desk-Control-Symbols wieder einschalten.");
            return;
        }
        if (NativeMethods.GetCursorPos(out var p)) OpenMenuAt(path, default, false, p.X, p.Y);
        else OpenMenuCentered(path);
    }

    void OpenMenuCentered(string path)
    {
        var wa = SystemParameters.WorkArea;
        var work = new RectD(wa.Left, wa.Top, wa.Width, wa.Height);
        var center = RectD.FromCenter(work.CenterX - 80, work.CenterY, 92, 96);
        OpenMenu(path, center, work, drawPlaceholder: true);
    }

    /// <summary>„Datei umwandeln …“ aus dem Infobereich oder den Einstellungen.</summary>
    public void ChooseAndConvertFile()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Datei zum Umwandeln wählen",
            Filter = "Video, Audio und Bilder|*.mp4;*.mkv;*.mov;*.webm;*.avi;*.wmv;*.m4v;*.mpg;*.mpeg;*.ts;*.m2ts;*.3gp;*.flv;*.mts;*.vob;*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac;*.wma;*.opus;*.aiff;*.aif;*.mka;*.ac3;*.ape;*.png;*.jpg;*.jpeg;*.webp;*.bmp;*.gif;*.tif;*.tiff;*.ico;*.jfif|Alle Dateien|*.*"
        };
        if (dlg.ShowDialog() == true) OpenMenuCentered(dlg.FileName);
    }

    void OpenMenu(string path, RectD center, RectD work, bool drawPlaceholder)
    {
        if (!FileClassifier.IsSupported(path))
        {
            Dialogs.Show("Nicht unterstützt", "Diesen Dateityp kann Desk Control nicht umwandeln. Unterstützt werden Video, Audio und Bilder. PDF ist noch nicht dabei.");
            return;
        }
        CloseMenu();
        _menu = new RadialMenuWindow();
        _menu.ProfileChosen += OnProfileChosen;
        _menu.RequestClose += CloseMenu;
        try { _menu.Open(path, center, work, info: null, drawPlaceholder, Path.GetFileName(path)); }
        catch (Exception ex)
        {
            Log.Error("Umwandeln-Menü konnte nicht geöffnet werden.", ex);
            CloseMenu();
            return;
        }
        _hook?.NotifyMenuOpened();
        var captured = path;
        var menu = _menu;
        _ = Task.Run(() =>
        {
            try
            {
                var info = _conversion.Probe(captured);
                Dispatch(() => { if (ReferenceEquals(_menu, menu) && menu is { IsVisible: true }) menu.UpdateMediaInfo(info); });
            }
            catch (Exception ex) { Log.Error("Mediendaten konnten nicht gelesen werden.", ex); }
        });
    }

    public void CloseMenu()
    {
        var menu = _menu;
        _menu = null;
        try
        {
            if (menu is null) return;
            menu.RequestClose -= CloseMenu;
            menu.ProfileChosen -= OnProfileChosen;
            try { menu.CloseMenu(); } catch (Exception ex) { Log.Error("Menü konnte nicht ausgeblendet werden.", ex); }
            try { menu.Close(); } catch (Exception ex) { Log.Error("Menü konnte nicht geschlossen werden.", ex); }
        }
        finally
        {
            // Sperre des Hooks auf jeden Fall lösen, sonst reagiert das Halten nicht mehr
            _hook?.NotifyMenuClosed();
        }
    }

    async void OnProfileChosen(ConversionPlan plan)
    {
        CloseMenu();
        try
        {
            if (_conversion.NeedsFfmpeg(plan) && _conversion.LocateFfmpeg() is null)
            {
                var openSettings = Dialogs.Ask("FFmpeg fehlt",
                    "Für diese Umwandlung braucht Desk Control ein funktionierendes FFmpeg, es wurde aber keines gefunden.\n\n" +
                    "Öffne Einstellungen → Umwandeln. Dort kannst du mit „FFmpeg herunterladen“ ein FFmpeg laden oder mit „ffmpeg.exe auswählen“ eine vorhandene ffmpeg.exe angeben. Bilder funktionieren ohne FFmpeg.",
                    "Einstellungen öffnen", "Schließen");
                if (openSettings) SettingsRequested?.Invoke();
                return;
            }

            if (plan.Profile.Settings.ExportFrame)
            {
                var info = await Task.Run(() => _conversion.Probe(plan.SourcePath));
                var seconds = info?.Duration?.TotalSeconds ?? 0;
                if (seconds > 0.2)
                {
                    var picker = new FramePickerWindow(_conversion, plan.SourcePath, seconds,
                        Math.Min(plan.Profile.Settings.FrameAtSeconds ?? 1, seconds / 2), "Dieses Bild speichern");
                    picker.ShowDialog();
                    if (picker.SelectedSeconds is not double chosen) return;
                    plan = plan with { FrameAtSeconds = chosen };
                }
            }

            var dest = OutputNaming.BuildPath(plan.SourcePath, plan.Format, plan.Profile, S);
            if (S.OutputMode == OutputMode.AskEachTime)
            {
                var ext = plan.Format.Extension.TrimStart('.');
                var dlg = new SaveFileDialog
                {
                    Title = "Speichern als …",
                    InitialDirectory = Path.GetDirectoryName(dest) ?? "",
                    FileName = Path.GetFileName(dest),
                    AddExtension = true,
                    DefaultExt = ext,
                    Filter = $"{plan.Format.Label} (*.{ext})|*.{ext}|Alle Dateien|*.*",
                    OverwritePrompt = true
                };
                if (dlg.ShowDialog() != true) return;
                dest = dlg.FileName;
                if (OutputPaths.SamePath(plan.SourcePath, dest)) dest = OutputPaths.AvoidOverwrite(plan.SourcePath, dest);
            }

            await RunConversionAsync(plan with { OutputPath = dest });
        }
        catch (Exception ex)
        {
            Log.Error("Umwandlung konnte nicht gestartet werden.", ex);
            ShowError("Die Umwandlung konnte nicht gestartet werden. " + ConversionErrors.FromException(ex));
        }
        finally
        {
            // Nach jedem Versuch muss das Menü wieder aufrufbar sein.
            if (_menu is null) _hook?.NotifyMenuClosed();
        }
    }

    void ShowError(string message)
    {
        // Die Fortschrittskarte nicht mit „Wird umgewandelt“ stehen lassen, solange die Fehlermeldung offen ist.
        try
        {
            if (_jobs.Count <= 1) { _card?.Close(); _card = null; BusyText = null; StatusChanged?.Invoke(); }
        }
        catch (Exception ex) { Log.Error("Fortschrittskarte konnte nicht geschlossen werden.", ex); _card = null; }
        try { Dialogs.Show("Umwandlung fehlgeschlagen", message + "\n\nDas Umwandeln-Menü funktioniert weiter: Datei gedrückt halten oder mit der mittleren Maustaste anklicken."); }
        catch (Exception ex) { Log.Error("Fehlermeldung konnte nicht angezeigt werden.", ex); }
    }

    // ---- Aufträge

    public void CancelAll()
    {
        foreach (var c in _jobs.ToArray()) c.Cancel();
    }

    void SetBusy(string? text, string? file = null, double? fraction = null)
    {
        BusyText = text;
        if (text is null || !S.ShowProgressCard)
        {
            if (text is null) { _card?.Close(); _card = null; }
        }
        else
        {
            if (_card is null)
            {
                _card = new ProgressCard();
                _card.CancelRequested += CancelAll;
                _card.Closed += (_, _) => _card = null;
                _card.ShowAtCorner();
            }
            _card.Update(file ?? "", text, fraction, _jobs.Count);
        }
        StatusChanged?.Invoke();
    }

    async Task RunConversionAsync(ConversionPlan plan)
    {
        var name = Path.GetFileName(plan.OutputPath);
        var cts = new CancellationTokenSource();
        _jobs.Add(cts);
        SetBusy("Wird umgewandelt …", name, null);
        var reporter = new Progress<ConversionProgress>(p =>
        {
            if (_jobs.Contains(cts) && !p.Finished && !string.IsNullOrWhiteSpace(p.Status))
                SetBusy(p.Status, name, p.Fraction);
        });
        try
        {
            var status = await _conversion.ConvertAsync(plan, reporter, cts.Token).ConfigureAwait(true);
            Log.Info("Umwandlung fertig: " + plan.OutputPath + " – " + status);
            // Keine Windows-Benachrichtigung, nur ein kurzer Ton.
            if (S.NotifyWhenDone) try { System.Media.SystemSounds.Asterisk.Play(); } catch { }
        }
        catch (OperationCanceledException)
        {
            Log.Info("Umwandlung abgebrochen: " + name);
        }
        catch (Exception ex)
        {
            Log.Error("Umwandlung fehlgeschlagen.", ex);
            ShowError(ConversionErrors.FromException(ex));
        }
        finally
        {
            _jobs.Remove(cts);
            cts.Dispose();
            try { SetBusy(_jobs.Count > 0 ? $"{_jobs.Count} Umwandlung(en) laufen" : null, null, null); }
            catch (Exception ex) { Log.Error("Fortschrittskarte konnte nicht aktualisiert werden.", ex); _card = null; }
            RecoverAfterFailure();
        }
    }

    // ---- FFmpeg

    public bool FfmpegFound => _conversion?.LocateFfmpeg() is not null;

    public string FfmpegStatusText()
    {
        if (_conversion is null) return "Wird geprüft …";
        var found = _conversion.LocateFfmpeg();
        if (found is not null)
        {
            var version = FfmpegLocator.VersionOf(found.Ffmpeg);
            if (string.IsNullOrWhiteSpace(version)) version = FfmpegCapabilities.Get(found.Ffmpeg).Version;
            return "In Verwendung: FFmpeg " + (string.IsNullOrWhiteSpace(version) ? "(Version unbekannt)" : version)
                + " – Pfad: " + found.Ffmpeg
                + (found.Ffprobe is null ? " – ffprobe fehlt – die Bildauswahl aus Videos ist eingeschränkt." : "");
        }
        return "FFmpeg: nicht gefunden. Video und Audio lassen sich erst umwandeln, wenn ein gültiges FFmpeg vorhanden ist. Bilder gehen ohne.";
    }

    public async Task<bool> DownloadFfmpegAsync()
    {
        var cts = new CancellationTokenSource();
        _jobs.Add(cts);
        SetBusy("FFmpeg wird geladen …", "FFmpeg", 0);
        try
        {
            var reporter = new Progress<double>(f => SetBusy($"FFmpeg wird geladen – {f * 100:0} %", "FFmpeg", f));
            await FfmpegDownloader.DownloadAsync(reporter, cts.Token).ConfigureAwait(true);
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            Log.Error("FFmpeg-Download fehlgeschlagen.", ex);
            Dialogs.Show("Download fehlgeschlagen", "FFmpeg konnte nicht geladen werden: " + ex.Message);
            return false;
        }
        finally
        {
            _jobs.Remove(cts);
            cts.Dispose();
            SetBusy(_jobs.Count > 0 ? $"{_jobs.Count} Aufgabe(n) laufen" : null, null, null);
        }
    }

    // ---- Übernahme aus Convy

    /// <summary>Einmalig: Haltezeit, Speicherort und FFmpeg-Pfad aus einem früher installierten Convy übernehmen (nur lesen).</summary>
    void ImportConvySettingsOnce()
    {
        if (S.ConvyImportDone) return;
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Convy", "settings.json");
            ConvySnapshot? old = null;
            if (File.Exists(path))
                old = JsonSerializer.Deserialize<ConvySnapshot>(File.ReadAllText(path), new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
                });
            _settings.Update(s =>
            {
                var c = s.Conversion;
                c.ConvyImportDone = true;
                if (old is null) return;
                if (old.HoldMilliseconds is int h) c.HoldMilliseconds = h;
                if (!string.IsNullOrWhiteSpace(old.FfmpegPath)) c.FfmpegPath = old.FfmpegPath;
                if (old.OutputMode is OutputMode m) c.OutputMode = m;
                if (!string.IsNullOrWhiteSpace(old.OutputFolder)) c.OutputFolder = old.OutputFolder;
                if (old.NameNote is NameNoteMode n) c.NameNote = n;
                if (old.CustomNote is not null) c.CustomNote = old.CustomNote;
                if (old.NotifyWhenDone is bool d) c.NotifyWhenDone = d;
                c.Normalize();
            });
            if (old is not null) Log.Info("Einstellungen aus Convy übernommen.");
        }
        catch (Exception ex) { Log.Error("Convy-Einstellungen konnten nicht übernommen werden.", ex); }
    }

    sealed class ConvySnapshot
    {
        public int? HoldMilliseconds { get; set; }
        public string? FfmpegPath { get; set; }
        public OutputMode? OutputMode { get; set; }
        public string? OutputFolder { get; set; }
        public NameNoteMode? NameNote { get; set; }
        public string? CustomNote { get; set; }
        public bool? NotifyWhenDone { get; set; }
    }

    public void Dispose()
    {
        CancelAll();
        CloseMenu();
        _card?.Close();
        _hook?.Dispose();
    }
}

/// <summary>Meldungen im Desk-Control-Dialog.</summary>
internal static class Dialogs
{
    public static void Show(string title, string message) => MessageDialog.ShowConfirm(title, message, "OK", null, false, null);
    public static bool Ask(string title, string message, string yes, string no) => MessageDialog.ShowConfirm(title, message, yes, no, false, null);
}
