namespace DeskRecall.Conversion.Tests;

public class FileClassifierTests
{
    [Theory]
    [InlineData("Garten.mp4", MediaFamily.Video)]
    [InlineData(@"C:\Videos\urlaub.MKV", MediaFamily.Video)]
    [InlineData("clip.mov", MediaFamily.Video)]
    [InlineData("a.webm", MediaFamily.Video)]
    [InlineData("film.avi", MediaFamily.Video)]
    [InlineData("song.mp3", MediaFamily.Audio)]
    [InlineData("stimme.WAV", MediaFamily.Audio)]
    [InlineData("album.flac", MediaFamily.Audio)]
    [InlineData("podcast.m4a", MediaFamily.Audio)]
    [InlineData("foto.png", MediaFamily.Image)]
    [InlineData("bild.JPEG", MediaFamily.Image)]
    [InlineData("icon.ico", MediaFamily.Image)]
    [InlineData("scan.tiff", MediaFamily.Image)]
    [InlineData("notes.txt", MediaFamily.Unknown)]
    [InlineData("archiv.zip", MediaFamily.Unknown)]
    [InlineData("keine-endung", MediaFamily.Unknown)]
    public void Classify_erkennt_die_gattung(string path, MediaFamily expected)
        => Assert.Equal(expected, FileClassifier.Classify(path));

    [Fact]
    public void Video_bietet_drei_kategorien()
    {
        var cats = FileClassifier.CategoriesForFile("Garten.mp4");
        Assert.Equal([CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image], cats);
    }

    [Fact]
    public void Audio_bietet_nur_audio_umwandeln()
        => Assert.Equal([CategoryKind.Audio], FileClassifier.CategoriesForFile("lied.mp3"));

    [Fact]
    public void Bild_bietet_nur_bild_umwandeln()
        => Assert.Equal([CategoryKind.Image], FileClassifier.CategoriesForFile("foto.webp"));

    [Fact]
    public void Unbekannt_hat_keine_kategorie()
        => Assert.Empty(FileClassifier.CategoriesForFile("dokument.docx"));
}
