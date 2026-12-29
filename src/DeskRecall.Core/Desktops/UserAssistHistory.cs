using System.Text;

namespace DeskRecall.Core.Desktops;

/// <summary>Ein Eintrag aus der lokalen Windows-Startverlaufsliste (UserAssist).</summary>
public sealed record LaunchHistoryEntry(string Path, int RunCount, DateTime LastUsed);

/// <summary>
/// Liest die lokale Startverlaufsliste von Windows (HKCU\...\Explorer\UserAssist) nur lesend.
/// Die Namen sind ROT13-kodiert. Alles bleibt lokal, wird nicht protokolliert und Fehler führen nur zur nächsten Quelle.
/// </summary>
public static class UserAssistHistory
{
    public const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist";

    public static string Rot13(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is >= 'a' and <= 'z') sb.Append((char)('a' + (c - 'a' + 13) % 26));
            else if (c is >= 'A' and <= 'Z') sb.Append((char)('A' + (c - 'A' + 13) % 26));
            else sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Laufzahl und letzte Nutzung aus dem Wert (Windows 7 und neuer: 72 Byte). Null, wenn unlesbar.</summary>
    public static (int Count, DateTime LastUsed)? ParseValue(byte[]? data)
    {
        if (data is null || data.Length < 68) return null;
        var count = BitConverter.ToInt32(data, 4);
        if (count <= 0) return null;
        // Windows zählt ab 5; die relative Reihenfolge bleibt gleich.
        if (count > 5) count -= 5;
        DateTime last = DateTime.MinValue;
        try
        {
            var ft = BitConverter.ToInt64(data, 60);
            if (ft > 0) last = DateTime.FromFileTimeUtc(ft);
        }
        catch { }
        return (count, last);
    }

    /// <summary>Dekodiert einen Wertnamen zu einem Pfad. Null für Einträge, die kein Programm sind.</summary>
    public static string? DecodeName(string valueName, Func<string, string?> expandFolder, Func<string, string> expandEnvironment)
    {
        if (string.IsNullOrWhiteSpace(valueName)) return null;
        var name = Rot13(valueName).Trim();
        if (name.StartsWith("UEME_", StringComparison.OrdinalIgnoreCase)) return null;
        if (name.StartsWith('{'))
        {
            var end = name.IndexOf('}');
            if (end < 0) return null;
            var guid = name[..(end + 1)];
            var rest = name[(end + 1)..].TrimStart('\\');
            var folder = expandFolder(guid);
            if (string.IsNullOrWhiteSpace(folder)) return null;
            name = rest.Length == 0 ? folder : Path.Combine(folder, rest);
        }
        try { name = expandEnvironment(name); } catch { }
        return name.Length == 0 ? null : name;
    }

    /// <summary>Bekannte Ordner-GUIDs, die UserAssist in Namen verwendet.</summary>
    public static string? KnownFolder(string guid) => guid.ToUpperInvariant() switch
    {
        "{6D809377-6AF0-444B-8957-A3773F02200E}" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        "{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}" => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
        "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}" => Environment.GetFolderPath(Environment.SpecialFolder.System),
        "{D65231B0-B2F1-4857-A4CE-A8E7C6EA7D27}" => Environment.GetFolderPath(Environment.SpecialFolder.SystemX86),
        "{F38BF404-1D43-42F2-9305-67DE0B28FC23}" => Environment.GetFolderPath(Environment.SpecialFolder.Windows),
        "{B4BFCC3A-DB2C-424C-B029-7FE99A87C641}" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        "{5E6C858F-0E22-4760-9AFE-EA3317B67173}" => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        _ => null,
    };
}
