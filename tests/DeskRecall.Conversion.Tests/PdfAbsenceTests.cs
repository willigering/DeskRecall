using DeskRecall.Core.Settings;

namespace DeskRecall.Conversion.Tests;

/// <summary>PDF ist in Desk Control 2.1 bewusst nicht enthalten.</summary>
public class PdfAbsenceTests
{
    [Theory]
    [InlineData("Rechnung.pdf")]
    [InlineData(@"C:\Users\Willi\Desktop\Handbuch.PDF")]
    public void Pdf_wird_nicht_unterstuetzt(string path)
    {
        Assert.Equal(MediaFamily.Unknown, FileClassifier.Classify(path));
        Assert.False(FileClassifier.IsSupported(path));
        Assert.Empty(FileClassifier.CategoriesForFile(path));
    }

    [Fact]
    public void Es_gibt_keine_Dokument_Kategorie_und_keine_Pdf_Gattung()
    {
        Assert.DoesNotContain("Document", Enum.GetNames<CategoryKind>());
        Assert.DoesNotContain("Pdf", Enum.GetNames<MediaFamily>());
    }

    [Fact]
    public void Kein_Format_erzeugt_Pdf_Word_Html_oder_Text()
    {
        var forbidden = new[] { ".pdf", ".docx", ".html", ".txt" };
        foreach (var family in Enum.GetValues<MediaFamily>())
            foreach (var category in Enum.GetValues<CategoryKind>())
                foreach (var format in ConversionCatalog.FormatsFor(family, category))
                {
                    Assert.DoesNotContain(format.Extension, forbidden);
                    Assert.DoesNotContain("pdf", format.Id, StringComparison.OrdinalIgnoreCase);
                }
    }

    [Fact]
    public void Kein_Profil_hat_Pdf_Einstellungen()
    {
        Assert.Null(typeof(EncoderSettings).GetProperty("PdfDpi"));
    }

    [Fact]
    public void Bibliothek_enthaelt_keine_Pdf_Werkzeuge()
    {
        var names = typeof(ConversionCatalog).Assembly.GetTypes().Select(t => t.Name).ToList();
        Assert.DoesNotContain("DocumentWriters", names);
        Assert.DoesNotContain(names, n => n.Contains("Poppler", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Garten.mp4", new[] { CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image })]
    [InlineData("Song.flac", new[] { CategoryKind.Audio })]
    [InlineData("Foto.jpg", new[] { CategoryKind.Image })]
    public void Medien_bleiben_vollstaendig(string file, CategoryKind[] expected)
        => Assert.Equal(expected, FileClassifier.CategoriesForFile(file));
}

public class ConversionSettingsTests
{
    [Fact]
    public void Standardwerte_passen_zu_Convy()
    {
        var s = new ConversionSettings();
        Assert.True(s.Enabled);
        Assert.Equal(500, s.HoldMilliseconds);
        Assert.Equal(OutputMode.NextToOriginal, s.OutputMode);
        Assert.True(s.NotifyWhenDone);
        Assert.True(s.ShowProgressCard);
    }

    [Fact]
    public void Fester_Ordner_ohne_Ordner_faellt_auf_neben_dem_Original_zurueck()
    {
        var s = new ConversionSettings { OutputMode = OutputMode.FixedFolder, OutputFolder = " ", HoldMilliseconds = 5000 };
        s.Normalize();
        Assert.Equal(OutputMode.NextToOriginal, s.OutputMode);
        Assert.Equal(ConversionSettings.MaxHoldMilliseconds, s.HoldMilliseconds);
    }

    [Fact]
    public void Alte_settings_json_ohne_Umwandeln_Abschnitt_bekommt_Standardwerte()
    {
        var loaded = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{\"SchemaVersion\":1,\"Conversion\":null}")!;
        SettingsService.Normalize(loaded);
        Assert.NotNull(loaded.Conversion);
        Assert.True(loaded.Conversion.Enabled);
    }
}
