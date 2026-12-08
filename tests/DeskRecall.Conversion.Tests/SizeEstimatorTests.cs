namespace DeskRecall.Conversion.Tests;

public class SizeEstimatorTests
{
    static MediaInfo Audio(double seconds, int rate = 44100, int channels = 2, int bits = 16) => new()
    {
        Duration = TimeSpan.FromSeconds(seconds),
        SampleRate = rate,
        Channels = channels,
        BitDepth = bits,
        HasAudio = true,
        FileSize = 1
    };

    static MediaInfo Video(double seconds, int w = 1920, int h = 1080, double fps = 30) => new()
    {
        Duration = TimeSpan.FromSeconds(seconds),
        Width = w,
        Height = h,
        Fps = fps,
        HasVideo = true,
        HasAudio = true,
        FileSize = 1
    };

    static MediaInfo Image(int w, int h) => new() { Width = w, Height = h, FileSize = 1 };

    static SizeEstimate Must(SizeEstimate? value)
    {
        Assert.True(value.HasValue, "Schätzung erwartet, war aber null.");
        return value.Value;
    }

    [Fact]
    public void Mp3_rechnet_bitrate_mal_dauer()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Audio, CategoryKind.Audio, "mp3")!;
        var high = ConversionCatalog.FindProfile(format, "high")!;
        var small = ConversionCatalog.FindProfile(format, "small")!;
        var info = Audio(180);
        var highEst = Must(SizeEstimator.Estimate(format, high, MediaFamily.Audio, info));
        var smallEst = Must(SizeEstimator.Estimate(format, small, MediaFamily.Audio, info));
        // 180 s * 160 kbit/s / 8 = 3 600 000 Byte
        Assert.InRange(highEst.MidBytes, 3_400_000, 3_800_000);
        // 180 s * 96 kbit/s / 8 = 2 160 000
        Assert.InRange(smallEst.MidBytes, 2_000_000, 2_350_000);
        Assert.True(highEst.MidBytes > smallEst.MidBytes);
        Assert.StartsWith("ca. ", highEst.ToDisplayString());
        Assert.Contains("MB", highEst.ToDisplayString());
    }

    [Fact]
    public void Ohne_dauer_keine_audio_schaetzung()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Audio, CategoryKind.Audio, "mp3")!;
        var high = ConversionCatalog.FindProfile(format, "high")!;
        Assert.Null(SizeEstimator.Estimate(format, high, MediaFamily.Audio, new MediaInfo { FileSize = 1000, HasAudio = true }));
        Assert.Null(SizeEstimator.Estimate(format, high, MediaFamily.Audio, null));
    }

    [Fact]
    public void Video_720p_ist_kleiner_als_volle_qualitaet()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Video, CategoryKind.Video, "mp4")!;
        var high = ConversionCatalog.FindProfile(format, "high")!;
        var small = ConversionCatalog.FindProfile(format, "small")!;
        var info = Video(120);
        var highEst = Must(SizeEstimator.Estimate(format, high, MediaFamily.Video, info));
        var smallEst = Must(SizeEstimator.Estimate(format, small, MediaFamily.Video, info));
        Assert.True(smallEst.MidBytes < highEst.MidBytes);
        Assert.True(highEst.IsRange);
    }

    [Fact]
    public void Bmp_ist_nahezu_exakt()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Image, CategoryKind.Image, "bmp")!;
        var high = ConversionCatalog.FindProfile(format, "high")!;
        var est = Must(SizeEstimator.Estimate(format, high, MediaFamily.Image, Image(100, 50)));
        var expected = 54 + 100 * 50 * 3;
        Assert.InRange(est.MidBytes, expected - 100, expected + 100);
        Assert.False(est.IsRange);
    }

    [Fact]
    public void Bild_ohne_masse_keine_schaetzung()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Image, CategoryKind.Image, "jpg")!;
        var high = ConversionCatalog.FindProfile(format, "high")!;
        Assert.Null(SizeEstimator.Estimate(format, high, MediaFamily.Image, new MediaInfo { FileSize = 123 }));
    }

    [Fact]
    public void Deutsche_formatierung_nutzt_komma_und_ca()
    {
        Assert.Equal("ca. 8 MB", new SizeEstimate(8 * 1024 * 1024, 8 * 1024 * 1024).ToDisplayString());
        var range = new SizeEstimate(4 * 1024 * 1024, 6 * 1024 * 1024);
        Assert.Equal("4–6 MB", range.ToDisplayString());
        Assert.Equal("Geschätzt: 4–6 MB", range.ToSummaryString());
        Assert.Equal("ca. 3,2 MB", new SizeEstimate((long)(3.2 * 1024 * 1024), (long)(3.2 * 1024 * 1024)).ToDisplayString());
    }

    [Fact]
    public void Ffprobe_json_wird_gelesen()
    {
        const string json = """
        {
          "format": { "duration": "12.5", "size": "345678", "bit_rate": "220000" },
          "streams": [
            { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080, "r_frame_rate": "30/1", "bit_rate": "2000000" },
            { "codec_type": "audio", "codec_name": "aac", "sample_rate": "48000", "channels": 2, "bit_rate": "192000" }
          ]
        }
        """;
        var info = FfprobeJsonParser.Parse(json);
        Assert.Equal(12.5, info.Duration!.Value.TotalSeconds, 3);
        Assert.Equal(1920, info.Width);
        Assert.Equal(1080, info.Height);
        Assert.Equal(30, info.Fps);
        Assert.Equal(48000, info.SampleRate);
        Assert.Equal(2, info.Channels);
        Assert.Equal(192000, info.AudioBitrate);
        Assert.Equal("h264", info.VideoCodec);
        Assert.True(info.HasVideo);
        Assert.True(info.HasAudio);
        Assert.Equal(345678, info.FileSize);
    }
}
