using System.Buffers.Binary;
using System.IO.Compression;

namespace ScreenShotX.Core.Tests;

public class PngWriterTests
{
    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(1, 1, true)]
    [InlineData(5, 3, false)]
    [InlineData(6, 3, true)]
    [InlineData(37, 700, false)]
    [InlineData(1001, 1300, false)]   // several bands
    [InlineData(1001, 1300, true)]
    [InlineData(200_000, 3, false)]   // a row longer than a band
    public void WhatIsWritten_ReadsBackAsTheSamePicture(int width, int height, bool keepAlpha)
    {
        var pixels = new byte[width * height * 4];
        var random = new Random(width + height);
        random.NextBytes(pixels);
        // Half flat, as screens are: long repeats across the borders of the bands.
        pixels.AsSpan(0, pixels.Length / 8 * 4).Fill(0x7F);

        using var file = new MemoryStream();
        PngWriter.Write(file, pixels, width, height, keepAlpha);
        var (gotWidth, gotHeight, got) = Decode(file.ToArray(), keepAlpha);

        Assert.Equal((width, height), (gotWidth, gotHeight));
        if (!keepAlpha)
            for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        Assert.True(pixels.AsSpan().SequenceEqual(got));
    }

    [Fact]
    public void Checks_CanBeCombined() => Property.ForAll(
        "Adler-32 of two pieces",
        r => (All: Gen.Bytes(r, 0, 20_000), Cut: r.NextDouble()),
        tc =>
        {
            int cut = (int)(tc.All.Length * tc.Cut);
            uint first = Adler32.Compute(tc.All.AsSpan(0, cut)), second = Adler32.Compute(tc.All.AsSpan(cut));
            Assert.Equal(Adler32.Compute(tc.All), Adler32.Combine(first, second, tc.All.Length - cut));
        },
        trials: 60);

    [Fact]
    public void Adler_HasThePublishedValue() => Assert.Equal(0x11E60398u, Adler32.Compute("Wikipedia"u8));

    // The plainest reader of what the writer makes. The framework's own zlib stream checks the
    // Adler-32 value, and every chunk's CRC is checked here.
    private static (int Width, int Height, byte[] Bgra) Decode(byte[] file, bool alpha)
    {
        Assert.Equal((byte[])[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], file[..8]);
        int width = 0, height = 0;
        using var packed = new MemoryStream();
        bool ended = false;
        for (int at = 8; at < file.Length;)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at));
            string tag = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
            var payload = file.AsSpan(at + 8, length);
            Assert.Equal(Crc32.Compute(file.AsSpan(at + 4, length + 4)), BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at + 8 + length)));
            if (tag == "IHDR")
            {
                (width, height) = (BinaryPrimitives.ReadInt32BigEndian(payload), BinaryPrimitives.ReadInt32BigEndian(payload[4..]));
                Assert.Equal((byte[])[8, (byte)(alpha ? 6 : 2), 0, 0, 0], payload[8..].ToArray());
            }
            else if (tag == "IDAT") packed.Write(payload);
            else ended = tag == "IEND";
            at += length + 12;
        }
        Assert.True(ended);

        packed.Position = 0;
        using var unpacked = new MemoryStream();
        using (var zlib = new ZLibStream(packed, CompressionMode.Decompress)) zlib.CopyTo(unpacked);
        var rows = unpacked.ToArray();
        int size = alpha ? 4 : 3, rowBytes = 1 + width * size;
        Assert.Equal((long)rowBytes * height, rows.Length);
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            Assert.Equal(1, rows[y * rowBytes]);
            for (int x = 0; x < width; x++)
                for (int c = 0; c < size; c++)
                {
                    int i = y * rowBytes + 1 + x * size + c;
                    if (x > 0) rows[i] += rows[i - size];
                    pixels[(y * width + x) * 4 + (c < 3 ? 2 - c : 3)] = rows[i];
                }
            if (!alpha)
                for (int x = 0; x < width; x++) pixels[(y * width + x) * 4 + 3] = 255;
        }
        return (width, height, pixels);
    }
}
