namespace DeskRecall.Conversion;

/// <summary>Übersetzt Fehler der Umwandlung in kurze deutsche Meldungen.</summary>
public static class ConversionErrors
{
    public const string FfmpegMissing =
        "FFmpeg wurde nicht gefunden. Für Video und Audio braucht Desk Control FFmpeg. Du kannst es unter Einstellungen → Umwandeln herunterladen oder dort eine vorhandene ffmpeg.exe auswählen. Bilder funktionieren ohne FFmpeg.";

    public static string FromFfmpeg(string err, ConversionPlan plan)
    {
        var e = err ?? string.Empty;
        if (e.Contains("does not contain any stream", StringComparison.OrdinalIgnoreCase) ||
            e.Contains("matches no streams", StringComparison.OrdinalIgnoreCase))
        {
            if (plan.Category == CategoryKind.Audio)
                return "Diese Datei hat keine Tonspur. Daraus lässt sich keine Audiodatei erstellen.";
            return "In dieser Datei wurde kein passender Video- oder Toninhalt gefunden.";
        }
        if (e.Contains("Unknown encoder", StringComparison.OrdinalIgnoreCase))
            return "Das verwendete FFmpeg kann dieses Format nicht erzeugen (ein Encoder fehlt). Bitte unter Einstellungen → Umwandeln ein vollständiges FFmpeg herunterladen.";
        if (e.Contains("Invalid data found", StringComparison.OrdinalIgnoreCase) ||
            e.Contains("moov atom not found", StringComparison.OrdinalIgnoreCase))
            return "Die Datei konnte nicht gelesen werden. Sie ist beschädigt oder hat ein unbekanntes Format.";
        if (e.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
            return "Kein Zugriff auf die Datei oder den Zielordner.";
        if (e.Contains("No space left", StringComparison.OrdinalIgnoreCase))
            return "Auf dem Laufwerk ist kein Platz mehr frei.";
        if (e.Contains("Nothing was written", StringComparison.OrdinalIgnoreCase) ||
            e.Contains("nothing was encoded", StringComparison.OrdinalIgnoreCase))
            return "Es wurde nichts umgewandelt. Die Datei ist vielleicht zu kurz oder leer.";
        return string.IsNullOrWhiteSpace(e)
            ? "Die Umwandlung ist fehlgeschlagen."
            : "Die Umwandlung ist fehlgeschlagen. " + e;
    }

    public static string FromException(Exception ex)
    {
        switch (ex)
        {
            case FileNotFoundException:
                return "Die Datei wurde nicht gefunden. Vielleicht wurde sie verschoben oder gelöscht.";
            case UnauthorizedAccessException:
                return "Kein Zugriff auf die Datei oder den Zielordner. Prüfe, ob der Ordner schreibgeschützt ist.";
            case DirectoryNotFoundException:
                return "Der Zielordner wurde nicht gefunden. Prüfe den Speicherort unter Einstellungen → Umwandeln.";
            case IOException io when io.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase) || io.Message.Contains("verwendet", StringComparison.OrdinalIgnoreCase):
                return "Die Datei wird gerade von einem anderen Programm benutzt. Schließe es und versuche es noch einmal.";
            case IOException io when io.Message.Contains("disk", StringComparison.OrdinalIgnoreCase) || io.HResult == unchecked((int)0x80070070):
                return "Auf dem Laufwerk ist kein Platz mehr frei.";
            case SixLabors.ImageSharp.UnknownImageFormatException:
                return "Dieses Bild konnte nicht gelesen werden. Es ist beschädigt oder hat ein unbekanntes Format.";
            case InvalidDataException:
                return ex.Message;
            case NotSupportedException:
                return ex.Message;
            case OutOfMemoryException:
                return "Das Bild ist zu groß für den verfügbaren Speicher.";
            case InvalidOperationException:
                return ex.Message;
            default:
                return "Die Umwandlung ist fehlgeschlagen. " + ex.Message;
        }
    }
}
