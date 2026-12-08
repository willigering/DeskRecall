namespace DeskRecall.Conversion;

/// <summary>Deutsche Anzeige von Dateigrößen, z. B. „ca. 8 MB“ oder „Geschätzt: 4–6 MB“.</summary>
public static class SizeFormatter
{
    public const long KiB = 1024;
    public const long MiB = 1024 * 1024;
    public const long GiB = 1024 * 1024 * 1024;

    public static string FormatBytes(long bytes)
    {
        var abs = Math.Abs(bytes);
        if (abs >= GiB) return FormatNumber(bytes / (double)GiB) + " GB";
        if (abs >= MiB) return FormatNumber(bytes / (double)MiB) + " MB";
        if (abs >= KiB) return FormatNumber(bytes / (double)KiB) + " KB";
        return bytes.ToString("0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")) + " B";
    }

    public static string FormatNumber(double value)
    {
        var culture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var abs = Math.Abs(value);
        if (abs >= 10) return Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", culture);
        if (abs >= 1) return Math.Round(value, 1, MidpointRounding.AwayFromZero).ToString("0.#", culture);
        return Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("0.##", culture);
    }
}

public readonly record struct SizeEstimate(long MinBytes, long MaxBytes)
{
    public long MidBytes => (MinBytes + MaxBytes) / 2;
    public bool IsRange => MaxBytes > MinBytes && (MaxBytes - MinBytes) > Math.Max(MinBytes * 0.12, 40 * 1024);

    public string ToDisplayString()
    {
        if (IsRange)
        {
            var unit = SharedUnit(MinBytes, MaxBytes);
            var a = ToUnit(MinBytes, unit);
            var b = ToUnit(MaxBytes, unit);
            return SizeFormatter.FormatNumber(a) + "–" + SizeFormatter.FormatNumber(b) + " " + unit;
        }
        return "ca. " + SizeFormatter.FormatBytes(MidBytes);
    }

    public string ToSummaryString() => "Geschätzt: " + ToDisplayString();


    static string SharedUnit(long min, long max)
    {
        var larger = Math.Max(Math.Abs(min), Math.Abs(max));
        if (larger >= SizeFormatter.GiB) return "GB";
        if (larger >= SizeFormatter.MiB) return "MB";
        if (larger >= SizeFormatter.KiB) return "KB";
        return "B";
    }

    static double ToUnit(long bytes, string unit) => unit switch
    {
        "GB" => bytes / (double)SizeFormatter.GiB,
        "MB" => bytes / (double)SizeFormatter.MiB,
        "KB" => bytes / (double)SizeFormatter.KiB,
        _ => bytes
    };

    static (double Value, string Unit) UnitValue(long bytes)
    {
        var abs = Math.Abs(bytes);
        if (abs >= SizeFormatter.GiB) return (bytes / (double)SizeFormatter.GiB, "GB");
        if (abs >= SizeFormatter.MiB) return (bytes / (double)SizeFormatter.MiB, "MB");
        if (abs >= SizeFormatter.KiB) return (bytes / (double)SizeFormatter.KiB, "KB");
        return (bytes, "B");
    }
}
