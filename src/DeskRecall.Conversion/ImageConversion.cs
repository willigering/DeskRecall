using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Bmp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.Formats.Tiff;
using SixLabors.ImageSharp.Formats.Webp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing.Processors.Quantization;
using SixLabors.ImageSharp.Processing;

namespace DeskRecall.Conversion;

public sealed record ImageResult(long SourceBytes, long OutputBytes)
{
    public bool Smaller => OutputBytes < SourceBytes;
    public double SavedFraction => SourceBytes > 0 ? 1.0 - (double)OutputBytes / SourceBytes : 0;
}

/// <summary>Bildumwandlung mit ImageSharp – ohne externe Werkzeuge.</summary>
public static class ImageConversion
{
    /// <summary>Liest die ganze Datei in den Speicher und gibt sie sofort wieder frei (auch wenn ein anderes Programm sie geöffnet hat).</summary>
    public static byte[] ReadAllBytesShared(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var ms = new MemoryStream();
        fs.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Lädt ein Bild aus dem Speicher; ICO-Dateien über den eigenen Leser.</summary>
    static Image LoadImage(string path)
    {
        var bytes = ReadAllBytesShared(path);
        if (IcoReader.IsIco(bytes)) return IcoReader.Decode(bytes);
        return Image.Load(bytes);
    }

    public static MediaInfo Probe(string path)
    {
        using var image = LoadImage(path);
        return new MediaInfo
        {
            Width = image.Width,
            Height = image.Height,
            FileSize = new FileInfo(path).Length,
            HasVideo = false,
            HasAudio = false
        };
    }

    public static ImageResult Convert(string inputPath, string outputPath, ConversionProfile profile, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourceBytes = new FileInfo(inputPath).Length;
        var targetExt = FileClassifier.ExtensionOf(outputPath).TrimStart('.');
        var smartFormat = targetExt is "jpg" or "jpeg" or "png" or "webp";
        if (profile.Settings.SmartShrink && smartFormat)
        {
            var dirSmart = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dirSmart)) Directory.CreateDirectory(dirSmart);
            SmartConvert(inputPath, outputPath, profile, targetExt, sourceBytes, cancellationToken);
        }
        else
        {
            ConvertPlain(inputPath, outputPath, profile, cancellationToken);
        }
        return new ImageResult(sourceBytes, new FileInfo(outputPath).Length);
    }

    /// <summary>
    /// Sucht die höchste Qualität, die das Ergebnis mindestens 10 % kleiner als das Original macht.
    /// Schafft das keine Stufe, bleibt die kleinste gefundene Variante übrig.
    /// </summary>
    static void SmartConvert(string inputPath, string outputPath, ConversionProfile profile, string ext, long sourceBytes, CancellationToken ct)
    {
        using var image = LoadImage(inputPath);
        image.Mutate(c => c.AutoOrient());
        ApplyResize(image, profile.Settings.MaxImageEdge, null);

        var target = (long)(sourceBytes * 0.9);
        var sourceExt = FileClassifier.ExtensionOf(inputPath).TrimStart('.');
        var photoLike = sourceExt is "jpg" or "jpeg";
        byte[]? best = null;
        var scale = 1.0;

        for (var step = 0; step < 5; step++)
        {
            ct.ThrowIfCancellationRequested();
            Image? scaled = null;
            var work = image;
            if (step > 0)
            {
                // Auflösung nur bei großen Originalen als letzter Ausweg verringern; bei winzigen Dateien lohnt der Qualitätsverlust nicht.
                if (sourceBytes < 200_000) break;
                scale *= 0.85;
                var w = Math.Max(16, (int)Math.Round(image.Width * scale));
                var h = Math.Max(16, (int)Math.Round(image.Height * scale));
                if (w >= image.Width && h >= image.Height) break;
                scaled = image.Clone(c => c.Resize(w, h));
                work = scaled;
            }
            try
            {
                foreach (var bytes in Candidates(work, ext, profile.Settings, photoLike, step))
                {
                    ct.ThrowIfCancellationRequested();
                    if (best is null || bytes.Length < best.Length) best = bytes;
                    if (bytes.Length <= target)
                    {
                        WriteBytes(outputPath, bytes);
                        return;
                    }
                }
            }
            finally { scaled?.Dispose(); }
        }
        WriteBytes(outputPath, best ?? throw new InvalidOperationException("Das Bild konnte nicht komprimiert werden."));
    }

    static IEnumerable<byte[]> Candidates(Image image, string ext, EncoderSettings s, bool photoLike, int step)
    {
        var q0 = Math.Clamp(s.ImageQuality ?? 85, 20, 100);
        int[] qualities = step == 0
            ? new[] { q0, q0 - 10, q0 - 20, 50, 40 }.Where(q => q >= 30).Distinct().OrderByDescending(q => q).ToArray()
            : [Math.Min(q0, 70), 55];

        switch (ext)
        {
            case "jpg":
            case "jpeg":
                using (var flat = FlattenedClone(image))
                {
                    foreach (var q in qualities)
                        yield return Encode(flat, new JpegEncoder { Quality = q });
                }
                break;

            case "webp":
                if (step == 0 && !photoLike && (long)image.Width * image.Height <= 8_000_000)
                    yield return Encode(image, new WebpEncoder { FileFormat = WebpFileFormatType.Lossless });
                foreach (var q in qualities)
                    yield return Encode(image, new WebpEncoder { FileFormat = WebpFileFormatType.Lossy, Quality = q });
                break;

            case "png":
                if (step == 0)
                    yield return Encode(image, new PngEncoder { CompressionLevel = PngCompressionLevel.BestCompression, FilterMethod = PngFilterMethod.Adaptive });
                foreach (var colors in step == 0 ? new[] { 256, 128, 64 } : new[] { 256, 128 })
                {
                    yield return Encode(image, new PngEncoder
                    {
                        CompressionLevel = PngCompressionLevel.BestCompression,
                        FilterMethod = PngFilterMethod.Adaptive,
                        ColorType = PngColorType.Palette,
                        Quantizer = new WuQuantizer(new QuantizerOptions { MaxColors = colors })
                    });
                }
                break;
        }
    }

    static Image FlattenedClone(Image image)
    {
        var clone = image.Clone(c => c.BackgroundColor(Color.White));
        return clone;
    }

    static byte[] Encode(Image image, SixLabors.ImageSharp.Formats.IImageEncoder encoder)
    {
        using var ms = new MemoryStream();
        image.Save(ms, encoder);
        return ms.ToArray();
    }

    static void ConvertPlain(string inputPath, string outputPath, ConversionProfile profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ext = FileClassifier.ExtensionOf(outputPath).TrimStart('.');
        using var image = LoadImage(inputPath);
        image.Mutate(c => c.AutoOrient());
        ApplyResize(image, profile.Settings.MaxImageEdge, profile.Settings.IcoSizes);
        cancellationToken.ThrowIfCancellationRequested();

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // Erst vollständig in den Speicher kodieren, dann schreiben: eine halb geschriebene Datei bleibt so nie liegen.
        byte[] bytes;
        using (var ms = new MemoryStream())
        {
            switch (ext)
            {
                case "jpg":
                case "jpeg":
                    FlattenOnWhite(image);
                    image.Save(ms, new JpegEncoder { Quality = profile.Settings.ImageQuality ?? 90 });
                    break;
                case "png":
                    image.Save(ms, new PngEncoder { CompressionLevel = ToPngLevel(profile.Settings.PngCompression) });
                    break;
                case "webp":
                    image.Save(ms, new WebpEncoder { Quality = profile.Settings.ImageQuality ?? 90 });
                    break;
                case "bmp":
                    // BMP speichert keine brauchbare Transparenz: durchsichtige Stellen werden weiß.
                    FlattenOnWhite(image);
                    image.Save(ms, new BmpEncoder { BitsPerPixel = BmpBitsPerPixel.Pixel24 });
                    break;
                case "gif":
                    // Durchsichtige Stellen behalten, halb durchsichtige auf Weiß legen (GIF kennt nur ganz oder gar nicht durchsichtig).
                    PrepareGifTransparency(image);
                    image.Save(ms, new GifEncoder { ColorTableMode = GifColorTableMode.Local });
                    break;
                case "tif":
                case "tiff":
                    FlattenOnWhite(image);
                    image.Save(ms, new TiffEncoder());
                    break;
                case "ico":
                    WriteIco(image, ms, profile.Settings.IcoSizes ?? [16, 32, 48, 256]);
                    break;
                default:
                    throw new NotSupportedException("Dieses Bildformat wird nicht unterstützt: " + ext);
            }
            bytes = ms.ToArray();
        }
        WriteBytes(outputPath, bytes);
    }

    static void PrepareGifTransparency(Image image)
    {
        if (image is Image<Rgba32> rgba)
        {
            rgba.ProcessPixelRows(acc =>
            {
                for (var y = 0; y < acc.Height; y++)
                {
                    var row = acc.GetRowSpan(y);
                    for (var x = 0; x < row.Length; x++)
                    {
                        ref var px = ref row[x];
                        if (px.A < 128) px = new Rgba32(0, 0, 0, 0);
                        else if (px.A < 255)
                        {
                            var a = px.A / 255f;
                            px = new Rgba32((byte)(px.R * a + 255 * (1 - a)), (byte)(px.G * a + 255 * (1 - a)), (byte)(px.B * a + 255 * (1 - a)), 255);
                        }
                    }
                }
            });
            return;
        }
        using var clone = image.CloneAs<Rgba32>();
        PrepareGifTransparency(clone);
        // andere Pixelformate: über Klon nicht zurückschreibbar, daher Weiß als sichere Wahl
        FlattenOnWhite(image);
    }

    /// <summary>Legt durchsichtige Stellen auf weißen Hintergrund (für JPG und BMP, die keine Transparenz kennen).</summary>
    static void FlattenOnWhite(Image image)
        => image.Mutate(c => c.BackgroundColor(Color.White));

    /// <summary>Schreibt erst in eine Nebendatei und benennt sie dann um. Ein schreibgeschütztes Ziel wird vorher freigegeben.</summary>
    static void WriteBytes(string outputPath, byte[] bytes)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = outputPath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(outputPath))
            {
                var attr = File.GetAttributes(outputPath);
                if ((attr & FileAttributes.ReadOnly) != 0) File.SetAttributes(outputPath, attr & ~FileAttributes.ReadOnly);
            }
            File.Move(tmp, outputPath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
        }
    }

    static void ApplyResize(Image image, int? maxEdge, int[]? icoSizes)
    {
        if (icoSizes is { Length: > 0 }) return; // ICO skaliert je Größe selbst
        if (maxEdge is null or <= 0) return;
        if (image.Width <= maxEdge && image.Height <= maxEdge) return;
        var longest = Math.Max(image.Width, image.Height);
        var scale = maxEdge.Value / (double)longest;
        var w = Math.Max(1, (int)Math.Round(image.Width * scale));
        var h = Math.Max(1, (int)Math.Round(image.Height * scale));
        image.Mutate(c => c.Resize(w, h));
    }

    static PngCompressionLevel ToPngLevel(int? value)
    {
        var v = Math.Clamp(value ?? 6, 0, 9);
        return (PngCompressionLevel)v;
    }

    static void WriteIco(Image source, Stream output, int[] sizes)
    {
        var images = new List<(int Width, byte[] Png)>(sizes.Length);
        foreach (var size in sizes.Distinct().OrderBy(s => s))
        {
            if (size <= 0) continue;
            using var frame = source.CloneAs<Rgba32>();
            frame.Mutate(c => c.Resize(new ResizeOptions
            {
                Size = new Size(size, size),
                Mode = ResizeMode.Pad,
                PadColor = Color.Transparent,
                Sampler = KnownResamplers.Lanczos3
            }));
            using var ms = new MemoryStream();
            frame.Save(ms, new PngEncoder());
            images.Add((size, ms.ToArray()));
        }
        IcoWriter.Write(output, images);
    }
}
