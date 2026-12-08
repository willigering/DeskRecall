namespace DeskRecall.Conversion;

/// <summary>Kodierparameter für ein Qualitätsprofil. Nicht gesetzte Felder bleiben unberührt.</summary>
public sealed class EncoderSettings
{
    public int? AudioBitrateKbps { get; init; }
    public int? SampleRate { get; init; }
    public int? AudioBits { get; init; }
    public int? AudioChannels { get; init; }
    public int? FlacCompression { get; init; }

    /// <summary>GIF: Zielgröße als Vielfaches der Original-Videodatei. Auflösung und Bildrate werden schrittweise gesenkt, bis es passt.</summary>
    public double? GifMaxSourceRatio { get; init; }

    public string? VideoCodec { get; init; }
    public int? Crf { get; init; }
    public int? MaxHeight { get; init; }
    public int? Fps { get; init; }
    public string? AudioCodec { get; init; }
    public int? VideoAudioBitrateKbps { get; init; }
    public string? Preset { get; init; }

    public int? ImageQuality { get; init; }
    public int? MaxImageEdge { get; init; }
    public int[]? IcoSizes { get; init; }
    public int? PngCompression { get; init; }

    /// <summary>Probiert Qualität, Farbpalette und Auflösung durch, bis die Datei wirklich kleiner als das Original ist.</summary>
    public bool SmartShrink { get; init; }

    public bool ExportFrame { get; init; }
    public double? FrameAtSeconds { get; init; }
}

public sealed record ConversionProfile(
    string Id,
    string Title,
    string? ParameterTag,
    bool IsReduced,
    EncoderSettings Settings);

public sealed record OutputFormat(
    string Id,
    string Label,
    string Extension,
    CategoryKind Category,
    IReadOnlyList<ConversionProfile> Profiles);

public sealed record ConversionPlan(
    string SourcePath,
    MediaFamily SourceFamily,
    CategoryKind Category,
    OutputFormat Format,
    ConversionProfile Profile,
    string OutputPath,
    double? FrameAtSeconds = null);

/// <summary>Hilfen für Dateinamen und überschreibungsfreie Zielpfade.</summary>
public static class OutputPaths
{
    public static string Suggest(string sourcePath, string newExtension)
    {
        var dir = Path.GetDirectoryName(sourcePath) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(sourcePath);
        var ext = newExtension.StartsWith('.') ? newExtension : "." + newExtension;
        return Path.Combine(dir, name + ext);
    }

    public static bool SamePath(string a, string b)
        => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>Falls Quelle und Ziel identisch wären, wird „_konvertiert“ angehängt.</summary>
    public static string AvoidOverwrite(string sourcePath, string desiredOutput)
    {
        if (!SamePath(sourcePath, desiredOutput)) return desiredOutput;
        var dir = Path.GetDirectoryName(desiredOutput) ?? string.Empty;
        var name = Path.GetFileNameWithoutExtension(desiredOutput);
        var ext = Path.GetExtension(desiredOutput);
        return Path.Combine(dir, name + "_konvertiert" + ext);
    }
}
