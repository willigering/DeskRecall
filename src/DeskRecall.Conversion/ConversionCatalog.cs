namespace DeskRecall.Conversion;

/// <summary>Liefert nur sinnvolle Zielformate und Qualitätsprofile je Dateityp und Kategorie.</summary>
public static class ConversionCatalog
{
    public static IReadOnlyList<OutputFormat> FormatsFor(MediaFamily family, CategoryKind category)
    {
        if (family == MediaFamily.Unknown) return [];
        return (family, category) switch
        {
            (MediaFamily.Video, CategoryKind.Video) => VideoFormats(),
            (MediaFamily.Video, CategoryKind.Audio) => AudioFromVideoFormats(),
            (MediaFamily.Video, CategoryKind.Image) => FrameFormats(),
            (MediaFamily.Audio, CategoryKind.Audio) => AudioFormats(),
            (MediaFamily.Image, CategoryKind.Image) => ImageFormats(),
            _ => []
        };
    }

    public static OutputFormat? FindFormat(MediaFamily family, CategoryKind category, string formatId)
        => FormatsFor(family, category).FirstOrDefault(f => string.Equals(f.Id, formatId, StringComparison.OrdinalIgnoreCase));

    public static ConversionProfile? FindProfile(OutputFormat format, string profileId)
        => format.Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));

    static OutputFormat Mp3() => new("mp3", "MP3", ".mp3", CategoryKind.Audio,
    [
        P("high", "Hohe Qualität", "160 kbit/s", false, new EncoderSettings { AudioBitrateKbps = 160, AudioCodec = "libmp3lame" }),
        P("balanced", "Ausgewogen", "128 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 128, AudioCodec = "libmp3lame" }),
        P("small", "Kleine Datei", "96 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 96, AudioCodec = "libmp3lame" }),
        P("tiny", "Sehr klein", "64 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 64, AudioCodec = "libmp3lame" }),
    ]);

    static OutputFormat M4a() => new("m4a", "M4A (AAC)", ".m4a", CategoryKind.Audio,
    [
        P("high", "Hohe Qualität", "128 kbit/s", false, new EncoderSettings { AudioBitrateKbps = 128, AudioCodec = "aac" }),
        P("small", "Kleine Datei", "80 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 80, AudioCodec = "aac" }),
        P("tiny", "Sehr klein", "48 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 48, AudioCodec = "aac" }),
    ]);

    static OutputFormat Opus() => new("opus", "Opus", ".opus", CategoryKind.Audio,
    [
        P("high", "Hohe Qualität", "96 kbit/s", false, new EncoderSettings { AudioBitrateKbps = 96, AudioCodec = "libopus" }),
        P("small", "Kleine Datei", "48 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 48, AudioCodec = "libopus" }),
        P("tiny", "Sehr klein", "24 kbit/s (Sprache)", true, new EncoderSettings { AudioBitrateKbps = 24, AudioCodec = "libopus", AudioChannels = 1 }),
    ]);

    static OutputFormat Ogg() => new("ogg", "OGG (Vorbis)", ".ogg", CategoryKind.Audio,
    [
        P("high", "Hohe Qualität", "128 kbit/s", false, new EncoderSettings { AudioBitrateKbps = 128, AudioCodec = "libvorbis" }),
        P("small", "Kleine Datei", "80 kbit/s", true, new EncoderSettings { AudioBitrateKbps = 80, AudioCodec = "libvorbis" }),
    ]);

    // Nur Formate, die eine Datei kleiner machen: kein WAV/FLAC, keine verlustfreie Vergrößerung.
    static IReadOnlyList<OutputFormat> AudioFormats() => [Mp3(), M4a(), Opus(), Ogg()];

    static IReadOnlyList<OutputFormat> AudioFromVideoFormats() => [Mp3(), M4a(), Opus()];

    static IReadOnlyList<OutputFormat> VideoFormats() =>
    [
        new("mp4", "MP4", ".mp4", CategoryKind.Video,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { VideoCodec = "libx264", Crf = 18, Preset = "medium", AudioCodec = "aac", VideoAudioBitrateKbps = 192 }),
            P("balanced", "Ausgewogen", null, false, new EncoderSettings { VideoCodec = "libx264", Crf = 23, Preset = "medium", AudioCodec = "aac", VideoAudioBitrateKbps = 160 }),
            P("small", "Kleine Datei", "720p", true, new EncoderSettings { VideoCodec = "libx264", Crf = 28, Preset = "medium", MaxHeight = 720, AudioCodec = "aac", VideoAudioBitrateKbps = 96 }),
            P("tiny", "Sehr klein", "480p", true, new EncoderSettings { VideoCodec = "libx264", Crf = 32, Preset = "medium", MaxHeight = 480, AudioCodec = "aac", VideoAudioBitrateKbps = 64 }),
        ]),
        new("hevc", "MP4 (H.265)", ".mp4", CategoryKind.Video,
        [
            P("balanced", "Ausgewogen", "ca. 40 % kleiner als H.264", true, new EncoderSettings { VideoCodec = "libx265", Crf = 26, Preset = "medium", AudioCodec = "aac", VideoAudioBitrateKbps = 128 }),
            P("small", "Kleine Datei", "720p", true, new EncoderSettings { VideoCodec = "libx265", Crf = 30, Preset = "medium", MaxHeight = 720, AudioCodec = "aac", VideoAudioBitrateKbps = 80 }),
            P("tiny", "Sehr klein", "480p", true, new EncoderSettings { VideoCodec = "libx265", Crf = 34, Preset = "medium", MaxHeight = 480, AudioCodec = "aac", VideoAudioBitrateKbps = 56 }),
        ]),
        new("webm", "WebM", ".webm", CategoryKind.Video,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { VideoCodec = "libvpx-vp9", Crf = 30, AudioCodec = "libopus", VideoAudioBitrateKbps = 160 }),
            P("small", "Kleine Datei", "720p", true, new EncoderSettings { VideoCodec = "libvpx-vp9", Crf = 40, MaxHeight = 720, AudioCodec = "libopus", VideoAudioBitrateKbps = 96 }),
            P("tiny", "Sehr klein", "480p", true, new EncoderSettings { VideoCodec = "libvpx-vp9", Crf = 46, MaxHeight = 480, AudioCodec = "libopus", VideoAudioBitrateKbps = 48 }),
        ]),
        new("mkv", "MKV", ".mkv", CategoryKind.Video,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { VideoCodec = "libx264", Crf = 18, Preset = "medium", AudioCodec = "aac", VideoAudioBitrateKbps = 192 }),
            P("small", "Kleine Datei", "720p", true, new EncoderSettings { VideoCodec = "libx264", Crf = 28, Preset = "medium", MaxHeight = 720, AudioCodec = "aac", VideoAudioBitrateKbps = 96 }),
        ]),
        // GIF ist von Natur aus groß. Deshalb gibt es eine Größenobergrenze relativ zum Video; Auflösung und Bildrate werden dafür gesenkt.
        new("gif", "GIF", ".gif", CategoryKind.Video,
        [
            P("high", "Beste Qualität", "höchstens 110 % des Videos", false, new EncoderSettings { Fps = 20, MaxHeight = 720, GifMaxSourceRatio = 1.1 }),
            P("balanced", "Ausgewogen", "ca. 60 % des Videos", true, new EncoderSettings { Fps = 15, MaxHeight = 480, GifMaxSourceRatio = 0.6 }),
            P("small", "Kleine Datei", "ca. 30 % des Videos", true, new EncoderSettings { Fps = 10, MaxHeight = 360, GifMaxSourceRatio = 0.3 }),
        ]),
    ];

    static IReadOnlyList<OutputFormat> FrameFormats() =>
    [
        new("png", "PNG", ".png", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, PngCompression = 2 }),
            P("small", "Kleine Datei", "max. 1280 px", true, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, MaxImageEdge = 1280, PngCompression = 8 }),
        ]),
        new("jpg", "JPG", ".jpg", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, ImageQuality = 95 }),
            P("small", "Kleine Datei", "1280 px / 80 %", true, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, ImageQuality = 80, MaxImageEdge = 1280 }),
        ]),
        new("webp", "WebP", ".webp", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, ImageQuality = 95 }),
            P("small", "Kleine Datei", "1280 px / 75 %", true, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, ImageQuality = 75, MaxImageEdge = 1280 }),
        ]),
        new("bmp", "BMP", ".bmp", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1 }),
            P("small", "Kleine Datei", "max. 1280 px", true, new EncoderSettings { ExportFrame = true, FrameAtSeconds = 1, MaxImageEdge = 1280 }),
        ]),
    ];

    static IReadOnlyList<OutputFormat> ImageFormats() =>
    [
        new("png", "PNG", ".png", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { PngCompression = 2 }),
            P("small", "Kleine Datei", "max. 1600 px", true, new EncoderSettings { PngCompression = 9, MaxImageEdge = 1600, SmartShrink = true }),
        ]),
        new("jpg", "JPG", ".jpg", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { ImageQuality = 95 }),
            P("balanced", "Ausgewogen", "85 % Qualität", true, new EncoderSettings { ImageQuality = 85, MaxImageEdge = 2560, SmartShrink = true }),
            P("small", "Kleine Datei", "max. 1600 px", true, new EncoderSettings { ImageQuality = 70, MaxImageEdge = 1600, SmartShrink = true }),
        ]),
        new("webp", "WebP", ".webp", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings { ImageQuality = 95 }),
            P("small", "Kleine Datei", "max. 1600 px", true, new EncoderSettings { ImageQuality = 70, MaxImageEdge = 1600, SmartShrink = true }),
        ]),
        new("bmp", "BMP", ".bmp", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings()),
            P("small", "Kleine Datei", "max. 1920 px", true, new EncoderSettings { MaxImageEdge = 1920 }),
        ]),
        new("ico", "ICO", ".ico", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", "16–256 px", false, new EncoderSettings { IcoSizes = [16, 32, 48, 256] }),
            P("small", "Kleine Datei", "16–48 px", true, new EncoderSettings { IcoSizes = [16, 32, 48] }),
        ]),
        new("gif", "GIF", ".gif", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings()),
            P("small", "Kleine Datei", "max. 1280 px", true, new EncoderSettings { MaxImageEdge = 1280 }),
        ]),
        new("tiff", "TIFF", ".tiff", CategoryKind.Image,
        [
            P("high", "Hohe Qualität", null, false, new EncoderSettings()),
            P("small", "Kleine Datei", "max. 1920 px", true, new EncoderSettings { MaxImageEdge = 1920 }),
        ]),
    ];

    static ConversionProfile P(string id, string title, string? tag, bool reduced, EncoderSettings settings)
        => new(id, title, tag, reduced, settings);
}
