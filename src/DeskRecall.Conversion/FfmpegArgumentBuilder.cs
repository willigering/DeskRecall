namespace DeskRecall.Conversion;

public sealed record FfmpegJob(IReadOnlyList<string> Arguments, string OutputPath);

/// <summary>Baut echte ffmpeg-Aufrufe. Führt nichts aus und erfindet keine Parameter.</summary>
public static class FfmpegArgumentBuilder
{
    public static FfmpegJob Build(string inputPath, string outputPath, ConversionProfile profile, OutputFormat format, MediaInfo? info, double? frameAt = null, int? gifHeight = null, int? gifFps = null)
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
            return new FfmpegJob(args, outputPath);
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
            return new FfmpegJob(args, outputPath);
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
            return new FfmpegJob(args, outputPath);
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
        return new FfmpegJob(args, outputPath);
    }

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

/// <summary>Sucht ffmpeg.exe und ffprobe.exe an den dokumentierten Orten, ohne sie mitzuliefern.</summary>
public static class FfmpegLocator
{
    public static FfmpegPaths? Locate(string? configuredPath, string? appDirectory, string? localAppData)
    {
        foreach (var candidate in Candidates(configuredPath, appDirectory, localAppData))
        {
            if (IsFfmpeg(candidate, out var paths)) return paths;
        }
        return null;
    }

    public static IEnumerable<string> Candidates(string? configuredPath, string? appDirectory, string? localAppData)
    {
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            yield return configuredPath;
            if (Directory.Exists(configuredPath))
                yield return Path.Combine(configuredPath, Exe("ffmpeg"));
        }
        if (!string.IsNullOrWhiteSpace(appDirectory))
            yield return Path.Combine(appDirectory, Exe("ffmpeg"));
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            yield return Path.Combine(localAppData, "Convy", "ffmpeg", Exe("ffmpeg"));
            yield return Path.Combine(localAppData, "Convy", Exe("ffmpeg"));
        }
        yield return Exe("ffmpeg");
    }

    static bool IsFfmpeg(string path, out FfmpegPaths paths)
    {
        paths = default!;
        string? ffmpeg = null;
        if (File.Exists(path) && LooksLikeFfmpeg(path)) ffmpeg = path;
        else if (Directory.Exists(path))
        {
            var nested = Path.Combine(path, Exe("ffmpeg"));
            if (File.Exists(nested)) ffmpeg = nested;
        }
        else if (path == Exe("ffmpeg") || path == "ffmpeg")
        {
            var onPath = FindOnPath(Exe("ffmpeg"));
            if (onPath is not null) ffmpeg = onPath;
        }
        if (ffmpeg is null) return false;
        var dir = Path.GetDirectoryName(ffmpeg);
        var probe = dir is null ? null : Path.Combine(dir, Exe("ffprobe"));
        if (probe is not null && !File.Exists(probe)) probe = FindOnPath(Exe("ffprobe"));
        paths = new FfmpegPaths(Path.GetFullPath(ffmpeg), probe is not null && File.Exists(probe) ? Path.GetFullPath(probe) : null);
        return true;
    }

    static bool LooksLikeFfmpeg(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        return name.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase);
    }

    public static string? FindOnPath(string fileName)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(pathEnv)) return null;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim(), fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch (Exception) { /* ungültiger PATH-Eintrag */ }
        }
        return null;
    }

    public static string Exe(string name)
        => OperatingSystem.IsWindows() ? name + ".exe" : name;
}

public sealed record FfmpegPaths(string Ffmpeg, string? Ffprobe);
