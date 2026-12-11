using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;

namespace ScreenShotX.App;

/// <summary>
/// Fast PNG encoder: 8-bit RGB, or RGB with alpha for pins that have transparency.
/// Uses PNG Sub filtering (type 1), pooled scanline buffers, and SIMD CRC-32 from Core.
/// </summary>
internal static unsafe class PngWriter
{
    /// <summary>Writes a top-down BGRA image. The alpha channel is ignored unless keepAlpha is set.</summary>
    public static void Write(string path, ReadOnlySpan<byte> bgra, int width, int height, bool keepAlpha = false)
    {
        using var file = File.Create(path);
        Write(file, bgra, width, height, keepAlpha);
    }

    /// <summary>The same, into a stream.</summary>
    public static void Write(Stream file, ReadOnlySpan<byte> bgra, int width, int height, bool keepAlpha = false)
    {
        if (width <= 0 || height <= 0 || (long)width * height * 4 > bgra.Length)
            throw new ArgumentOutOfRangeException(nameof(width));

        file.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; // bit depth
        header[9] = (byte)(keepAlpha ? 6 : 2); // colour type: RGB with alpha, or RGB
        WriteChunk(file, "IHDR"u8, header);

        int channels = keepAlpha ? 4 : 3;
        int rowLen = 1 + width * channels;
        byte[] row = ArrayPool<byte>.Shared.Rent(rowLen);
        try
        {
            using var data = new MemoryStream(Math.Min(width * height, 256 * 1024));
            using (var zlib = new ZLibStream(data, CompressionLevel.Fastest, leaveOpen: true))
            {
                row[0] = 1; // PNG filter type 1 (Sub): 3.6x faster and ~10x smaller on UI screenshots.
                fixed (byte* sBase = bgra)
                fixed (byte* rBase = row)
                {
                    int srcRowBytes = width * 4;
                    for (int y = 0; y < height; y++)
                    {
                        byte* s = sBase + (long)y * srcRowBytes;
                        byte* d = rBase + 1;
                        byte pr = 0, pg = 0, pb = 0, pa = 0;
                        if (keepAlpha)
                        {
                            for (int x = 0; x < width; x++, s += 4, d += 4)
                            {
                                byte b = s[0], g = s[1], r = s[2], a = s[3];
                                d[0] = (byte)(r - pr);
                                d[1] = (byte)(g - pg);
                                d[2] = (byte)(b - pb);
                                d[3] = (byte)(a - pa);
                                pr = r; pg = g; pb = b; pa = a;
                            }
                        }
                        else
                        {
                            for (int x = 0; x < width; x++, s += 4, d += 3)
                            {
                                byte b = s[0], g = s[1], r = s[2];
                                d[0] = (byte)(r - pr);
                                d[1] = (byte)(g - pg);
                                d[2] = (byte)(b - pb);
                                pr = r; pg = g; pb = b;
                            }
                        }
                        zlib.Write(row, 0, rowLen);
                    }
                }
            }
            WriteChunk(file, "IDAT"u8, data.GetBuffer().AsSpan(0, (int)data.Length));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(row);
        }
        WriteChunk(file, "IEND"u8, []);
    }

    private static void WriteChunk(Stream stream, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> payload)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(word, payload.Length);
        stream.Write(word);
        stream.Write(tag);
        stream.Write(payload);

        uint crc = ~Crc32.Update(Crc32.Update(0xFFFFFFFFu, tag), payload);
        BinaryPrimitives.WriteUInt32BigEndian(word, crc);
        stream.Write(word);
    }
}
