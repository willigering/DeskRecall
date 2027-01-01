using DeskRecall.Conversion;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace DeskRecall.Conversion.Tests;

public class FormatPairArgumentTests
{
    static readonly MediaInfo Info = new() { Duration = TimeSpan.FromSeconds(30), Width = 1920, Height = 1080, HasVideo = true, HasAudio = true };

    public static IEnumerable<object[]> VideoPairs()
    {
        foreach (var family in new[] { MediaFamily.Video })
        foreach (var category in new[] { CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image })
        foreach (var format in ConversionCatalog.FormatsFor(family, category))
        foreach (var profile in format.Profiles)
            yield return [category.ToString(), format.Id, profile.Id];
    }

    [Theory]
    [MemberData(nameof(VideoPairs))]
    public void Jedes_Formatpaar_von_Video_ergibt_gueltige_Argumente(string categoryName, string formatId, string profileId)
    {
        var category = Enum.Parse<CategoryKind>(categoryName);
        var format = ConversionCatalog.FindFormat(MediaFamily.Video, category, formatId)!;
        var profile = ConversionCatalog.FindProfile(format, profileId)!;
        var input = Path.Combine("C:\\Videos äöü", "Mein Film.mp4");
        var output = Path.Combine("C:\\Videos äöü", "Mein Film_ziel" + format.Extension);
        var args = FfmpegArgumentBuilder.Build(input, output, profile, format, Info).Arguments.ToList();

        Assert.Contains("-y", args);
        Assert.Equal(input, args[args.IndexOf("-i") + 1]);
        Assert.Equal(output, args[^1]);
        Assert.NotEqual(input, output);

        if (category == CategoryKind.Video && format.Id != "gif")
        {
            Assert.Contains("-pix_fmt", args);
            Assert.Equal("yuv420p", args[args.IndexOf("-pix_fmt") + 1]);
            var vf = args[args.IndexOf("-vf") + 1];
            Assert.Contains("trunc(iw/2)*2:trunc(ih/2)*2", vf);
            Assert.Contains("0:V:0", args);
            if (format.Id is "mp4" or "hevc")
            {
                Assert.Contains("-movflags", args);
                Assert.Equal("+faststart", args[args.IndexOf("-movflags") + 1]);
            }
        }
        if (category == CategoryKind.Audio)
            Assert.Contains("-vn", args);
    }

    [Theory]
    [InlineData("mp3")]
    [InlineData("m4a")]
    [InlineData("opus")]
    [InlineData("ogg")]
    public void Audio_zu_Audio_behaelt_Eingabe_und_Ausgabe(string formatId)
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Audio, CategoryKind.Audio, formatId)!;
        foreach (var profile in format.Profiles)
        {
            var args = FfmpegArgumentBuilder.Build("Ton ü.wav", "Ton ü_ziel" + format.Extension, profile, format, Info).Arguments.ToList();
            Assert.Equal("Ton ü.wav", args[args.IndexOf("-i") + 1]);
            Assert.Equal("Ton ü_ziel" + format.Extension, args[^1]);
            Assert.Contains("-vn", args);
        }
    }

    [Fact]
    public void Mp4_Ziel_und_Quelle_gleich_wird_erkannt()
    {
        Assert.True(OutputPaths.SamePath("/tmp/a.mp4", "/tmp/./a.mp4"));
        Assert.EndsWith("_konvertiert.mp4", OutputPaths.AvoidOverwrite("/tmp/a.mp4", "/tmp/a.mp4"));
    }

    [Fact]
    public void Fehlendes_ffmpeg_hat_deutsche_Meldung()
    {
        Assert.Contains("FFmpeg wurde nicht gefunden", ConversionErrors.FfmpegMissing);
        Assert.Contains("Einstellungen", ConversionErrors.FfmpegMissing);
    }

    [Fact]
    public void Fehlende_Tonspur_wird_deutsch_erklaert()
    {
        var format = ConversionCatalog.FindFormat(MediaFamily.Video, CategoryKind.Audio, "mp3")!;
        var profile = format.Profiles[0];
        var plan = new ConversionPlan("a.mp4", MediaFamily.Video, CategoryKind.Audio, format, profile, "a.mp3");
        var msg = ConversionErrors.FromFfmpeg("Output file does not contain any stream", plan);
        Assert.Contains("keine Tonspur", msg);
    }
}

public class RecoveryTests
{
    [Fact]
    public void Nach_Fehler_ist_die_Menuesperre_geloest()
    {
        var menuLock = new MenuLock();
        menuLock.Open();
        Assert.True(menuLock.IsOpen);
        menuLock.RecoverAfterFailure(menuWindowVisible: false);
        Assert.False(menuLock.IsOpen);
        Assert.True(menuLock.CanOpen);
    }

    [Fact]
    public void Sichtbares_Menue_bleibt_nach_Aufraeumen_offen()
    {
        var menuLock = new MenuLock();
        menuLock.Open();
        Assert.False(menuLock.ReleaseIfStale(menuWindowVisible: true));
        Assert.True(menuLock.IsOpen);
    }

    [Fact]
    public void Haengende_Sperre_ohne_Fenster_wird_geloest()
    {
        var menuLock = new MenuLock();
        menuLock.Open();
        Assert.True(menuLock.ReleaseIfStale(menuWindowVisible: false));
        Assert.False(menuLock.IsOpen);
    }

    [Theory]
    [InlineData(true, true, true, false, false, true)]
    [InlineData(false, true, true, false, false, false)]
    [InlineData(true, false, true, false, false, false)]
    [InlineData(true, true, false, false, false, false)]
    [InlineData(true, true, true, true, false, false)]
    [InlineData(true, true, true, false, true, false)]
    public void Mittelklick_wird_nur_im_Explorer_und_auf_dem_Desktop_abgefangen(bool enabled, bool setting, bool explorer, bool menuOpen, bool injected, bool expected)
    {
        Assert.Equal(expected, MiddleClickPolicy.ShouldCapture(enabled, setting, explorer, menuOpen, injected));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("C:\\Desktop\\Film.mp4", true)]
    [InlineData("C:\\Desktop\\Bild.PNG", true)]
    [InlineData("C:\\Desktop\\Text.pdf", false)]
    [InlineData("C:\\Desktop\\Ordner", false)]
    public void Ohne_unterstuetzte_Datei_wird_der_Mittelklick_durchgereicht(string? path, bool expected)
    {
        Assert.Equal(expected, MiddleClickPolicy.ShouldOpenMenu(path));
    }
}

public class ImageRobustnessTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "dc bild äöü " + Guid.NewGuid().ToString("N"));
    public ImageRobustnessTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static ConversionProfile Profile(string formatId, string profileId)
        => ConversionCatalog.FindProfile(ConversionCatalog.FindFormat(MediaFamily.Image, CategoryKind.Image, formatId)!, profileId)!;

    string TransparentSource()
    {
        var path = Path.Combine(_dir, "transparent äöü quelle.png");
        using var image = new Image<Rgba32>(64, 64);
        for (var y = 0; y < 64; y++)
        for (var x = 0; x < 64; x++)
            image[x, y] = x < 32 ? new Rgba32(255, 0, 0, 0) : new Rgba32(0, 0, 255, 255);
        image.SaveAsPng(path);
        return path;
    }

    [Theory]
    [InlineData("jpg", "high")]
    [InlineData("jpg", "balanced")]
    [InlineData("jpg", "small")]
    [InlineData("bmp", "high")]
    [InlineData("tiff", "high")]
    public void Durchsichtige_Stellen_werden_weiss(string formatId, string profileId)
    {
        var src = TransparentSource();
        var format = ConversionCatalog.FindFormat(MediaFamily.Image, CategoryKind.Image, formatId)!;
        var dest = Path.Combine(_dir, "ziel äöü " + profileId + format.Extension);
        ImageConversion.Convert(src, dest, Profile(formatId, profileId));
        using var o = Image.Load<Rgba32>(dest);
        var p = o[5, 5];
        Assert.True(p.R > 240 && p.G > 240 && p.B > 240, $"Hintergrund ist {p}");
        var q = o[50, 5];
        Assert.True(q.B > 200 && q.R < 40, $"Farbe ist {q}");
    }

    [Fact]
    public void Png_und_Webp_behalten_Transparenz()
    {
        var src = TransparentSource();
        foreach (var id in new[] { "png", "webp" })
        {
            var dest = Path.Combine(_dir, "alpha." + id);
            ImageConversion.Convert(src, dest, Profile(id, "high"));
            using var o = Image.Load<Rgba32>(dest);
            Assert.Equal(0, o[5, 5].A);
        }
    }

    [Fact]
    public void Gif_behaelt_Transparenz()
    {
        var src = TransparentSource();
        var dest = Path.Combine(_dir, "alpha.gif");
        ImageConversion.Convert(src, dest, Profile("gif", "high"));
        using var o = Image.Load<Rgba32>(dest);
        Assert.Equal(0, o[5, 5].A);
        Assert.Equal(255, o[50, 5].A);
    }

    [Fact]
    public void Ico_als_Quelle_wird_gelesen()
    {
        var src = TransparentSource();
        var ico = Path.Combine(_dir, "symbol äöü.ico");
        ImageConversion.Convert(src, ico, Profile("ico", "high"));
        var data = File.ReadAllBytes(ico);
        Assert.True(IcoWriter.IsIco(data));
        Assert.Equal(4, data[4]);

        var info = ImageConversion.Probe(ico);
        Assert.Equal(256, info.Width);
        Assert.Equal(256, info.Height);

        var png = Path.Combine(_dir, "aus symbol.png");
        ImageConversion.Convert(ico, png, Profile("png", "high"));
        using var o = Image.Load<Rgba32>(png);
        Assert.Equal(256, o.Width);
        Assert.True(o[200, 128].B > 200, "rechte Seite sollte blau sein");
        Assert.Equal(0, o[60, 128].A);
    }

    [Fact]
    public void Schreibgeschuetztes_Ziel_wird_ueberschrieben()
    {
        var src = TransparentSource();
        var dest = Path.Combine(_dir, "nur lesen.png");
        File.Copy(src, dest);
        File.SetAttributes(dest, FileAttributes.ReadOnly);
        ImageConversion.Convert(src, dest, Profile("png", "high"));
        Assert.True(new FileInfo(dest).Length > 0);
        File.SetAttributes(dest, FileAttributes.Normal);
    }

    [Fact]
    public void Quelle_bleibt_nach_Umwandlung_frei()
    {
        var src = TransparentSource();
        var dest = Path.Combine(_dir, "frei.jpg");
        ImageConversion.Convert(src, dest, Profile("jpg", "high"));
        using var exclusive = new FileStream(src, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    [Fact]
    public void Fehlerhafte_Bilddatei_wirft_und_hinterlaesst_keine_Ausgabe()
    {
        var src = Path.Combine(_dir, "kaputt.png");
        File.WriteAllText(src, "kein bild");
        var dest = Path.Combine(_dir, "kaputt ziel.jpg");
        Assert.ThrowsAny<Exception>(() => ImageConversion.Convert(src, dest, Profile("jpg", "high")));
        Assert.False(File.Exists(dest));
        var msg = ConversionErrors.FromException(new SixLabors.ImageSharp.UnknownImageFormatException("x"));
        Assert.Contains("nicht gelesen", msg);
    }
}
