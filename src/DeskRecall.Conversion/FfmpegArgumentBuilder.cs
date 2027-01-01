using System.Diagnostics;
using System.Text;

namespace DeskRecall.Conversion;

public sealed record FfmpegJob(IReadOnlyList<string> Arguments, string OutputPath);

/// <summary>Baut echte ffmpeg-Aufrufe. Führt nichts aus und erfindet keine Parameter.</summary>
public static class FfmpegArgumentBuilder
{
    public static FfmpegJob Build(string inputPath, string outputPath, ConversionProfile profile, OutputFormat format, MediaInfo? info, double? frameAt = null, int? gifHeight = null, int? gifFps = null, FfmpegCapabilities? caps = null, bool minimal = false)
    {
        var s = profile.Settings;
        var args = new List<string> { "-hide_banner", "-nostats", "-progress", "pipe:1", "-y" };

        if (s.ExportFrame)
        {
            var at = FrameTimestamp(frameAt ?? s.FrameAtSeconds, info);
            if (at > 0) args.AddRange(["-ss", FormatSeconds(at)]);
            args.AddRange(["-i", inputPath, "-frames:v", "1", "-an"]);
            var vf = ScaleFilter(s.MaxImageEdge, info, allowOdd: format.Id == "jpg" || format.Id == "jpeg" || format.Id == "bmp");
            if (vf is not null) args.AddRange(["-vf", vf]);
            if (format.Id is "jpg" or "jpeg" && s.ImageQuality is int jq)
                args.AddRange(["-q:v", JpegQualityToQscale(jq)]);
            if (format.Id == "webp" && s.ImageQuality is int wq)
                args.AddRange(["-quality", wq.ToString()]);
            args.Add(outputPath);
            return Finish(args, outputPath, profile, format, caps, minimal);
        }

        args.AddRange(["-i", inputPath]);
        if (!s.ExportFrame && format.Category != CategoryKind.Audio && format.Id != "gif")
        {
            args.AddRange(["-map", "0:V:0"]);
            if (!string.IsNullOrWhiteSpace(s.AudioCodec)) args.AddRange(["-map", "0:a:0?"]);
        }

        if (format.Category == CategoryKind.Audio)
        {
            args.Add("-vn");
            BuildAudio(args, format, s);
            args.Add(outputPath);
            return Finish(args, outputPath, profile, format, caps, minimal);
        }

        if (format.Id == "gif")
        {
            var fps = gifFps ?? s.Fps ?? 15;
            var maxH = gifHeight ?? s.MaxHeight ?? 720;
            var colors = maxH <= 360 ? 128 : 256;
            var scale = $"fps={fps},scale=-2:'min({maxH},ih)':flags=lanczos";
            args.AddRange([
                "-vf", $"{scale},split[s0][s1];[s0]palettegen=max_colors={colors}:stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=5:diff_mode=rectangle",
                "-an",
                outputPath
            ]);
            return Finish(args, outputPath, profile, format, caps, minimal);
        }

        // Video
        var codec = s.VideoCodec ?? "libx264";
        args.AddRange(["-c:v", codec]);
        if (s.Crf is int crf)
        {
            args.AddRange(["-crf", crf.ToString()]);
            if (string.Equals(codec, "libvpx-vp9", StringComparison.OrdinalIgnoreCase))
                args.AddRange(["-b:v", "0"]);
        }
        if (!string.IsNullOrWhiteSpace(s.Preset) && !string.Equals(codec, "libvpx-vp9", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["-preset", s.Preset!]);
        if (string.Equals(codec, "libvpx-vp9", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["-row-mt", "1"]);
        var videoFilters = new List<string>();
        if (s.MaxHeight is int mh && mh > 0)
            videoFilters.Add($"scale=-2:'min({mh},ih)'");
        // Gerade Breite und Höhe: ungerade Maße ergeben sonst H.264 im Profil 4:4:4, das viele Abspieler nicht öffnen.
        videoFilters.Add("scale=trunc(iw/2)*2:trunc(ih/2)*2");
        args.AddRange(["-vf", string.Join(",", videoFilters)]);
        // 8 Bit 4:2:0: 10-Bit- und 4:4:4-Quellen ergäben sonst MP4-Dateien, die Windows nicht abspielt.
        args.AddRange(["-pix_fmt", "yuv420p"]);

        if (!string.IsNullOrWhiteSpace(s.AudioCodec))
        {
            args.AddRange(["-c:a", s.AudioCodec!]);
            if (s.VideoAudioBitrateKbps is int abr) args.AddRange(["-b:a", abr + "k"]);
        }
        else args.Add("-an");

        if (string.Equals(codec, "libx265", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["-tag:v", "hvc1"]);
        if (format.Id is "mp4" or "hevc")
            args.AddRange(["-movflags", "+faststart"]);

        args.Add(outputPath);
        return Finish(args, outputPath, profile, format, caps, minimal);
    }


    static FfmpegJob Finish(List<string> args, string outputPath, ConversionProfile profile, OutputFormat format, FfmpegCapabilities? caps, bool minimal)
    {
        if (minimal) MakeMinimal(args, profile, format);
        if (caps is { Known: true }) AdaptToEncoders(args, profile, format, caps);
        return new FfmpegJob(args, outputPath);
    }

    static int IndexOfPair(List<string> args, string key, string? value = null)
    {
        for (var i = 0; i < args.Count - 1; i++)
            if (args[i] == key && (value is null || args[i + 1] == value)) return i;
        return -1;
    }

    static void RemovePair(List<string> args, string key)
    {
        int i;
        while ((i = args.IndexOf(key)) >= 0 && i < args.Count - 1) args.RemoveRange(i, 2);
    }

    static void RemoveFlag(List<string> args, string key) => args.RemoveAll(a => a == key);

    /// <summary>Einfacher, sicherer Aufruf für den zweiten Versuch: ohne Zusatzoptionen, die ältere oder eingeschränkte Builds nicht kennen.</summary>
    static void MakeMinimal(List<string> args, ConversionProfile profile, OutputFormat format)
    {
        // Optionale Stream-Auswahl entfernen (das "?" kennen erst neuere Builds sicher als Teil der Syntax; ohne -map wählt ffmpeg selbst).
        for (var i = args.Count - 2; i >= 0; i--)
            if (args[i] == "-map") args.RemoveRange(i, 2);
        RemovePair(args, "-preset");
        RemovePair(args, "-row-mt");
        RemovePair(args, "-tag:v");
        RemovePair(args, "-quality");
        var crf = IndexOfPair(args, "-crf");
        if (crf >= 0)
        {
            var q = MapCrfToQ(args[crf + 1]);
            args.RemoveRange(crf, 2);
            var b = IndexOfPair(args, "-b:v", "0");
            if (b >= 0) args.RemoveRange(b, 2);
            // Feste Qualitätsstufe statt CRF.
            args.Insert(crf, "-q:v");
            args.Insert(crf + 1, q);
        }
    }

    static string MapCrfToQ(string crf)
    {
        if (!int.TryParse(crf, out var c)) return "5";
        return Math.Clamp((int)Math.Round(c / 6.0), 2, 12).ToString();
    }

    /// <summary>Ersetzt Encoder, die dieses FFmpeg nicht hat, durch vorhandene und entfernt Optionen, die der Ersatz nicht kennt.</summary>
    static void AdaptToEncoders(List<string> args, ConversionProfile profile, OutputFormat format, FfmpegCapabilities caps)
    {
        var ci = IndexOfPair(args, "-c:v");
        if (ci >= 0)
        {
            var codec = args[ci + 1];
            if (!caps.Has(codec))
            {
                string? replacement = codec switch
                {
                    "libx264" => First(caps, "libopenh264", "h264_mf", "mpeg4"),
                    "libx265" => First(caps, "libx264", "libopenh264", "h264_mf", "hevc_mf", "mpeg4"),
                    "libvpx-vp9" => First(caps, "libvpx", "libvpx-vp9"),
                    _ => null
                };
                if (replacement is null && codec == "libvpx-vp9")
                {
                    // Kein VP9-Encoder: CRF und row-mt entfernen, damit die Meldung „Encoder fehlt“ lautet statt „Option not found“.
                    var c0 = IndexOfPair(args, "-crf");
                    if (c0 >= 0) args.RemoveRange(c0, 2);
                    var b0 = IndexOfPair(args, "-b:v", "0");
                    if (b0 >= 0) args.RemoveRange(b0, 2);
                    RemovePair(args, "-row-mt");
                }
                if (replacement is not null)
                {
                    args[ci + 1] = replacement;
                    if (codec == "libx265" && replacement != "libx265") RemovePair(args, "-tag:v");
                    if (replacement is not ("libx264" or "libx265"))
                    {
                        var crf = IndexOfPair(args, "-crf");
                        if (crf >= 0)
                        {
                            var q = MapCrfToQ(args[crf + 1]);
                            args.RemoveRange(crf, 2);
                            var b = IndexOfPair(args, "-b:v", "0");
                            if (b >= 0) args.RemoveRange(b, 2);
                            args.Insert(crf, "-q:v");
                            args.Insert(crf + 1, q);
                        }
                        RemovePair(args, "-preset");
                        RemovePair(args, "-row-mt");
                        if (replacement != "libx265") RemovePair(args, "-tag:v");
                    }
                }
            }
        }

        var ai = IndexOfPair(args, "-c:a");
        if (ai >= 0)
        {
            var codec = args[ai + 1];
            if (!caps.Has(codec))
            {
                string? replacement = codec switch
                {
                    "libmp3lame" => First(caps, "mp3", "libshine"),
                    "libopus" => First(caps, "opus"),
                    "libvorbis" => First(caps, "vorbis"),
                    "aac" => First(caps, "aac_mf"),
                    _ => null
                };
                if (replacement is not null) args[ai + 1] = replacement;
            }
        }

        // Einzelbild als WebP: "-quality" gehört zu libwebp. Ohne libwebp lieber PNG/JPEG-Weg? Dann Option entfernen.
        if (format.Id == "webp" && !caps.Has("libwebp") && !caps.Has("libwebp_anim"))
            RemovePair(args, "-quality");
        if (format.Id == "png" && profile.Settings.ExportFrame && !caps.Has("png") && caps.Has("mjpeg"))
        {
            // Kein PNG-Encoder: geht nicht ohne Formatwechsel. Unverändert lassen, Fehler wird verständlich gemeldet.
        }
    }

    static string? First(FfmpegCapabilities caps, params string[] names)
        => names.FirstOrDefault(n => caps.Encoders.Contains(n));

    static void BuildAudio(List<string> args, OutputFormat format, EncoderSettings s)
    {
        if (format.Id == "mp3")
        {
            args.AddRange(["-c:a", s.AudioCodec ?? "libmp3lame"]);
            if (s.AudioBitrateKbps is int br) args.AddRange(["-b:a", br + "k"]);
            if (s.AudioChannels is int mch) args.AddRange(["-ac", mch.ToString()]);
            return;
        }
        if (format.Id == "wav")
        {
            var bits = s.AudioBits ?? 16;
            var codec = bits >= 24 ? "pcm_s24le" : "pcm_s16le";
            args.AddRange(["-c:a", codec]);
            if (s.SampleRate is int sr) args.AddRange(["-ar", sr.ToString()]);
            if (s.AudioChannels is int ch) args.AddRange(["-ac", ch.ToString()]);
            return;
        }
        if (format.Id == "flac")
        {
            args.AddRange(["-c:a", "flac"]);
            if (s.FlacCompression is int lv) args.AddRange(["-compression_level", lv.ToString()]);
            if (s.SampleRate is int sr) args.AddRange(["-ar", sr.ToString()]);
            if (s.AudioBits is int bits and >= 24) args.AddRange(["-sample_fmt", "s32"]);
            return;
        }
        args.AddRange(["-c:a", s.AudioCodec ?? "copy"]);
        if (s.AudioBitrateKbps is int kbps) args.AddRange(["-b:a", kbps + "k"]);
        if (s.AudioChannels is int channels) args.AddRange(["-ac", channels.ToString()]);
    }

    static double FrameTimestamp(double? requested, MediaInfo? info)
    {
        var duration = info?.Duration?.TotalSeconds ?? 0;
        var want = requested ?? 1.0;
        if (duration <= 0) return Math.Max(0, want);
        if (duration <= 0.2) return 0;
        return Math.Min(want, Math.Max(0, duration - 0.05));
    }

    static string FormatSeconds(double seconds)
        => seconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    static string? ScaleFilter(int? maxEdge, MediaInfo? info, bool allowOdd)
    {
        if (maxEdge is null or <= 0) return null;
        var even = allowOdd ? "" : ":force_original_aspect_ratio=decrease,scale=trunc(iw/2)*2:trunc(ih/2)*2";
        if (string.IsNullOrEmpty(even))
            return $"scale='min({maxEdge},iw)':'min({maxEdge},ih)':force_original_aspect_ratio=decrease";
        return $"scale='min({maxEdge},iw)':'min({maxEdge},ih)':force_original_aspect_ratio=decrease:force_divisible_by=2";
    }

    /// <summary>ffmpeg qscale 2–31, kleiner = besser. Qualität 95 ≈ 2, 80 ≈ 5, 60 ≈ 8.</summary>
    public static string JpegQualityToQscale(int quality)
    {
        var q = Math.Clamp(quality, 1, 100);
        var qs = (int)Math.Round(2 + (100 - q) * 0.29);
        return Math.Clamp(qs, 2, 31).ToString();
    }
}

/// <summary>Sucht ffmpeg.exe und ffprobe.exe an den dokumentierten Orten, ohne sie mitzuliefern.
/// Jeder Kandidat wird gestartet und nur angenommen, wenn er sich als echtes FFmpeg ausweist.</summary>
public static class FfmpegLocator
{
    /// <summary>Protokoll für abgelehnte Kandidaten. Wird von der App gesetzt.</summary>
    public static Action<string>? LogRejected { get; set; }

    static readonly Dictionary<string, (long Ticks, long Length, bool Ok, string Reason, string Version)> Cache = new(StringComparer.OrdinalIgnoreCase);
    static readonly object Gate = new();
    static readonly HashSet<string> Logged = new(StringComparer.OrdinalIgnoreCase);

    public static FfmpegPaths? Locate(string? configuredPath, string? appDirectory, string? localAppData, string? dataDirectory = null)
    {
        foreach (var candidate in Candidates(configuredPath, appDirectory, localAppData, dataDirectory))
        {
            if (IsFfmpeg(candidate, out var paths)) return paths;
        }
        return null;
    }

    public static IEnumerable<string> Candidates(string? configuredPath, string? appDirectory, string? localAppData, string? dataDirectory = null)
    {
        // 1. Vom Nutzer gewählte Datei
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            yield return configuredPath;
            if (Directory.Exists(configuredPath))
                yield return Path.Combine(configuredPath, Exe("ffmpeg"));
        }
        // 2. Von Desk Control selbst geladenes FFmpeg
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            yield return Path.Combine(dataDirectory, "ffmpeg", Exe("ffmpeg"));
            yield return Path.Combine(dataDirectory, Exe("ffmpeg"));
        }
        // 3. Neben der Programmdatei
        if (!string.IsNullOrWhiteSpace(appDirectory))
        {
            yield return Path.Combine(appDirectory, Exe("ffmpeg"));
            yield return Path.Combine(appDirectory, "ffmpeg", Exe("ffmpeg"));
        }
        // 4. Früheres Convy
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            yield return Path.Combine(localAppData, "Convy", "ffmpeg", Exe("ffmpeg"));
            yield return Path.Combine(localAppData, "Convy", Exe("ffmpeg"));
        }
        // 5. PATH, ohne Python-Scripts-Ordner
        foreach (var hit in AllOnPath(Exe("ffmpeg")))
            yield return hit;
        // 6. Weitere bekannte Orte, kein Durchsuchen der ganzen Festplatte
        foreach (var known in KnownLocations())
            yield return known;
    }

    static IEnumerable<string> KnownLocations()
    {
        var list = new List<string>();
        void Add(string? root, params string[] parts)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            try { list.Add(Path.Combine(new[] { root }.Concat(parts).ToArray())); } catch { }
        }
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        foreach (var root in new[] { pf, pf86 })
        {
            Add(root, "ffmpeg", "bin", Exe("ffmpeg"));
            Add(root, "ffmpeg", Exe("ffmpeg"));
        }
        Add(local, "Microsoft", "WinGet", "Links", Exe("ffmpeg"));
        Add(programData, "chocolatey", "bin", Exe("ffmpeg"));
        Add(profile, "scoop", "shims", Exe("ffmpeg"));
        Add(local, "Programs", "ffmpeg", "bin", Exe("ffmpeg"));
        return list;
    }

    /// <summary>True, wenn der Ordner ein Python-Scripts-Ordner oder ein pip-Starter-Ordner ist.</summary>
    public static bool IsPythonScriptsFolder(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return false;
        var parts = directory.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (parts[i].Equals("Scripts", StringComparison.OrdinalIgnoreCase) &&
                parts.Take(i).Any(p => p.StartsWith("Python", StringComparison.OrdinalIgnoreCase) || p.Equals("pipx", StringComparison.OrdinalIgnoreCase) || p.StartsWith("venv", StringComparison.OrdinalIgnoreCase) || p.Equals(".venv", StringComparison.OrdinalIgnoreCase)))
                return true;
            if (parts[i].Equals("site-packages", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    static bool IsFfmpeg(string path, out FfmpegPaths paths)
    {
        paths = default!;
        string? ffmpeg = null;
        var fromPath = false;
        if (File.Exists(path) && LooksLikeFfmpeg(path)) ffmpeg = path;
        else if (Directory.Exists(path))
        {
            var nested = Path.Combine(path, Exe("ffmpeg"));
            if (File.Exists(nested)) ffmpeg = nested;
        }
        if (ffmpeg is null) return false;
        fromPath = path == Exe("ffmpeg");
        _ = fromPath;
        if (!Validate(ffmpeg, out _)) return false;
        var dir = Path.GetDirectoryName(ffmpeg);
        var probe = dir is null ? null : Path.Combine(dir, Exe("ffprobe"));
        if (probe is null || !File.Exists(probe) || !ValidateProbe(probe))
        {
            probe = null;
            foreach (var hit in AllOnPath(Exe("ffprobe")))
            {
                if (IsPythonScriptsFolder(Path.GetDirectoryName(hit))) continue;
                if (ValidateProbe(hit)) { probe = hit; break; }
            }
        }
        paths = new FfmpegPaths(Path.GetFullPath(ffmpeg), probe is not null ? Path.GetFullPath(probe) : null);
        return true;
    }

    /// <summary>Startet den Kandidaten mit -version und -encoders. Nur echtes FFmpeg wird angenommen.</summary>
    public static bool Validate(string path, out string reason) => ValidateCore(path, "ffmpeg", out reason);

    public static bool ValidateProbe(string path) => ValidateCore(path, "ffprobe", out _);

    static bool ValidateCore(string path, string tool, out string reason)
    {
        reason = "";
        string full;
        long ticks, length;
        try
        {
            full = Path.GetFullPath(path);
            var fi = new FileInfo(full);
            if (!fi.Exists) { reason = "Datei fehlt"; return false; }
            ticks = fi.LastWriteTimeUtc.Ticks;
            length = fi.Length;
        }
        catch (Exception ex) { reason = "nicht lesbar: " + ex.Message; return false; }

        lock (Gate)
        {
            if (Cache.TryGetValue(full, out var c) && c.Ticks == ticks && c.Length == length)
            {
                reason = c.Reason;
                return c.Ok;
            }
        }

        var ok = false;
        var version = "";
        try
        {
            var (started, exit, output) = Run(full, ["-hide_banner", "-version"], 5000);
            if (!started) reason = "ließ sich nicht starten";
            else if (output is null) reason = "hat bei -version nicht rechtzeitig geantwortet";
            else
            {
                var first = output.TrimStart('\uFEFF', ' ', '\r', '\n', '\t');
                if (!first.StartsWith(tool + " version", StringComparison.OrdinalIgnoreCase))
                {
                    var snippet = first.Replace('\r', ' ').Replace('\n', ' ').Trim();
                    if (snippet.Length > 120) snippet = snippet[..120];
                    reason = "Ausgabe von -version beginnt nicht mit \"" + tool + " version\"" + (snippet.Length > 0 ? " (Ausgabe: " + snippet + ")" : " (keine Ausgabe, Code " + exit + ")");
                }
                else
                {
                    var parts = first.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3) version = parts[2];
                    if (tool == "ffprobe") ok = true;
                    else
                    {
                        var (s2, _, enc) = Run(full, ["-hide_banner", "-encoders"], 8000);
                        if (!s2 || enc is null) reason = "-encoders hat nicht rechtzeitig geantwortet";
                        else if (!enc.Contains("Encoders:", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(enc, @"(?m)^\s*[VAS][F.][S.][X.][B.][D.]\s+\S+"))
                            reason = "-encoders liefert keine Encoderliste";
                        else ok = true;
                    }
                }
            }
        }
        catch (Exception ex) { reason = "Prüfung fehlgeschlagen: " + ex.Message; }

        lock (Gate) Cache[full] = (ticks, length, ok, reason, version);
        if (!ok)
        {
            bool first;
            lock (Gate) first = Logged.Add(full + "|" + ticks + "|" + reason);
            if (first) { try { LogRejected?.Invoke("FFmpeg-Kandidat abgelehnt: " + full + " – " + reason); } catch { } }
        }
        return ok;
    }

    /// <summary>Version des geprüften FFmpeg, leer wenn unbekannt.</summary>
    public static string VersionOf(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            lock (Gate) if (Cache.TryGetValue(full, out var c)) return c.Version;
        }
        catch { }
        return "";
    }

    public static void ClearCache()
    {
        lock (Gate) { Cache.Clear(); Logged.Clear(); }
    }

    /// <summary>Startet, liefert (gestartet, Exitcode, Ausgabe) oder (true, -1, null) bei Zeitüberschreitung.</summary>
    static (bool Started, int Exit, string? Output) Run(string exe, string[] args, int timeoutMs)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process? p;
        try { p = Process.Start(psi); }
        catch { return (false, -1, null); }
        if (p is null) return (false, -1, null);
        using (p)
        {
            try { p.StandardInput.Close(); } catch { }
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs))
            {
                try { p.Kill(true); } catch { }
                return (true, -1, null);
            }
            try { p.WaitForExit(); } catch { }
            return (true, p.ExitCode, o.GetAwaiter().GetResult() + "\n" + e.GetAwaiter().GetResult());
        }
    }

    static bool LooksLikeFfmpeg(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase);
    }

    public static string? FindOnPath(string fileName) => AllOnPath(fileName).FirstOrDefault();

    /// <summary>Alle Treffer im PATH in Reihenfolge, Python-Scripts-Ordner ausgelassen.</summary>
    public static IEnumerable<string> AllOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) yield break;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate;
            string clean;
            try
            {
                clean = dir.Trim().Trim('"');
                if (IsPythonScriptsFolder(clean))
                {
                    var skipped = Path.Combine(clean, fileName);
                    if (File.Exists(skipped))
                    {
                        bool first;
                        lock (Gate) first = Logged.Add("skip|" + skipped);
                        if (first) { try { LogRejected?.Invoke("FFmpeg-Kandidat übersprungen: " + skipped + " – liegt in einem Python-Scripts-Ordner (oft ein pip-Starter, kein echtes FFmpeg)"); } catch { } }
                    }
                    continue;
                }
                candidate = Path.Combine(clean, fileName);
                if (!File.Exists(candidate)) continue;
            }
            catch (Exception) { continue; /* ungültiger PATH-Eintrag */ }
            if (seen.Add(candidate)) yield return candidate;
        }
    }

    public static string Exe(string name)
        => OperatingSystem.IsWindows() ? name + ".exe" : name;
}

public sealed record FfmpegPaths(string Ffmpeg, string? Ffprobe);
