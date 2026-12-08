namespace DeskRecall.Conversion;

/// <summary>Messwerte einer Datei, typischerweise aus ffprobe oder ImageSharp. Fehlende Werte bleiben null.</summary>
public sealed class MediaInfo
{
    public TimeSpan? Duration { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public int? AudioBitrate { get; init; }
    public int? VideoBitrate { get; init; }
    public int? SampleRate { get; init; }
    public int? Channels { get; init; }
    public int? BitDepth { get; init; }
    public double? Fps { get; init; }
    public string? VideoCodec { get; init; }
    public string? AudioCodec { get; init; }
    public long FileSize { get; init; }
    public bool HasVideo { get; init; }
    public bool HasAudio { get; init; }

    public int Pixels => (Width ?? 0) * (Height ?? 0);
}

/// <summary>Liest typische ffprobe-JSON-Ausgaben (ohne ffmpeg selbst aufzurufen).</summary>
public static class FfprobeJsonParser
{
    public static MediaInfo Parse(string json, long fileSize = 0)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var root = doc.RootElement;
        TimeSpan? duration = null;
        int? formatBitrate = null;
        if (root.TryGetProperty("format", out var fmt))
        {
            if (TryGetDouble(fmt, "duration", out var secs) && secs > 0)
                duration = TimeSpan.FromSeconds(secs);
            if (TryGetInt(fmt, "bit_rate", out var br)) formatBitrate = br;
            if (fileSize == 0 && TryGetLong(fmt, "size", out var sz)) fileSize = sz;
        }

        int? width = null, height = null, sampleRate = null, channels = null, bitDepth = null;
        int? audioBitrate = null, videoBitrate = null;
        double? fps = null;
        string? videoCodec = null, audioCodec = null;
        var hasVideo = false;
        var hasAudio = false;

        if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == System.Text.Json.JsonValueKind.Array)
        {
            foreach (var s in streams.EnumerateArray())
            {
                var codecType = s.TryGetProperty("codec_type", out var ct) ? ct.GetString() : null;
                var codecName = s.TryGetProperty("codec_name", out var cn) ? cn.GetString() : null;
                if (codecType == "video")
                {
                    hasVideo = true;
                    videoCodec ??= codecName;
                    if (TryGetInt(s, "width", out var w)) width ??= w;
                    if (TryGetInt(s, "height", out var h)) height ??= h;
                    if (TryGetInt(s, "bit_rate", out var vbr)) videoBitrate ??= vbr;
                    if (s.TryGetProperty("r_frame_rate", out var rfr) && TryParseRatio(rfr.GetString(), out var rate) && rate > 0 && rate < 1000)
                        fps ??= rate;
                    if (s.TryGetProperty("avg_frame_rate", out var afr) && TryParseRatio(afr.GetString(), out var ar) && ar > 0 && ar < 1000)
                        fps ??= ar;
                }
                else if (codecType == "audio")
                {
                    hasAudio = true;
                    audioCodec ??= codecName;
                    if (TryGetInt(s, "sample_rate", out var sr)) sampleRate ??= sr;
                    if (TryGetInt(s, "channels", out var ch)) channels ??= ch;
                    if (TryGetInt(s, "bit_rate", out var abr)) audioBitrate ??= abr;
                    if (TryGetInt(s, "bits_per_raw_sample", out var bd)) bitDepth ??= bd;
                    else if (TryGetInt(s, "bits_per_sample", out var bd2)) bitDepth ??= bd2;
                }
            }
        }

        return new MediaInfo
        {
            Duration = duration,
            Width = width,
            Height = height,
            AudioBitrate = audioBitrate,
            VideoBitrate = videoBitrate ?? (hasVideo ? formatBitrate : null),
            SampleRate = sampleRate,
            Channels = channels,
            BitDepth = bitDepth,
            Fps = fps,
            VideoCodec = videoCodec,
            AudioCodec = audioCodec,
            FileSize = fileSize,
            HasVideo = hasVideo,
            HasAudio = hasAudio
        };
    }

    static bool TryGetDouble(System.Text.Json.JsonElement e, string name, out double value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var p)) return false;
        if (p.ValueKind == System.Text.Json.JsonValueKind.Number) return p.TryGetDouble(out value);
        return p.ValueKind == System.Text.Json.JsonValueKind.String && double.TryParse(p.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    static bool TryGetInt(System.Text.Json.JsonElement e, string name, out int value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var p)) return false;
        if (p.ValueKind == System.Text.Json.JsonValueKind.Number)
        {
            if (p.TryGetInt32(out value)) return true;
            if (p.TryGetInt64(out var l)) { value = (int)Math.Clamp(l, int.MinValue, int.MaxValue); return true; }
        }
        if (p.ValueKind == System.Text.Json.JsonValueKind.String && long.TryParse(p.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var s))
        {
            value = (int)Math.Clamp(s, int.MinValue, int.MaxValue);
            return true;
        }
        return false;
    }

    static bool TryGetLong(System.Text.Json.JsonElement e, string name, out long value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var p)) return false;
        if (p.ValueKind == System.Text.Json.JsonValueKind.Number) return p.TryGetInt64(out value);
        return p.ValueKind == System.Text.Json.JsonValueKind.String && long.TryParse(p.GetString(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    static bool TryParseRatio(string? ratio, out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(ratio)) return false;
        var parts = ratio.Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var a)
            && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var b)
            && b != 0)
        {
            value = a / b;
            return true;
        }
        return double.TryParse(ratio, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value);
    }
}
