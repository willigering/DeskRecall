namespace DeskRecall.Core.Settings;

/// <summary>Farben für die Leiste in der Taskleiste. „system“ übernimmt die Windows-Akzentfarbe.</summary>
public static class StripColors
{
    public const string Windows = "system";
    public const string Custom = "custom";
    public const string DefaultCustomHex = "#8B6CF0";

    public static readonly (string Key, string Label, string Hex)[] Presets =
    {
        (Windows, "Windows-Farbe", ""),
        ("violet", "Violett", "#8B6CF0"),
        ("blue", "Blau", "#3B82F6"),
        ("green", "Grün", "#22C55E"),
        ("orange", "Orange", "#F59E0B"),
        ("red", "Rot", "#EF4444"),
        ("gray", "Grau", "#6B7280"),
        (Custom, "Eigene Farbe", ""),
    };

    /// <summary>Liest „#RRGGBB“ (das # ist optional).</summary>
    public static bool TryParseHex(string? text, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;
        var s = (text ?? "").Trim().TrimStart('#');
        if (s.Length != 6) return false;
        return byte.TryParse(s[..2], System.Globalization.NumberStyles.HexNumber, null, out r)
            && byte.TryParse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out g)
            && byte.TryParse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out b);
    }

    /// <summary>Helle Farben bekommen dunkle Schrift, damit die Nummern lesbar bleiben.</summary>
    public static bool NeedsDarkText(byte r, byte g, byte b) => (0.299 * r + 0.587 * g + 0.114 * b) > 160;
}
