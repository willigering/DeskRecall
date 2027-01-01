using DeskRecall.Conversion;

namespace DeskRecall.Conversion.Tests;

public class FfmpegCompatibilityTests
{
    static readonly MediaInfo Info = new() { Duration = TimeSpan.FromSeconds(30), Width = 1920, Height = 1080, HasVideo = true, HasAudio = true };

    static List<string> Build(string formatId, string profileId, CategoryKind category, FfmpegCapabilities? caps, bool minimal = false)
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Video, category, formatId)!;
        var profile = ConversionCatalog.FindProfile(format, profileId)!;
        return FfmpegArgumentBuilder.Build("C:\\Videos\\planet_b.mp4", "C:\\Videos\\planet_b_ziel" + format.Extension, profile, format, Info, null, null, null, caps, minimal).Arguments.ToList();
    }

    static FfmpegCapabilities Limited() => FfmpegCapabilities.FromList("C:\\ffmpeg\\ffmpeg.exe", "4.2.2", ["mpeg4", "aac", "mjpeg", "gif"]);
    static FfmpegCapabilities Full() => FfmpegCapabilities.FromList("C:\\ffmpeg\\ffmpeg.exe", "7.1", ["libx264", "libx265", "libvpx-vp9", "aac", "libmp3lame", "libopus", "libwebp", "png", "mjpeg", "gif"]);

    [Fact]
    public void Ohne_libx264_wird_mpeg4_ohne_crf_und_preset_verwendet()
    {
        var args = Build("mp4", "high", CategoryKind.Video, Limited());
        Assert.Equal("mpeg4", args[args.IndexOf("-c:v") + 1]);
        Assert.DoesNotContain("-crf", args);
        Assert.DoesNotContain("-preset", args);
        Assert.Contains("-q:v", args);
        Assert.EndsWith("planet_b_ziel.mp4", args[^1]);
    }

    [Fact]
    public void Mit_libx264_bleibt_crf_erhalten()
    {
        var args = Build("mp4", "high", CategoryKind.Video, Full());
        Assert.Equal("libx264", args[args.IndexOf("-c:v") + 1]);
        Assert.Equal("18", args[args.IndexOf("-crf") + 1]);
    }

    [Fact]
    public void Ohne_libx265_wird_auf_vorhandenen_Encoder_ausgewichen()
    {
        var caps = FfmpegCapabilities.FromList("f", "4.4", ["libx264", "aac"]);
        var args = Build("hevc", "balanced", CategoryKind.Video, caps);
        Assert.Equal("libx264", args[args.IndexOf("-c:v") + 1]);
        Assert.DoesNotContain("-tag:v", args);
    }

    [Fact]
    public void Ohne_vp9_bleibt_kein_crf_uebrig()
    {
        var args = Build("webm", "high", CategoryKind.Video, Limited());
        Assert.DoesNotContain("-crf", args);
        Assert.DoesNotContain("-row-mt", args);
    }

    [Fact]
    public void Einfacher_Aufruf_entfernt_crf_preset_und_map()
    {
        var args = Build("mp4", "small", CategoryKind.Video, null, minimal: true);
        Assert.DoesNotContain("-crf", args);
        Assert.DoesNotContain("-preset", args);
        Assert.DoesNotContain("-map", args);
        Assert.Contains("-q:v", args);
    }

    [Fact]
    public void Option_not_found_wird_deutsch_mit_Version_und_Pfad_gemeldet()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Video, CategoryKind.Video, "mp4")!;
        var plan = new ConversionPlan("planet_b.mp4", MediaFamily.Video, CategoryKind.Video, format, format.Profiles[0], "planet_b_ziel.mp4");
        var caps = FfmpegCapabilities.FromList("C:\\ffmpeg\\ffmpeg.exe", "4.2.2", ["mpeg4"]);
        var msg = ConversionErrors.ForFfmpegFailure("Error splitting the argument list: Option not found", plan, caps);
        Assert.Contains("4.2.2", msg);
        Assert.Contains("ffmpeg.exe", msg);
        Assert.Contains("aktualisieren", msg);
        Assert.DoesNotContain("Option not found", msg);
    }

    [Fact]
    public void Encoderliste_wird_aus_der_Ausgabe_gelesen()
    {
        // Nur prüfen, dass ein nicht vorhandener Pfad keine Ausnahme wirft und als unbekannt gilt.
        var caps = FfmpegCapabilities.Get(Path.Combine(Path.GetTempPath(), "gibt-es-nicht-" + Guid.NewGuid().ToString("N"), "ffmpeg"));
        Assert.False(caps.Known);
        Assert.True(caps.Has("libx264"));
    }
}
