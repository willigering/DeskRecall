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
    public static MediaInfo Probe(string path)
    {
        using var image = Image.Load(path);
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
        using var image = Image.Load(inputPath);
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
                        File.WriteAllBytes(outputPath, bytes);
                        return;
                    }
                }
            }
            finally { scaled?.Dispose(); }
        }
        File.WriteAllBytes(outputPath, best ?? throw new InvalidOperationException("Das Bild konnte nicht komprimiert werden."));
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
                foreach (var q in qualities)
                    yield return Encode(image, new JpegEncoder { Quality = q });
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
        using var image = Image.Load(inputPath);
        image.Mutate(c => c.AutoOrient());
        ApplyResize(image, profile.Settings.MaxImageEdge, profile.Settings.IcoSizes);
        cancellationToken.ThrowIfCancellationRequested();

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        switch (ext)
        {
            case "jpg":
            case "jpeg":
                image.Save(outputPath, new JpegEncoder { Quality = profile.Settings.ImageQuality ?? 90 });
                break;
            case "png":
                image.Save(outputPath, new PngEncoder { CompressionLevel = ToPngLevel(profile.Settings.PngCompression) });
                break;
            case "webp":
                image.Save(outputPath, new WebpEncoder { Quality = profile.Settings.ImageQuality ?? 90 });
                break;
            case "bmp":
                image.Save(outputPath, new BmpEncoder());
                break;
            case "gif":
                image.Save(outputPath, new GifEncoder());
                break;
            case "tif":
            case "tiff":
                image.Save(outputPath, new TiffEncoder());
                break;
            case "ico":
                WriteIco(image, outputPath, profile.Settings.IcoSizes ?? [16, 32, 48, 256]);
                break;
            default:
                throw new NotSupportedException("Dieses Bildformat wird nicht unterstützt: " + ext);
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

    static void WriteIco(Image source, string outputPath, int[] sizes)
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
        IcoWriter.Write(outputPath, images);
    }
}
