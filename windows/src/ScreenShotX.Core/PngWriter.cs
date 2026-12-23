using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ScreenShotX.Core;

/// <summary>
/// Writes PNG files: 8-bit RGB, or RGB with alpha for pins that have transparency.
///
/// The picture is cut into bands of rows that are compressed side by side. A PNG's data is one
/// zlib stream, and a deflate stream may be made of pieces that each end on a whole byte (a
/// "sync flush"), so the bands' pieces, one after another, are that one stream. Each is written
/// as a data chunk of its own; what is in memory at any time is a few bands, not the picture.
/// </summary>
public static unsafe class PngWriter
{
    // Below the least, a band's own start costs file size; above the most, memory.
    private const int LeastBand = 128 * 1024, MostBand = 1024 * 1024;
    private const byte FilterSub = 1;

    /// <summary>Writes a top-down BGRA image. The alpha channel is ignored unless keepAlpha is set.</summary>
    public static void Write(Stream file, byte[] bgra, int width, int height, bool keepAlpha = false)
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
        WriteChunk(file, "IDAT"u8, [0x78, 0x01]); // the zlib header

        int rowBytes = 1 + width * (keepAlpha ? 4 : 3);
        // One band for every processor, so that they all end at about the same time.
        long bandBytes = Math.Clamp((long)rowBytes * height / Environment.ProcessorCount, LeastBand, MostBand);
        int bandRows = (int)Math.Clamp((bandBytes + rowBytes - 1) / rowBytes, 1, height);
        int bands = (height + bandRows - 1) / bandRows;
        int together = Math.Min(bands, Environment.ProcessorCount);
        var done = new (MemoryStream Data, uint Check, long Length)[together];
        for (int i = 0; i < together; i++) done[i].Data = new MemoryStream();

        uint check = 1;
        for (int first = 0; first < bands; first += together)
        {
            int count = Math.Min(together, bands - first);
            Parallel.For(0, count, i =>
            {
                int top = (first + i) * bandRows, bottom = Math.Min(top + bandRows, height);
                (done[i].Check, done[i].Length) = Compress(done[i].Data, bgra, width, top, bottom, rowBytes, keepAlpha);
            });
            for (int i = 0; i < count; i++)
            {
                var (data, bandCheck, length) = done[i];
                WriteChunk(file, "IDAT"u8, data.GetBuffer().AsSpan(0, (int)data.Length));
                check = Adler32.Combine(check, bandCheck, length);
            }
        }

        // An empty last block ends the deflate stream; the check value ends the zlib stream.
        Span<byte> end = [0x03, 0x00, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32BigEndian(end[2..], check);
        WriteChunk(file, "IDAT"u8, end);
        WriteChunk(file, "IEND"u8, []);
    }

    // Filters and compresses some rows. Returns the check value and length of what was compressed.
    private static (uint Check, long Length) Compress(MemoryStream data, byte[] bgra, int width, int top, int bottom, int rowBytes, bool keepAlpha)
    {
        int length = (bottom - top) * rowBytes;
        // The vector loop writes a few bytes past a row's end.
        byte[] filtered = ArrayPool<byte>.Shared.Rent(length + 16);
        try
        {
            fixed (byte* source = bgra)
            fixed (byte* target = filtered)
            {
                for (int y = top; y < bottom; y++)
                {
                    byte* row = target + (long)(y - top) * rowBytes;
                    row[0] = FilterSub;
                    Filter((uint*)source + (long)y * width, row + 1, width, keepAlpha);
                }
            }
            data.SetLength(0);
            long flushed;
            using (var deflate = new DeflateStream(data, CompressionLevel.Fastest, leaveOpen: true))
            {
                deflate.Write(filtered, 0, length);
                deflate.Flush();
                flushed = data.Length;
            }
            // Closing the compressor marks the end of a stream; the stream goes on in the next band.
            data.SetLength(flushed);
            return (Adler32.Compute(filtered.AsSpan(0, length)), length);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(filtered);
        }
    }

    /// <summary>
    /// The PNG filter "Sub": each pixel as its difference to the one before it. On pictures of a
    /// screen this makes much smaller files than unfiltered rows, for next to no time.
    /// </summary>
    private static void Filter(uint* row, byte* target, int width, bool keepAlpha)
    {
        int size = keepAlpha ? 4 : 3;
        // BGRA to RGBA, or to RGB with four bytes of nothing at the end.
        var order = keepAlpha
            ? Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15)
            : Vector128.Create((byte)2, 1, 0, 6, 5, 4, 10, 9, 8, 14, 13, 12, 0x80, 0x80, 0x80, 0x80);
        Single(row[0], 0, target);
        int x = 1;
        for (; x <= width - 4; x += 4)
        {
            var difference = Vector128.Load(row + x).AsByte() - Vector128.Load(row + x - 1).AsByte();
            Ssse3.Shuffle(difference, order).Store(target + x * size);
        }
        for (; x < width; x++) Single(row[x], row[x - 1], target + x * size);

        void Single(uint pixel, uint before, byte* to)
        {
            to[0] = (byte)((pixel >> 16) - (before >> 16));
            to[1] = (byte)((pixel >> 8) - (before >> 8));
            to[2] = (byte)(pixel - before);
            if (keepAlpha) to[3] = (byte)((pixel >> 24) - (before >> 24));
        }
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
