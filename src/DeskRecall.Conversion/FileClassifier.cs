namespace DeskRecall.Conversion;

/// <remarks>PDF ist in Desk Control (noch) nicht enthalten: .pdf gilt als nicht unterstützt.</remarks>
public enum MediaFamily { Unknown, Audio, Video, Image }

public enum CategoryKind { Video, Audio, Image }

/// <summary>Erkennt die Mediengattung anhand der Dateiendung und liefert sinnvolle Kategorien.</summary>
public static class FileClassifier
{
    static readonly Dictionary<string, MediaFamily> Map = CreateMap();

    static Dictionary<string, MediaFamily> CreateMap()
    {
        var map = new Dictionary<string, MediaFamily>(StringComparer.OrdinalIgnoreCase);
        Add(map, MediaFamily.Video, ".mp4", ".mkv", ".mov", ".webm", ".avi", ".wmv", ".m4v", ".mpg", ".mpeg", ".ts", ".m2ts", ".3gp", ".flv", ".mts", ".vob");
        Add(map, MediaFamily.Audio, ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".wma", ".opus", ".aiff", ".aif", ".oga", ".mka", ".oga", ".ac3", ".ape");
        Add(map, MediaFamily.Image, ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".jfif", ".jpe");
        return map;
    }

    static void Add(Dictionary<string, MediaFamily> map, MediaFamily family, params string[] extensions)
    {
        foreach (var ext in extensions) map[ext] = family;
    }

    public static string ExtensionOf(string pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName)) return string.Empty;
        return Path.GetExtension(pathOrName).ToLowerInvariant();
    }

    public static MediaFamily Classify(string pathOrName)
    {
        var ext = ExtensionOf(pathOrName);
        return ext.Length > 0 && Map.TryGetValue(ext, out var family) ? family : MediaFamily.Unknown;
    }

    public static bool IsSupported(string pathOrName) => Classify(pathOrName) != MediaFamily.Unknown;

    public static IReadOnlyList<CategoryKind> CategoriesFor(MediaFamily family) => family switch
    {
        MediaFamily.Video => [CategoryKind.Video, CategoryKind.Audio, CategoryKind.Image],
        MediaFamily.Audio => [CategoryKind.Audio],
        MediaFamily.Image => [CategoryKind.Image],
        _ => []
    };

    public static IReadOnlyList<CategoryKind> CategoriesForFile(string pathOrName)
        => CategoriesFor(Classify(pathOrName));
}
