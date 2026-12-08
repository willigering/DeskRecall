namespace DeskRecall.Conversion;

/// <summary>Parst die Schlüssel/Wert-Ausgabe von ffmpeg <c>-progress pipe:1</c>.</summary>
public sealed class FfmpegProgressParser
{
    readonly TimeSpan? _duration;
    readonly System.Text.StringBuilder _buffer = new();

    public FfmpegProgressParser(TimeSpan? duration = null) => _duration = duration;

    public TimeSpan? OutTime { get; private set; }
    public long? TotalSize { get; private set; }
    public double? Fps { get; private set; }
    public bool IsFinished { get; private set; }

    /// <summary>0–1, wenn Dauer und Ausgabezeit bekannt sind.</summary>
    public double? Fraction
    {
        get
        {
            if (IsFinished) return 1;
            if (_duration is null || _duration.Value <= TimeSpan.Zero || OutTime is null) return null;
            var f = OutTime.Value.TotalSeconds / _duration.Value.TotalSeconds;
            return Math.Clamp(f, 0, 0.995);
        }
    }

    public void Feed(string chunk)
    {
        if (string.IsNullOrEmpty(chunk)) return;
        _buffer.Append(chunk);
        DrainLines(completeOnly: true);
    }

    public void FeedLine(string line) => ApplyLine(line.TrimEnd('\r'));

    public void Flush() => DrainLines(completeOnly: false);

    void DrainLines(bool completeOnly)
    {
        var text = _buffer.ToString();
        var start = 0;
        while (true)
        {
            var nl = text.IndexOf('\n', start);
            if (nl < 0)
            {
                if (!completeOnly && start < text.Length) ApplyLine(text[start..]);
                _buffer.Clear();
                if (nl < 0 && start < text.Length && completeOnly) _buffer.Append(text[start..]);
                return;
            }
            ApplyLine(text[start..nl].TrimEnd('\r'));
            start = nl + 1;
        }
    }

    void ApplyLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        var eq = line.IndexOf('=');
        if (eq <= 0) return;
        var key = line[..eq].Trim();
        var value = line[(eq + 1)..].Trim();
        switch (key)
        {
            case "out_time_ms":
                if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var ms) && ms >= 0)
                    OutTime = TimeSpan.FromMilliseconds(ms / 1000.0); // ffmpeg gibt Mikrosekunden unter diesem Schlüssel aus
                break;
            case "out_time_us":
                if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var us) && us >= 0)
                    OutTime = TimeSpan.FromMilliseconds(us / 1000.0);
                break;
            case "out_time":
                if (TimeSpan.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var ts))
                    OutTime = ts;
                break;
            case "total_size":
                if (long.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var size) && size >= 0)
                    TotalSize = size;
                break;
            case "fps":
                if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var fps))
                    Fps = fps;
                break;
            case "progress":
                if (string.Equals(value, "end", StringComparison.OrdinalIgnoreCase))
                    IsFinished = true;
                break;
        }
    }
}
