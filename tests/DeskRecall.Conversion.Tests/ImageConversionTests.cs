using DeskRecall.Core.Settings;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace DeskRecall.Conversion.Tests;

public class ImageConversionTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "convy-img-" + Guid.NewGuid().ToString("N"));

    public ImageConversionTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* aufräumen best effort */ }
    }

    string MakeSource()
    {
        var path = Path.Combine(_dir, "quelle.png");
        using var image = new Image<Rgba32>(48, 32);
        for (var y = 0; y < 32; y++)
        for (var x = 0; x < 48; x++)
            image[x, y] = new Rgba32((byte)(x * 5), (byte)(y * 7), 200, 255);
        image.SaveAsPng(path);
        return path;
    }

    ConversionProfile Profile(string formatId, string profileId)
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Image, CategoryKind.Image, formatId)!;
        return ConversionCatalog.FindProfile(format, profileId)!;
    }

    [Fact]
    public void Probe_liest_abmessungen()
    {
        var src = MakeSource();
        var info = ImageConversion.Probe(src);
        Assert.Equal(48, info.Width);
        Assert.Equal(32, info.Height);
        Assert.True(info.FileSize > 0);
    }

    [Theory]
    [InlineData("jpg", "high", ".jpg")]
    [InlineData("webp", "high", ".webp")]
    [InlineData("bmp", "high", ".bmp")]
    [InlineData("gif", "high", ".gif")]
    [InlineData("tiff", "high", ".tiff")]
    [InlineData("png", "small", ".png")]
    public void Konvertiert_in_echte_bilddateien(string formatId, string profileId, string ext)
    {
        var src = MakeSource();
        var dest = Path.Combine(_dir, "ziel" + ext);
        ImageConversion.Convert(src, dest, Profile(formatId, profileId));
        Assert.True(File.Exists(dest));
        Assert.True(new FileInfo(dest).Length > 0);
        using var opened = Image.Load(dest);
        Assert.True(opened.Width > 0 && opened.Height > 0);
        // Original bleibt unangetastet
        Assert.True(File.Exists(src));
    }

    [Fact]
    public void Ico_enthaelt_gueltigen_kopf_und_mehrere_groessen()
    {
        var src = MakeSource();
        var dest = Path.Combine(_dir, "ziel.ico");
        ImageConversion.Convert(src, dest, Profile("ico", "high"));
        var data = File.ReadAllBytes(dest);
        Assert.True(IcoWriter.IsIco(data));
        Assert.Equal(4, data[4]); // 16, 32, 48, 256
        Assert.Contains(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, data); // PNG-Signatur
    }

    [Fact]
    public void Kleine_datei_verkleinert_lange_kante()
    {
        var path = Path.Combine(_dir, "gross.png");
        using (var image = new Image<Rgba32>(2400, 1200))
        {
            image[0, 0] = new Rgba32(10, 20, 30);
            image.SaveAsPng(path);
        }
        var dest = Path.Combine(_dir, "klein.jpg");
        ImageConversion.Convert(path, dest, Profile("jpg", "small")); // max 1600
        using var opened = Image.Load(dest);
        Assert.Equal(1600, opened.Width);
        Assert.Equal(800, opened.Height);
    }

    [Fact]
    public void Settings_werden_normalisiert_und_gespeichert()
    {
        // Die Umwandeln-Einstellungen liegen jetzt in der settings.json von Desk Control.
        var app = new AppSettings();
        app.Conversion = new ConversionSettings { HoldMilliseconds = 50, FfmpegPath = "  " };
        var json = System.Text.Json.JsonSerializer.Serialize(app);
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(json)!;
        SettingsService.Normalize(loaded);
        Assert.Equal(LayoutMetrics.MinHoldMilliseconds, loaded.Conversion.HoldMilliseconds);
        Assert.Null(loaded.Conversion.FfmpegPath);
    }

    [Fact]
    public void Kleine_Datei_wird_wirklich_kleiner()
    {
        var src = Path.Combine(_dir, "gross.png");
        using (var image = new Image<Rgba32>(400, 400))
        {
            for (var y = 0; y < 400; y++)
            for (var x = 0; x < 400; x++)
                image[x, y] = new Rgba32((byte)(x / 2), (byte)(y / 2), (byte)((x + y) / 4), 255);
            image.SaveAsPng(src, new SixLabors.ImageSharp.Formats.Png.PngEncoder { CompressionLevel = SixLabors.ImageSharp.Formats.Png.PngCompressionLevel.Level1 });
        }
        var dest = Path.Combine(_dir, "klein.png");
        var result = ImageConversion.Convert(src, dest, Profile("png", "small"));
        Assert.True(result.Smaller, $"{result.OutputBytes} sollte kleiner sein als {result.SourceBytes}");
        Assert.Equal(new FileInfo(dest).Length, result.OutputBytes);
    }

    [Fact]
    public void Ergebnis_ist_nie_groesser_als_die_kleinste_Variante_bei_JPG()
    {
        var src = Path.Combine(_dir, "foto.png");
        using (var image = new Image<Rgba32>(300, 300))
        {
            var rnd = new Random(7);
            for (var y = 0; y < 300; y++)
            for (var x = 0; x < 300; x++)
                image[x, y] = new Rgba32((byte)rnd.Next(256), (byte)rnd.Next(256), (byte)rnd.Next(256), 255);
            image.SaveAsPng(src);
        }
        var dest = Path.Combine(_dir, "foto.jpg");
        var result = ImageConversion.Convert(src, dest, Profile("jpg", "small"));
        Assert.True(result.Smaller);
        using var opened = Image.Load(dest);
        Assert.True(opened.Width > 0);
    }
}
