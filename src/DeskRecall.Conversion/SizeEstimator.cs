namespace DeskRecall.Conversion;

/// <summary>
/// Schätzt die Ausgabegröße anhand echter Mediendaten (Dauer, Abmessungen, Zielbitrate).
/// Liefert null, wenn keine belastbare Rechnung möglich ist – niemals eine erfundene Zahl.
/// </summary>
public static class SizeEstimator
{
    public static SizeEstimate? Estimate(ConversionPlan plan, MediaInfo? info)
        => Estimate(plan.Format, plan.Profile, plan.SourceFamily, info);

    public static SizeEstimate? Estimate(OutputFormat format, ConversionProfile profile, MediaFamily family, MediaInfo? info)
    {
        var s = profile.Settings;
        if (s.ExportFrame) return EstimateFrame(format.Id, s, info);
        if (format.Category == CategoryKind.Audio) return EstimateAudio(format.Id, s, info);
        if (format.Category == CategoryKind.Video) return EstimateVideo(format.Id, s, info);
        if (format.Category == CategoryKind.Image) return EstimateImage(format.Id, s, info);
        return null;
    }

    static SizeEstimate? EstimateAudio(string formatId, EncoderSettings s, MediaInfo? info)
    {
        var duration = info?.Duration?.TotalSeconds;
        if (duration is null or <= 0) return null;
        var sec = duration.Value;

        if (formatId == "mp3" || formatId == "ogg" || formatId == "m4a" || formatId == "aac" || formatId == "opus")
        {
            var kbps = s.AudioBitrateKbps ?? 192;
            var bytes = (long)(kbps * 1000.0 / 8.0 * sec) + 1024;
            // sehr geringe Unsicherheit durch Header/Padding
            return Tight(bytes, 0.03, 4096);
        }

        if (formatId == "wav")
        {
            var rate = s.SampleRate ?? info?.SampleRate ?? 44100;
            var bits = s.AudioBits ?? info?.BitDepth ?? 16;
            var ch = s.AudioChannels ?? info?.Channels ?? 2;
            var bytes = 44L + (long)(rate * (bits / 8.0) * ch * sec);
            return Tight(bytes, 0.01, 64);
        }

        if (formatId == "flac")
        {
            var rate = s.SampleRate ?? info?.SampleRate ?? 44100;
            var bits = s.AudioBits ?? info?.BitDepth ?? 16;
            var ch = s.AudioChannels ?? info?.Channels ?? 2;
            var wav = 44L + (long)(rate * (bits / 8.0) * ch * sec);
            // typische FLAC-Kompression etwa 40–70 % einer WAV
            return new SizeEstimate((long)(wav * 0.40), (long)(wav * 0.70));
        }

        return null;
    }

    static SizeEstimate? EstimateVideo(string formatId, EncoderSettings s, MediaInfo? info)
    {
        var duration = info?.Duration?.TotalSeconds;
        if (duration is null or <= 0) return null;
        var sec = duration.Value;
        var srcH = info?.Height ?? 1080;
        var outH = s.MaxHeight is int mh && mh > 0 ? Math.Min(srcH, mh) : srcH;
        if (outH <= 0) outH = 1080;
        var fps = s.Fps ?? info?.Fps ?? 30;
        var pixels = (info?.Width is int sw && info?.Height is int sh && sh > 0)
            ? (long)sw * sh * outH / sh
            : 16L * outH * outH / 9;

        if (formatId == "gif")
        {
            // grobe, bewusst breite Spanne: GIF ist stark inhaltsabhängig
            var bppMin = 0.08;
            var bppMax = 0.45;
            var frames = fps * sec;
            var min = (long)(pixels * frames * bppMin);
            var max = (long)(pixels * frames * bppMax);
            if (s.GifMaxSourceRatio is double ratio && info?.FileSize > 0)
            {
                // Obergrenze ist das Budget relativ zum Video; Auflösung/Bildrate werden beim Umwandeln dafür angepasst.
                var cap = (long)(info.FileSize * ratio);
                max = Math.Min(max, cap);
                min = Math.Min(min, (long)(cap * 0.5));
            }
            return new SizeEstimate(Math.Max(4096, min), Math.Max(min + 4096, max));
        }

        // CRF-Schätzung in Bit/s, plus Audio
        var videoBps = CrfToBitsPerSecond(s.VideoCodec, s.Crf ?? 23, outH, fps);
        var audioBps = (s.VideoAudioBitrateKbps ?? 160) * 1000.0;
        var bytes = (long)((videoBps + audioBps) / 8.0 * sec) + 32_000;
        // CRF schwankt je nach Inhalt typischerweise ±35 %
        return new SizeEstimate((long)(bytes * 0.65), (long)(bytes * 1.35));
    }

    static double CrfToBitsPerSecond(string? codec, int crf, int height, double fps)
    {
        // Empirische Ankerwerte für 30 fps, skaliert nach Pixelzahl und Bildrate.
        var pixels = 16.0 / 9.0 * height * height;
        var pixelFactor = pixels / (1920.0 * 1080.0);
        var fpsFactor = Math.Clamp(fps / 30.0, 0.25, 2.5);
        double hd1080Bps;
        var vp9 = string.Equals(codec, "libvpx-vp9", StringComparison.OrdinalIgnoreCase);
        var hevc = string.Equals(codec, "libx265", StringComparison.OrdinalIgnoreCase);
        if (hevc) crf -= 5; // x265 erreicht bei etwa 5 höherem CRF dieselbe Qualität
        if (vp9)
        {
            hd1080Bps = crf switch
            {
                <= 25 => 6_500_000,
                <= 32 => 3_200_000,
                <= 36 => 1_800_000,
                _ => 1_000_000
            };
        }
        else
        {
            hd1080Bps = crf switch
            {
                <= 18 => 12_000_000,
                <= 20 => 8_000_000,
                <= 23 => 5_000_000,
                <= 26 => 3_000_000,
                <= 30 => 1_800_000,
                _ => 1_100_000
            };
        }
        return hd1080Bps * pixelFactor * fpsFactor * (hevc ? 0.7 : 1.0);
    }

    static SizeEstimate? EstimateFrame(string formatId, EncoderSettings s, MediaInfo? info)
    {
        var w = info?.Width;
        var h = info?.Height;
        if (w is null or <= 0 || h is null or <= 0) return null;
        return EstimateImageFromPixels(formatId, s, w.Value, h.Value);
    }

    static SizeEstimate? EstimateImage(string formatId, EncoderSettings s, MediaInfo? info)
    {
        var w = info?.Width;
        var h = info?.Height;
        if (w is null or <= 0 || h is null or <= 0) return null;
        return EstimateImageFromPixels(formatId, s, w.Value, h.Value);
    }

    static SizeEstimate? EstimateImageFromPixels(string formatId, EncoderSettings s, int width, int height)
    {
        var (w, h) = Fit(width, height, s.MaxImageEdge);
        var pixels = (long)w * h;
        var id = formatId.ToLowerInvariant();

        if (id is "bmp")
        {
            var bytes = 54 + pixels * 3;
            return Tight(bytes, 0.01, 64);
        }
        if (id is "png")
        {
            // Fotos oft 0,4–2,2 Byte/Pixel, Grafiken weniger
            return new SizeEstimate((long)(pixels * 0.25) + 256, (long)(pixels * 2.2) + 1024);
        }
        if (id is "tif" or "tiff")
        {
            return new SizeEstimate((long)(pixels * 1.2) + 256, pixels * 4 + 4096);
        }
        if (id is "gif")
        {
            return new SizeEstimate((long)(pixels * 0.15) + 256, (long)(pixels * 1.2) + 1024);
        }
        if (id is "ico")
        {
            var sizes = s.IcoSizes ?? [16, 32, 48, 256];
            long min = 6 + 16L * sizes.Length;
            long max = min;
            foreach (var sz in sizes)
            {
                var p = (long)sz * sz;
                min += (long)(p * 0.4) + 200;
                max += p * 4 + 400;
            }
            return new SizeEstimate(min, max);
        }
        // jpg / webp / jpeg
        var q = s.ImageQuality ?? 90;
        var (minBpp, maxBpp) = q >= 92 ? (0.22, 0.70)
            : q >= 85 ? (0.12, 0.40)
            : q >= 75 ? (0.07, 0.25)
            : (0.04, 0.16);
        if (id is "webp")
        {
            minBpp *= 0.7;
            maxBpp *= 0.75;
        }
        return new SizeEstimate((long)(pixels * minBpp) + 256, (long)(pixels * maxBpp) + 1024);
    }

    static (int W, int H) Fit(int width, int height, int? maxEdge)
    {
        if (maxEdge is null or <= 0) return (width, height);
        var longest = Math.Max(width, height);
        if (longest <= maxEdge) return (width, height);
        var scale = maxEdge.Value / (double)longest;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }

    static SizeEstimate Tight(long bytes, double fraction, long minDelta)
    {
        var delta = Math.Max(minDelta, (long)(Math.Abs(bytes) * fraction));
        return new SizeEstimate(Math.Max(1, bytes - delta), bytes + delta);
    }
}
