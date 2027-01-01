namespace DeskRecall.Conversion.Tests;

public class FfmpegTests
{
    static string[] Args(string formatId, string profileId, MediaFamily family, CategoryKind category, string input = "in.mp4", string output = "out.bin")
    {
        var format = ConversionCatalog.FindFormat(family, category, formatId)!;
        var profile = ConversionCatalog.FindProfile(format, profileId)!;
        var info = new MediaInfo { Duration = TimeSpan.FromSeconds(30), Width = 1920, Height = 1080, HasVideo = true, HasAudio = true };
        return FfmpegArgumentBuilder.Build(input, output, profile, format, info).Arguments.ToArray();
    }

    static void HasPair(string[] args, string key, string value)
    {
        var i = Array.IndexOf(args, key);
        Assert.True(i >= 0 && i < args.Length - 1, "fehlt: " + key);
        Assert.Equal(value, args[i + 1]);
    }

    [Fact]
    public void Gemeinsame_fortschritts_schalter()
    {
        var args = Args("mp3", "high", MediaFamily.Video, CategoryKind.Audio, "in.mkv", "out.mp3");
        Assert.Contains("-hide_banner", args);
        HasPair(args, "-progress", "pipe:1");
        Assert.Contains("-y", args);
        HasPair(args, "-i", "in.mkv");
        Assert.Equal("out.mp3", args[^1]);
    }

    [Fact]
    public void Mp3_hohe_qualitaet_nutzt_lame_160k()
    {
        var args = Args("mp3", "high", MediaFamily.Audio, CategoryKind.Audio, "a.wav", "a.mp3");
        Assert.Contains("-vn", args);
        HasPair(args, "-c:a", "libmp3lame");
        HasPair(args, "-b:a", "160k");
    }

    [Fact]
    public void Mp4_kleine_datei_skaliert_auf_720_und_setzt_crf()
    {
        var args = Args("mp4", "small", MediaFamily.Video, CategoryKind.Video, "in.mov", "out.mp4");
        HasPair(args, "-c:v", "libx264");
        HasPair(args, "-crf", "28");
        HasPair(args, "-vf", "scale=-2:'min(720,ih)',scale=trunc(iw/2)*2:trunc(ih/2)*2");
        HasPair(args, "-c:a", "aac");
        HasPair(args, "-b:a", "96k");
        HasPair(args, "-movflags", "+faststart");
    }

    [Fact]
    public void Webm_nutzt_vp9_und_opus()
    {
        var args = Args("webm", "high", MediaFamily.Video, CategoryKind.Video, "in.mp4", "out.webm");
        HasPair(args, "-c:v", "libvpx-vp9");
        HasPair(args, "-b:v", "0");
        HasPair(args, "-c:a", "libopus");
    }

    [Fact]
    public void Gif_nutzt_palette()
    {
        var args = Args("gif", "small", MediaFamily.Video, CategoryKind.Video, "in.mp4", "out.gif");
        var vf = args[Array.IndexOf(args, "-vf") + 1];
        Assert.Contains("fps=10", vf);
        Assert.Contains("palettegen", vf);
        Assert.Contains("paletteuse", vf);
        Assert.Contains("-an", args);
    }

    [Fact]
    public void Einzelbild_setzt_seek_und_ein_frame()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Video, CategoryKind.Image, "png")!;
        var profile = ConversionCatalog.FindProfile(format, "high")!;
        var info = new MediaInfo { Duration = TimeSpan.FromSeconds(10), Width = 1920, Height = 1080, HasVideo = true };
        var args = FfmpegArgumentBuilder.Build("in.mp4", "out.png", profile, format, info).Arguments.ToArray();
        HasPair(args, "-ss", "1");
        HasPair(args, "-frames:v", "1");
        HasPair(args, "-i", "in.mp4");
        // -ss steht vor -i, damit schnell gesprungen wird
        Assert.True(Array.IndexOf(args, "-ss") < Array.IndexOf(args, "-i"));
    }

    [Fact]
    public void Fortschritt_parst_zeit_groesse_und_ende()
    {
        var p = new FfmpegProgressParser(TimeSpan.FromSeconds(10));
        p.Feed("out_time_ms=5000000\n"); // 5 s in den Mikrosekunden, die ffmpeg unter diesem Schlüssel schreibt
        p.Feed("total_size=12345\nprogress=continue\n");
        Assert.Equal(5, p.OutTime!.Value.TotalSeconds, 3);
        Assert.Equal(12345, p.TotalSize);
        Assert.False(p.IsFinished);
        Assert.InRange(p.Fraction!.Value, 0.49, 0.51);
        p.Feed("progress=end\n");
        Assert.True(p.IsFinished);
        Assert.Equal(1, p.Fraction);
    }

    [Fact]
    public void Fortschritt_verarbeitet_unvollstaendige_zeilen()
    {
        var p = new FfmpegProgressParser(TimeSpan.FromSeconds(4));
        p.Feed("out_time=");
        p.Feed("00:00:02.000000\n");
        Assert.Equal(2, p.OutTime!.Value.TotalSeconds, 3);
    }

    [Fact]
    public void Locator_findet_datei_neben_der_app()
    {
        var dir = Path.Combine(Path.GetTempPath(), "convy-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var exe = Path.Combine(dir, FfmpegLocator.Exe("ffmpeg"));
            FfmpegStub.Place(dir, "ffmpeg", "real");
            var probe = Path.Combine(dir, FfmpegLocator.Exe("ffprobe"));
            FfmpegStub.Place(dir, "ffprobe", "real");
            var found = FfmpegLocator.Locate(null, dir, Path.GetTempPath());
            Assert.NotNull(found);
            Assert.True(File.Exists(found!.Ffmpeg));
            Assert.NotNull(found.Ffprobe);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Locator_bevorzugt_konfigurierten_pfad()
    {
        var dir = Path.Combine(Path.GetTempPath(), "convy-ffmpeg-cfg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var exe = Path.Combine(dir, FfmpegLocator.Exe("ffmpeg"));
            FfmpegStub.Place(dir, "ffmpeg", "real");
            var found = FfmpegLocator.Locate(exe, Path.GetTempPath(), Path.GetTempPath());
            Assert.Equal(Path.GetFullPath(exe), found!.Ffmpeg);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void Jpeg_qscale_liegt_im_sinnvollen_bereich()
    {
        var high = int.Parse(FfmpegArgumentBuilder.JpegQualityToQscale(95));
        var mid = int.Parse(FfmpegArgumentBuilder.JpegQualityToQscale(80));
        var low = int.Parse(FfmpegArgumentBuilder.JpegQualityToQscale(60));
        Assert.InRange(high, 2, 4);
        Assert.InRange(mid, 3, 10);
        Assert.True(low > mid);
        Assert.True(mid > high);
    }
}
