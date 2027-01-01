using System.Text.Json;
using System.Text.Json.Serialization;

namespace DeskRecall.Core.Settings;

/// <summary>Wohin eine Umwandlung gespeichert wird.</summary>
public enum OutputMode { NextToOriginal, AskEachTime, FixedFolder }

/// <summary>Kurzer Vermerk im Dateinamen der Umwandlung.</summary>
public enum NameNoteMode { Profile, Custom, None }

/// <summary>Einstellungen der eingebauten Datei-Umwandlung (früher das eigene Programm „Convy“).</summary>
public sealed class ConversionSettings
{
    public const int DefaultHoldMilliseconds = 500;
    public const int MinHoldMilliseconds = 350;
    public const int MaxHoldMilliseconds = 800;
    public const string DefaultCustomNote = "_umgewandelt";

    /// <summary>Datei gedrückt halten öffnet das Umwandeln-Menü. Aus = pausiert.</summary>
    public bool Enabled { get; set; } = true;
    public int HoldMilliseconds { get; set; } = DefaultHoldMilliseconds;
    /// <summary>Eigener Pfad zu ffmpeg.exe. Leer = automatisch suchen.</summary>
    public string? FfmpegPath { get; set; }
    public OutputMode OutputMode { get; set; } = OutputMode.NextToOriginal;
    public string? OutputFolder { get; set; }
    public NameNoteMode NameNote { get; set; } = NameNoteMode.Profile;
    public string CustomNote { get; set; } = DefaultCustomNote;
    /// <summary>Kurzer Ton nach Abschluss (keine Windows-Benachrichtigung).</summary>
    public bool NotifyWhenDone { get; set; } = true;
    /// <summary>Kleine Fortschrittskarte mit „Abbrechen“ bei längeren Umwandlungen.</summary>
    public bool ShowProgressCard { get; set; } = true;
    /// <summary>Rechtsklick-Eintrag „Mit Desk Control umwandeln“ (nur für den eigenen Benutzer).</summary>
    public bool ContextMenuEntry { get; set; } = true;
    /// <summary>Mittelklick auf eine Datei im Explorer oder auf dem Desktop öffnet das Umwandeln-Menü.</summary>
    public bool MiddleClickOpensMenu { get; set; } = true;
    /// <summary>Einstellungen eines früher installierten Convy wurden einmalig übernommen.</summary>
    public bool ConvyImportDone { get; set; }

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    public void Normalize()
    {
        HoldMilliseconds = Math.Clamp(HoldMilliseconds, MinHoldMilliseconds, MaxHoldMilliseconds);
        if (string.IsNullOrWhiteSpace(FfmpegPath)) FfmpegPath = null;
        if (string.IsNullOrWhiteSpace(OutputFolder)) OutputFolder = null;
        CustomNote ??= DefaultCustomNote;
        if (!Enum.IsDefined(OutputMode)) OutputMode = OutputMode.NextToOriginal;
        if (!Enum.IsDefined(NameNote)) NameNote = NameNoteMode.Profile;
        if (OutputMode == OutputMode.FixedFolder && OutputFolder is null) OutputMode = OutputMode.NextToOriginal;
    }
}
