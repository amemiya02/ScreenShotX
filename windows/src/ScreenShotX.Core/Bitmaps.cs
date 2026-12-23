using System.Buffers.Binary;

namespace ScreenShotX.Core;

/// <summary>The bitmap programs exchange on the clipboard (CF_DIB): a BMP file without the file header.</summary>
public static unsafe class Bitmaps
{
    private const int FileHeader = 14, InfoHeader = 40;
    private const int BitFields = 3, AlphaBitFields = 6;

    /// <summary>The bitmap as a BMP file, or null when it is not one: the pixels must begin inside of what there is.</summary>
    public static byte[]? AsFile(ReadOnlySpan<byte> dib)
    {
        if (dib.Length < InfoHeader) return null;
        uint header = BinaryPrimitives.ReadUInt32LittleEndian(dib);
        if (header < InfoHeader || header > dib.Length) return null;
        ushort bits = BinaryPrimitives.ReadUInt16LittleEndian(dib[14..]);
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(dib[16..]), colours = BinaryPrimitives.ReadUInt32LittleEndian(dib[32..]);

        // Between the header and the pixels: the masks, when the header is too small to hold them, and the palette.
        long pixels = header;
        if (header == InfoHeader) pixels += compression switch { BitFields => 12, AlphaBitFields => 16, _ => 0 };
        if (colours == 0 && bits is > 0 and <= 8) colours = 1u << bits;
        pixels += colours * 4L;
        if (pixels >= dib.Length) return null;

        var file = new byte[FileHeader + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2), file.Length);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(10), FileHeader + (int)pixels);
        dib.CopyTo(file.AsSpan(FileHeader));
        return file;
    }

    /// <summary>The size of a picture as such a bitmap.</summary>
    public static int Size(int width, int height) => checked(InfoHeader + width * height * 4);

    /// <summary>Writes a top-down BGRA picture as such a bitmap: 32 bits per pixel, the last row first as is the custom there.</summary>
    public static void Write(ReadOnlySpan<byte> bgra, int width, int height, Span<byte> target)
    {
        var header = target[..InfoHeader];
        header.Clear();
        BinaryPrimitives.WriteInt32LittleEndian(header, InfoHeader);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(header[8..], height);
        BinaryPrimitives.WriteInt16LittleEndian(header[12..], 1); // planes
        BinaryPrimitives.WriteInt16LittleEndian(header[14..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(header[20..], width * height * 4);
        int stride = width * 4;
        for (int y = 0; y < height; y++)
            bgra.Slice((height - 1 - y) * stride, stride).CopyTo(target[(InfoHeader + y * stride)..]);
    }

    /// <summary>The file names in a list of copied or dropped files (CF_HDROP).</summary>
    public static List<string> FileNames(ReadOnlySpan<byte> drop)
    {
        // A header of 20 bytes: where the names begin, a point, a flag nobody needs here, and whether they are UTF-16.
        var files = new List<string>();
        if (drop.Length < 20) return files;
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(drop);
        bool wide = BinaryPrimitives.ReadInt32LittleEndian(drop[16..]) != 0;
        if (start < 20 || start >= drop.Length) return files;
        var names = drop[(int)start..];
        string all = wide ? System.Text.Encoding.Unicode.GetString(names[..(names.Length & ~1)]) : System.Text.Encoding.Default.GetString(names);
        foreach (string name in all.Split('\0'))
        {
            if (name.Length == 0) break; // the list ends with an empty name
            files.Add(name);
        }
        return files;
    }
}
