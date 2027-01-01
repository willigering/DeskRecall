using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskRecall.Conversion;

/// <summary>
/// Was das gefundene FFmpeg kann: Version, Pfad und vorhandene Encoder.
/// Wird je ffmpeg.exe einmal ermittelt und zwischengespeichert.
/// </summary>
public sealed class FfmpegCapabilities
{
    static readonly Dictionary<string, FfmpegCapabilities> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object Gate = new();

    public string Path { get; }
    public string Version { get; }
    public IReadOnlySet<string> Encoders { get; }
    public bool Known => Encoders.Count > 0;

    FfmpegCapabilities(string path, string version, HashSet<string> encoders)
    {
        Path = path;
        Version = version;
        Encoders = encoders;
    }

    public bool Has(string encoder) => !Known || Encoders.Contains(encoder);

    public string Describe()
        => "FFmpeg " + (string.IsNullOrWhiteSpace(Version) ? "(Version unbekannt)" : Version) + " (" + Path + ")";

    public static FfmpegCapabilities Get(string ffmpegPath)
    {
        string key;
        try { key = System.IO.Path.GetFullPath(ffmpegPath) + "|" + File.GetLastWriteTimeUtc(ffmpegPath).Ticks; }
        catch { key = ffmpegPath; }
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
        }
        var version = "";
        var encoders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var v = Run(ffmpegPath, ["-hide_banner", "-version"]);
            var m = Regex.Match(v, @"ffmpeg version (\S+)");
            if (m.Success) version = m.Groups[1].Value;
            var e = Run(ffmpegPath, ["-hide_banner", "-encoders"]);
            foreach (var line in e.Split('\n'))
            {
                var mm = Regex.Match(line, @"^\s*[VAS][F.][S.][X.][B.][D.]\s+(\S+)");
                if (mm.Success) encoders.Add(mm.Groups[1].Value);
            }
        }
        catch { }
        var caps = new FfmpegCapabilities(ffmpegPath, version, encoders);
        lock (Gate) Cache[key] = caps;
        return caps;
    }

    /// <summary>Für Tests: Fähigkeiten ohne Aufruf von ffmpeg.</summary>
    public static FfmpegCapabilities FromList(string path, string version, IEnumerable<string> encoders)
        => new(path, version, new HashSet<string>(encoders, StringComparer.OrdinalIgnoreCase));

    static string Run(string exe, string[] args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        if (p is null) return "";
        var o = p.StandardOutput.ReadToEndAsync();
        var e = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(15_000)) { try { p.Kill(true); } catch { } return ""; }
        return o.GetAwaiter().GetResult() + "\n" + e.GetAwaiter().GetResult();
    }
}
