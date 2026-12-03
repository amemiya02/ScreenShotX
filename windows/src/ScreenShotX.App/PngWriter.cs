using System.Buffers.Binary;
using System.IO.Compression;

namespace ScreenShotX.App;

/// <summary>
/// Minimal PNG encoder: 8-bit RGB, or RGB with alpha for pins that have transparency.
/// </summary>
internal static class PngWriter
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    /// <summary>Writes a top-down BGRA image. The alpha channel is ignored unless keepAlpha is set.</summary>
    public static void Write(string path, ReadOnlySpan<byte> bgra, int width, int height, bool keepAlpha = false)
    {
        using var file = File.Create(path);
        Write(file, bgra, width, height, keepAlpha);
    }

    /// <summary>The same, into a stream.</summary>
    public static void Write(Stream file, ReadOnlySpan<byte> bgra, int width, int height, bool keepAlpha = false)
    {
        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; // bit depth
        header[9] = (byte)(keepAlpha ? 6 : 2); // colour type: RGB with alpha, or RGB
        WriteChunk(file, "IHDR", header);

        int channels = keepAlpha ? 4 : 3;
        using var data = new MemoryStream();
        using (var zlib = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
        {
            // Each scanline is prefixed with its filter type (0 = none).
            var row = new byte[1 + width * channels];
            for (int y = 0; y < height; y++)
            {
                var src = bgra.Slice(y * width * 4, width * 4);
                for (int x = 0; x < width; x++)
                {
                    row[1 + x * channels] = src[x * 4 + 2];
                    row[2 + x * channels] = src[x * 4 + 1];
                    row[3 + x * channels] = src[x * 4];
                    if (keepAlpha) row[4 + x * channels] = src[x * 4 + 3];
                }
                zlib.Write(row);
            }
        }
        WriteChunk(file, "IDAT", data.GetBuffer().AsSpan(0, (int)data.Length));
        WriteChunk(file, "IEND", []);
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> payload)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, payload.Length);
        stream.Write(word);

        Span<byte> tag = [(byte)type[0], (byte)type[1], (byte)type[2], (byte)type[3]];
        stream.Write(tag);
        stream.Write(payload);

        uint crc = Crc(Crc(0xFFFFFFFF, tag), payload) ^ 0xFFFFFFFF;
        BinaryPrimitives.WriteUInt32BigEndian(word, crc);
        stream.Write(word);
    }

    private static uint Crc(uint crc, ReadOnlySpan<byte> bytes)
    {
        foreach (byte b in bytes) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
