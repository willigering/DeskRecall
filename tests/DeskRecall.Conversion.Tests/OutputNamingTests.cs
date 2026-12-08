using DeskRecall.Core.Settings;
namespace DeskRecall.Conversion.Tests;

public class OutputNamingTests
{
    static OutputFormat Mp4() => ConversionCatalog.FindFormat(MediaFamily.Video, CategoryKind.Video, "mp4")!;

    [Theory]
    [InlineData("Kleine Datei", "kleine-datei")]
    [InlineData("Hohe Qualität", "hohe-qualitaet")]
    [InlineData("48 kHz / 24 bit", "48-khz-24-bit")]
    [InlineData(null, "")]
    public void Slug_macht_dateinamentaugliche_Texte(string? input, string expected)
        => Assert.Equal(expected, OutputNaming.Slug(input));

    [Fact]
    public void Profilvermerk_enthaelt_Titel_und_Parameter()
    {
        var small = Mp4().Profiles.First(p => p.Id == "small");
        Assert.Equal("_kleine-datei-720p", OutputNaming.Note(NameNoteMode.Profile, null, small));
    }

    [Fact]
    public void Ohne_Vermerk_bleibt_der_Name_gleich()
    {
        var high = Mp4().Profiles.First(p => p.Id == "high");
        Assert.Equal(string.Empty, OutputNaming.Note(NameNoteMode.None, "x", high));
    }

    [Fact]
    public void Eigener_Vermerk_wird_von_ungueltigen_Zeichen_bereinigt()
    {
        var high = Mp4().Profiles.First(p => p.Id == "high");
        Assert.Equal("_convy", OutputNaming.Note(NameNoteMode.Custom, "_con/vy", high));
    }

    [Fact]
    public void Ausgabe_liegt_neben_dem_Original_und_ueberschreibt_nichts()
    {
        var dir = Path.Combine(Path.GetTempPath(), "convy-naming-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "Garten.mkv");
            File.WriteAllText(source, "x");
            var settings = new ConversionSettings();
            var small = Mp4().Profiles.First(p => p.Id == "small");

            var first = OutputNaming.BuildPath(source, Mp4(), small, settings);
            Assert.Equal(Path.Combine(dir, "Garten_kleine-datei-720p.mp4"), first);

            File.WriteAllText(first, "y");
            var second = OutputNaming.BuildPath(source, Mp4(), small, settings);
            Assert.Equal(Path.Combine(dir, "Garten_kleine-datei-720p (2).mp4"), second);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Ohne_Vermerk_wird_das_Original_nie_ueberschrieben()
    {
        var dir = Path.Combine(Path.GetTempPath(), "convy-naming-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var source = Path.Combine(dir, "Garten.mp4");
            File.WriteAllText(source, "x");
            var settings = new ConversionSettings { NameNote = NameNoteMode.None };
            var high = Mp4().Profiles.First(p => p.Id == "high");
            Assert.Equal(Path.Combine(dir, "Garten (2).mp4"), OutputNaming.BuildPath(source, Mp4(), high, settings));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Festgelegter_Ordner_wird_genutzt()
    {
        var settings = new ConversionSettings { OutputMode = OutputMode.FixedFolder, OutputFolder = Path.Combine(Path.GetTempPath(), "convy-out-x") };
        var high = Mp4().Profiles.First(p => p.Id == "high");
        var path = OutputNaming.BuildPath(Path.Combine(Path.GetTempPath(), "a", "Clip.mov"), Mp4(), high, settings);
        Assert.StartsWith(settings.OutputFolder, path);
        Assert.EndsWith("Clip_hohe-qualitaet.mp4", path);
    }
}
