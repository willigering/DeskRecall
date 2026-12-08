using System.Buffers.Binary;

namespace DeskRecall.Conversion;

/// <summary>Schreibt ICO-Dateien mit PNG-Bildern (Windows Vista und neuer).</summary>
public static class IcoWriter
{
    public static void Write(Stream output, IReadOnlyList<(int Width, byte[] Png)> images)
    {
        if (images.Count == 0) throw new ArgumentException("Mindestens ein Bild ist nötig.", nameof(images));
        if (images.Count > 255) throw new ArgumentException("Eine ICO-Datei darf höchstens 255 Bilder enthalten.", nameof(images));

        var count = images.Count;
        var offset = 6 + 16 * count;
        var offsets = new int[count];
        for (var i = 0; i < count; i++)
        {
            offsets[i] = offset;
            offset += images[i].Png.Length;
        }

        Span<byte> header = stackalloc byte[6];
        BinaryPrimitives.WriteUInt16LittleEndian(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header[2..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[4..], (ushort)count);
        output.Write(header);

        Span<byte> entry = stackalloc byte[16];
        for (var i = 0; i < count; i++)
        {
            var (width, png) = images[i];
            entry.Clear();
            entry[0] = (byte)(width >= 256 ? 0 : width);
            entry[1] = (byte)(width >= 256 ? 0 : width);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[4..], 1);
            BinaryPrimitives.WriteUInt16LittleEndian(entry[6..], 32);
            BinaryPrimitives.WriteInt32LittleEndian(entry[8..], png.Length);
            BinaryPrimitives.WriteInt32LittleEndian(entry[12..], offsets[i]);
            output.Write(entry);
        }

        foreach (var (_, png) in images)
            output.Write(png);
    }

    public static void Write(string path, IReadOnlyList<(int Width, byte[] Png)> images)
    {
        using var fs = File.Create(path);
        Write(fs, images);
    }

    public static bool IsIco(ReadOnlySpan<byte> data)
        => data.Length >= 6
           && data[0] == 0 && data[1] == 0
           && data[2] == 1 && data[3] == 0
           && data[4] > 0;
}
