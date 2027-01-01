using System.Buffers.Binary;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace DeskRecall.Conversion;

/// <summary>
/// Liest ICO-Dateien (Symbol-Dateien). ImageSharp kann ICO nicht lesen, deshalb wird hier das größte Bild
/// aus der Datei geholt: PNG-Einträge direkt, BMP-Einträge (DIB mit doppelter Höhe und Maske) selbst.
/// </summary>
public static class IcoReader
{
    public static bool IsIco(ReadOnlySpan<byte> data)
        => data.Length >= 6 && data[0] == 0 && data[1] == 0 && (data[2] == 1 || data[2] == 2) && data[3] == 0 && BinaryPrimitives.ReadUInt16LittleEndian(data[4..]) > 0;

    public static Image<Rgba32> Load(string path) => Decode(ImageConversion.ReadAllBytesShared(path));

    public static Image<Rgba32> Decode(byte[] data)
    {
        if (!IsIco(data)) throw new InvalidDataException("Die Datei ist keine gültige ICO-Datei.");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4));
        int bestIndex = -1, bestScore = -1;
        for (var i = 0; i < count; i++)
        {
            var e = 6 + 16 * i;
            if (e + 16 > data.Length) break;
            int w = data[e] == 0 ? 256 : data[e];
            int bits = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(e + 6));
            var score = w * 1000 + bits;
            if (score > bestScore) { bestScore = score; bestIndex = i; }
        }
        if (bestIndex < 0) throw new InvalidDataException("Die ICO-Datei enthält kein Bild.");
        var entry = 6 + 16 * bestIndex;
        int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(entry + 8));
        int offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(entry + 12));
        if (offset < 0 || size <= 0 || offset + size > data.Length) throw new InvalidDataException("Die ICO-Datei ist beschädigt.");
        var blob = data.AsSpan(offset, size);
        if (blob.Length > 8 && blob[0] == 0x89 && blob[1] == 0x50 && blob[2] == 0x4E && blob[3] == 0x47)
            return Image.Load<Rgba32>(blob);
        return DecodeDib(blob);
    }

    static Image<Rgba32> DecodeDib(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < 40) throw new InvalidDataException("Das Symbol in der ICO-Datei ist beschädigt.");
        int headerSize = BinaryPrimitives.ReadInt32LittleEndian(dib);
        int width = BinaryPrimitives.ReadInt32LittleEndian(dib[4..]);
        int height2 = BinaryPrimitives.ReadInt32LittleEndian(dib[8..]);
        int bitCount = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        int compression = BinaryPrimitives.ReadInt32LittleEndian(dib[16..]);
        int colorsUsed = BinaryPrimitives.ReadInt32LittleEndian(dib[32..]);
        if (compression != 0 || width <= 0 || height2 == 0) throw new InvalidDataException("Dieses Symbol-Format in der ICO-Datei wird nicht unterstützt.");
        var height = Math.Abs(height2) / 2;
        if (height <= 0) height = Math.Abs(height2);
        var bottomUp = height2 > 0;

        var paletteEntries = bitCount <= 8 ? (colorsUsed > 0 ? colorsUsed : 1 << bitCount) : 0;
        var pixelOffset = headerSize + paletteEntries * 4;
        var rowBytes = ((width * bitCount + 31) / 32) * 4;
        var maskRowBytes = ((width + 31) / 32) * 4;
        var pixelBytes = rowBytes * height;
        if (pixelOffset + pixelBytes > dib.Length) throw new InvalidDataException("Die ICO-Datei ist beschädigt.");
        var maskOffset = pixelOffset + pixelBytes;
        var hasMask = maskOffset + maskRowBytes * height <= dib.Length;

        var image = new Image<Rgba32>(width, height);
        var anyAlpha = false;
        try
        {
            for (var y = 0; y < height; y++)
            {
                var srcY = bottomUp ? height - 1 - y : y;
                var row = dib.Slice(pixelOffset + srcY * rowBytes, rowBytes);
                for (var x = 0; x < width; x++)
                {
                    Rgba32 c;
                    switch (bitCount)
                    {
                        case 32:
                            c = new Rgba32(row[x * 4 + 2], row[x * 4 + 1], row[x * 4], row[x * 4 + 3]);
                            if (row[x * 4 + 3] != 0) anyAlpha = true;
                            break;
                        case 24:
                            c = new Rgba32(row[x * 3 + 2], row[x * 3 + 1], row[x * 3], 255);
                            break;
                        case 8:
                            c = Palette(dib, headerSize, paletteEntries, row[x]);
                            break;
                        case 4:
                            c = Palette(dib, headerSize, paletteEntries, (x & 1) == 0 ? row[x / 2] >> 4 : row[x / 2] & 0x0F);
                            break;
                        case 1:
                            c = Palette(dib, headerSize, paletteEntries, (row[x / 8] >> (7 - (x & 7))) & 1);
                            break;
                        default:
                            throw new InvalidDataException("Dieses Symbol-Format in der ICO-Datei wird nicht unterstützt.");
                    }
                    image[x, y] = c;
                }
            }

            // 32-Bit-Symbole ohne Alphakanal (alles 0) und kleinere Farbtiefen nutzen die UND-Maske.
            if (hasMask && (bitCount != 32 || !anyAlpha))
            {
                for (var y = 0; y < height; y++)
                {
                    var srcY = bottomUp ? height - 1 - y : y;
                    var row = dib.Slice(maskOffset + srcY * maskRowBytes, maskRowBytes);
                    for (var x = 0; x < width; x++)
                    {
                        var transparent = ((row[x / 8] >> (7 - (x & 7))) & 1) == 1;
                        var c = image[x, y];
                        c.A = transparent ? (byte)0 : (byte)255;
                        image[x, y] = c;
                    }
                }
            }
        }
        catch
        {
            image.Dispose();
            throw;
        }
        return image;
    }

    static Rgba32 Palette(ReadOnlySpan<byte> dib, int offset, int entries, int index)
    {
        if (index >= entries) return new Rgba32(0, 0, 0, 255);
        var p = offset + index * 4;
        if (p + 4 > dib.Length) return new Rgba32(0, 0, 0, 255);
        return new Rgba32(dib[p + 2], dib[p + 1], dib[p], 255);
    }
}
