namespace DeskRecall.Conversion.Tests;

public class ConversionCatalogTests
{
    [Fact]
    public void Audio_aus_video_hat_mp3_m4a_opus()
    {
        var ids = ConversionCatalog.FormatsFor(MediaFamily.Video, CategoryKind.Audio).Select(f => f.Id).ToArray();
        Assert.Equal(["mp3", "m4a", "opus"], ids);
    }

    [Fact]
    public void Video_umwandeln_hat_mp4_hevc_webm_mkv_gif()
    {
        var ids = ConversionCatalog.FormatsFor(MediaFamily.Video, CategoryKind.Video).Select(f => f.Id).ToArray();
        Assert.Equal(["mp4", "hevc", "webm", "mkv", "gif"], ids);
    }

    [Fact]
    public void Bild_formate_enthalten_png_jpg_webp_bmp_ico()
    {
        var ids = ConversionCatalog.FormatsFor(MediaFamily.Image, CategoryKind.Image).Select(f => f.Id).ToArray();
        Assert.Contains("png", ids);
        Assert.Contains("jpg", ids);
        Assert.Contains("webp", ids);
        Assert.Contains("bmp", ids);
        Assert.Contains("ico", ids);
    }

    [Fact]
    public void Sinnlose_kombinationen_sind_leer()
    {
        Assert.Empty(ConversionCatalog.FormatsFor(MediaFamily.Audio, CategoryKind.Video));
        Assert.Empty(ConversionCatalog.FormatsFor(MediaFamily.Image, CategoryKind.Audio));
        Assert.Empty(ConversionCatalog.FormatsFor(MediaFamily.Unknown, CategoryKind.Image));
    }

    [Fact]
    public void Kleine_datei_ist_als_reduziert_markiert_und_hat_einen_hinweis()
    {
        var mp3 = ConversionCatalog.FindFormat(MediaFamily.Audio, CategoryKind.Audio, "mp3")!;
        var small = ConversionCatalog.FindProfile(mp3, "small")!;
        Assert.True(small.IsReduced);
        Assert.Equal("96 kbit/s", small.ParameterTag);
        Assert.Equal(96, small.Settings.AudioBitrateKbps);

        var high = ConversionCatalog.FindProfile(mp3, "high")!;
        Assert.False(high.IsReduced);
        Assert.Equal(160, high.Settings.AudioBitrateKbps);
    }

    [Fact]
    public void Video_kleine_datei_nutzt_720p()
    {
        var mp4 = ConversionCatalog.FindFormat(MediaFamily.Video, CategoryKind.Video, "mp4")!;
        var small = ConversionCatalog.FindProfile(mp4, "small")!;
        Assert.Equal(720, small.Settings.MaxHeight);
        Assert.Equal("720p", small.ParameterTag);
    }

    [Fact]
    public void OutputPaths_haengt_konvertiert_an_wenn_gleicher_pfad()
    {
        var src = Path.Combine(Path.GetTempPath(), "foto.png");
        var same = OutputPaths.Suggest(src, ".png");
        Assert.True(OutputPaths.SamePath(src, same));
        var safe = OutputPaths.AvoidOverwrite(src, same);
        Assert.EndsWith("foto_konvertiert.png", safe, StringComparison.OrdinalIgnoreCase);
        Assert.False(OutputPaths.SamePath(src, safe));
    }

    [Fact]
    public void OutputPaths_behaelt_anderen_pfad()
    {
        var src = Path.Combine(Path.GetTempPath(), "lied.wav");
        var dest = OutputPaths.Suggest(src, ".mp3");
        Assert.Equal(dest, OutputPaths.AvoidOverwrite(src, dest));
        Assert.EndsWith("lied.mp3", dest, StringComparison.OrdinalIgnoreCase);
    }
}
