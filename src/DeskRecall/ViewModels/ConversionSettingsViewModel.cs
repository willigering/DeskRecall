using System.Windows.Threading;
using DeskRecall.Conversion;
using DeskRecall.Conversion.Ui;
using DeskRecall.Core.Settings;
using Microsoft.Win32;

namespace DeskRecall.ViewModels;

/// <summary>Einstellungsseite „Umwandeln“ (die frühere App Convy). Änderungen werden gebündelt gespeichert und sofort angewendet.</summary>
public sealed class ConversionSettingsViewModel : ObservableObject
{
    private readonly ISettingsService _settings;
    private readonly IConversionHost _host;
    private readonly DispatcherTimer _commitTimer;

    public ConversionSettingsViewModel(ISettingsService settings, IConversionHost host)
    {
        _settings = settings;
        _host = host;
        _commitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _commitTimer.Tick += (_, _) => { _commitTimer.Stop(); _settings.Update(_ => { }); };
        DownloadFfmpegCommand = new AsyncRelayCommand(async () => { await _host.DownloadFfmpegAsync(); RefreshStatus(); }, () => !_host.IsBusy);
        ChooseFfmpegCommand = new RelayCommand(ChooseFfmpeg);
        AutoFfmpegCommand = new RelayCommand(() => { C.FfmpegPath = null; Commit(nameof(FfmpegPath)); RefreshStatus(); });
        ChooseFolderCommand = new RelayCommand(ChooseFolder);
        TestFileCommand = new RelayCommand(() => _host.ChooseAndConvertFile());
        _host.StatusChanged += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshStatus);
    }

    private ConversionSettings C => _settings.Current.Conversion;

    private void Commit(string? name)
    {
        OnPropertyChanged(name);
        _commitTimer.Stop();
        _commitTimer.Start();
    }

    public void Flush()
    {
        if (!_commitTimer.IsEnabled) return;
        _commitTimer.Stop();
        _settings.Update(_ => { });
    }

    public void RefreshStatus()
    {
        OnPropertyChanged(nameof(FfmpegStatus));
        OnPropertyChanged(nameof(FfmpegFound));
        OnPropertyChanged(nameof(HookStatus));
        OnPropertyChanged(nameof(Enabled));
    }

    public List<Option<OutputMode>> OutputOptions { get; } = new()
    {
        new(OutputMode.NextToOriginal, "Neben dem Original"),
        new(OutputMode.AskEachTime, "Jedes Mal fragen („Speichern als …“)"),
        new(OutputMode.FixedFolder, "In einem festen Ordner"),
    };

    public List<Option<NameNoteMode>> NoteOptions { get; } = new()
    {
        new(NameNoteMode.Profile, "Profil anhängen"),
        new(NameNoteMode.Custom, "Eigener Vermerk"),
        new(NameNoteMode.None, "Kein Vermerk"),
    };

    public bool Enabled { get => C.Enabled; set { C.Enabled = value; Commit(nameof(Enabled)); } }
    public int HoldMilliseconds { get => C.HoldMilliseconds; set { C.HoldMilliseconds = value; Commit(nameof(HoldMilliseconds)); } }
    public int MinHold => ConversionSettings.MinHoldMilliseconds;
    public int MaxHold => ConversionSettings.MaxHoldMilliseconds;

    public OutputMode OutputMode
    {
        get => C.OutputMode;
        set
        {
            if (value == OutputMode.FixedFolder && string.IsNullOrWhiteSpace(C.OutputFolder) && !ChooseFolderCore())
            {
                OnPropertyChanged(nameof(OutputMode));
                return;
            }
            C.OutputMode = value;
            Commit(nameof(OutputMode));
            OnPropertyChanged(nameof(IsFixedFolder));
        }
    }
    public bool IsFixedFolder => C.OutputMode == OutputMode.FixedFolder;
    public string OutputFolderText => string.IsNullOrWhiteSpace(C.OutputFolder) ? "Kein Ordner gewählt" : C.OutputFolder!;

    public NameNoteMode NameNote
    {
        get => C.NameNote;
        set { C.NameNote = value; Commit(nameof(NameNote)); OnPropertyChanged(nameof(IsCustomNote)); OnPropertyChanged(nameof(ExampleText)); }
    }
    public bool IsCustomNote => C.NameNote == NameNoteMode.Custom;
    public string CustomNote
    {
        get => C.CustomNote;
        set { C.CustomNote = value ?? ""; Commit(nameof(CustomNote)); OnPropertyChanged(nameof(ExampleText)); }
    }
    public string ExampleText
    {
        get
        {
            var profile = new ConversionProfile("small", "Kleine Datei", "720p", true, new EncoderSettings());
            return "Beispiel: Urlaub" + OutputNaming.Note(C.NameNote, C.CustomNote, profile) + ".mp4";
        }
    }

    public bool NotifyWhenDone { get => C.NotifyWhenDone; set { C.NotifyWhenDone = value; Commit(nameof(NotifyWhenDone)); } }
    public bool ShowProgressCard { get => C.ShowProgressCard; set { C.ShowProgressCard = value; Commit(nameof(ShowProgressCard)); } }
    public bool ContextMenuEntry { get => C.ContextMenuEntry; set { C.ContextMenuEntry = value; Commit(nameof(ContextMenuEntry)); } }
    public bool MiddleClickOpensMenu { get => C.MiddleClickOpensMenu; set { C.MiddleClickOpensMenu = value; Commit(nameof(MiddleClickOpensMenu)); } }

    public string? FfmpegPath => C.FfmpegPath;
    public string FfmpegStatus => _host.FfmpegStatusText();
    public bool FfmpegFound => _host.FfmpegFound;
    public string HookStatus => _host.HookStatusText;

    public AsyncRelayCommand DownloadFfmpegCommand { get; }
    public RelayCommand ChooseFfmpegCommand { get; }
    public RelayCommand AutoFfmpegCommand { get; }
    public RelayCommand ChooseFolderCommand { get; }
    public RelayCommand TestFileCommand { get; }

    private void ChooseFfmpeg()
    {
        var dlg = new OpenFileDialog { Title = "ffmpeg.exe wählen", Filter = "ffmpeg.exe|ffmpeg.exe|Programme|*.exe" };
        if (dlg.ShowDialog() != true) return;
        if (!DeskRecall.Conversion.FfmpegLocator.Validate(dlg.FileName, out var reason))
        {
            DeskRecall.Views.MessageDialog.ShowConfirm("Keine gültige ffmpeg.exe",
                "Die gewählte Datei ist kein funktionierendes FFmpeg:\n" + dlg.FileName + "\nGrund: " + reason +
                "\n\nBitte die echte ffmpeg.exe wählen oder „FFmpeg herunterladen“ verwenden.", "OK", null, false, null);
            RefreshStatus();
            return;
        }
        C.FfmpegPath = dlg.FileName;
        Commit(nameof(FfmpegPath));
        RefreshStatus();
    }

    private void ChooseFolder() => ChooseFolderCore();

    private bool ChooseFolderCore()
    {
        var dlg = new OpenFolderDialog { Title = "Zielordner für Umwandlungen wählen" };
        if (dlg.ShowDialog() != true) return false;
        C.OutputFolder = dlg.FolderName;
        C.OutputMode = OutputMode.FixedFolder;
        Commit(nameof(OutputFolderText));
        OnPropertyChanged(nameof(OutputMode));
        OnPropertyChanged(nameof(IsFixedFolder));
        return true;
    }
}
