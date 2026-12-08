using System.Text;
using DeskRecall.Core.Settings;

namespace DeskRecall.Conversion;

/// <summary>Zielpfad neben dem Original, mit kurzem Vermerk im Namen und ohne Überschreiben.</summary>
public static class OutputNaming
{
    public static string Slug(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var raw in text.Trim().ToLowerInvariant())
        {
            var c = raw;
            switch (c)
            {
                case 'ä': sb.Append("ae"); continue;
                case 'ö': sb.Append("oe"); continue;
                case 'ü': sb.Append("ue"); continue;
                case 'ß': sb.Append("ss"); continue;
            }
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        return sb.ToString().Trim('-');
    }

    /// <summary>Der Vermerk, z. B. „_kleine-datei-720p“. Leer, wenn abgeschaltet.</summary>
    public static string Note(NameNoteMode mode, string? customNote, ConversionProfile profile)
    {
        switch (mode)
        {
            case NameNoteMode.None:
                return string.Empty;
            case NameNoteMode.Custom:
                return CleanFileNamePart(customNote);
            default:
                var title = Slug(profile.Title);
                var tag = Slug(profile.ParameterTag);
                var note = tag.Length > 0 ? title + "-" + tag : title;
                return note.Length == 0 ? string.Empty : "_" + note;
        }
    }

    public static string CleanFileNamePart(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var invalid = Path.GetInvalidFileNameChars();
        var sb = new StringBuilder();
        foreach (var c in text) if (Array.IndexOf(invalid, c) < 0) sb.Append(c);
        return sb.ToString();
    }

    public static string BuildPath(string sourcePath, OutputFormat format, ConversionProfile profile, ConversionSettings settings)
    {
        var dir = settings.OutputMode == OutputMode.FixedFolder && !string.IsNullOrWhiteSpace(settings.OutputFolder)
            ? settings.OutputFolder!
            : Path.GetDirectoryName(sourcePath) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(sourcePath);
        var ext = format.Extension.StartsWith('.') ? format.Extension : "." + format.Extension;
        var note = Note(settings.NameNote, settings.CustomNote, profile);
        return Unique(Path.Combine(dir, name + note + ext), sourcePath);
    }

    /// <summary>Hängt bei Bedarf „ (2)“, „ (3)“ … an. Das Original zählt immer als belegt.</summary>
    public static string Unique(string desired, string? sourcePath = null)
    {
        bool Taken(string p) => File.Exists(p) || Directory.Exists(p) || (sourcePath is not null && OutputPaths.SamePath(sourcePath, p));
        if (!Taken(desired)) return desired;
        var dir = Path.GetDirectoryName(desired) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        for (var i = 2; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!Taken(candidate)) return candidate;
        }
        return Path.Combine(dir, $"{stem} ({Guid.NewGuid():N}){ext}");
    }
}
