using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

public sealed class ImageCodecTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-codec").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string In(string name) => Path.Combine(_folder, name);

    private static byte[] Picture(int width, int height, byte alpha = 255)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                (pixels[(y * width + x) * 4], pixels[(y * width + x) * 4 + 1], pixels[(y * width + x) * 4 + 2], pixels[(y * width + x) * 4 + 3]) =
                    ((byte)(x * 3), (byte)(y * 5), (byte)(x + y), alpha);
        return pixels;
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.bmp")]
    [InlineData("a.unknown")]
    public void Formats_without_loss_read_back_the_same(string name)
    {
        // More rows than one band, and a width that needs filling up to four bytes.
        var pixels = Picture(37, 150);
        ImageCodec.Save(In(name), pixels, 37, 150);
        Assert.Equal(pixels, ImageCodec.Load(In(name), out int width, out int height));
        Assert.Equal((37, 150), (width, height));
    }

    [Fact]
    public void Jpeg_is_close_and_smaller_at_a_lower_quality()
    {
        var pixels = Picture(200, 150);
        ImageCodec.Save(In("good.jpg"), pixels, 200, 150, quality: 95);
        ImageCodec.Save(In("small.jpeg"), pixels, 200, 150, quality: 10);
        var read = ImageCodec.Load(In("good.jpg"), out _, out _)!;
        Assert.True(pixels.Zip(read, (a, b) => Math.Abs(a - b)).Average() < 4);
        Assert.True(new FileInfo(In("small.jpeg")).Length < new FileInfo(In("good.jpg")).Length);
    }

    [Fact]
    public void Transparency_is_kept_in_a_png_and_goes_over_white_elsewhere()
    {
        var pixels = Picture(20, 20, alpha: 100);
        ImageCodec.Save(In("a.png"), pixels, 20, 20, keepAlpha: true);
        ImageCodec.Save(In("a.bmp"), pixels, 20, 20, keepAlpha: true);
        Assert.Equal(pixels, ImageCodec.Load(In("a.png"), out _, out _, keepAlpha: true));
        Assert.Equal(AlphaImage.Flatten(pixels), ImageCodec.Load(In("a.bmp"), out _, out _));
        Assert.Equal(AlphaImage.Flatten(pixels), ImageCodec.Load(In("a.png"), out _, out _));
    }

    [Theory]
    [InlineData("a.png")]
    [InlineData("a.jpg")]
    [InlineData("a.bmp")]
    public void Saving_that_fails_leaves_the_earlier_file(string name)
    {
        ImageCodec.Save(In(name), Picture(30, 30), 30, 30);
        byte[] before = File.ReadAllBytes(In(name));
        // The picture is shorter than its size says: every encoder fails, after the file was opened.
        Assert.ThrowsAny<Exception>(() => ImageCodec.Save(In(name), new byte[40], 30, 0));
        Assert.Equal(before, File.ReadAllBytes(In(name)));
        Assert.Single(Directory.GetFiles(_folder));
    }

    // ---- Clipboard bitmaps ----

    // A 3 × 2 picture: red, green, blue / white, black, grey.
    private static readonly uint[] Six = [0xFFFF0000, 0xFF00FF00, 0xFF0000FF, 0xFFFFFFFF, 0xFF000000, 0xFF808080];

    private static byte[] Dib(int bits, uint compression, Action<BinaryWriter> rest, int height = 2, int colours = 0, int header = 40)
    {
        var stream = new MemoryStream();
        var writer = new BinaryWriter(stream);
        writer.Write(header); writer.Write(3); writer.Write(height);
        writer.Write((short)1); writer.Write((short)bits);
        writer.Write(compression); writer.Write(0); writer.Write(0); writer.Write(0);
        writer.Write(colours); writer.Write(0);
        rest(writer);
        return stream.ToArray();
    }

    private static void Expect(byte[] dib, uint[]? picture = null)
    {
        var got = ImageCodec.LoadDib(dib, out int width, out int height);
        Assert.NotNull(got);
        Assert.Equal((3, 2), (width, height));
        Assert.Equal((picture ?? Six).Select(p => p.ToString("X8")), Enumerable.Range(0, 6).Select(i => BitConverter.ToUInt32(got, i * 4).ToString("X8")));
    }

    private static readonly int[] BottomUp = [3, 4, 5, 0, 1, 2];

    [Fact]
    public void A_bitmap_with_a_palette_is_read()
    {
        Expect(Dib(8, 0, w =>
        {
            foreach (uint colour in Six) w.Write(colour & 0xFFFFFF);
            w.Write([3, 4, 5, 0, 0, 1, 2, 0]);
        }, colours: 6));
        // Four bits, and all sixteen colours there without their number being given.
        Expect(Dib(4, 0, w =>
        {
            for (int i = 0; i < 16; i++) w.Write(i < 6 ? Six[i] & 0xFFFFFF : 0);
            w.Write([0x34, 0x50, 0, 0, 0x01, 0x20, 0, 0]);
        }));
    }

    [Fact]
    public void Bitmaps_of_16_24_and_32_bits_are_read()
    {
        Expect(Dib(24, 0, w =>
        {
            foreach (int row in new[] { 3, 0 })
            {
                for (int i = row; i < row + 3; i++) w.Write([(byte)Six[i], (byte)(Six[i] >> 8), (byte)(Six[i] >> 16)]);
                w.Write(new byte[3]);
            }
        }));
        // The fourth byte holds anything, here nothing: still opaque.
        Expect(Dib(32, 0, w => { foreach (int i in BottomUp) w.Write(Six[i] & 0xFFFFFF); }));
        Expect(Dib(32, 0, w => { foreach (uint p in Six) w.Write(p & 0xFFFFFF); }, height: -2));
        // 5-6-5, with the masks after the header.
        Expect(Dib(16, 3, w =>
        {
            w.Write(0xF800u); w.Write(0x07E0u); w.Write(0x001Fu);
            foreach (int row in new[] { 3, 0 })
            {
                for (int i = row; i < row + 3; i++) w.Write((ushort)(Six[i] >> 8 & 0xF800 | Six[i] >> 5 & 0x07E0 | Six[i] >> 3 & 0x1F));
                w.Write((short)0);
            }
        }), [.. Six[..5], 0xFF848284]);
        // Red and blue the other way round, said by the masks.
        Expect(Dib(32, 3, w =>
        {
            w.Write(0xFFu); w.Write(0xFF00u); w.Write(0xFF0000u);
            foreach (int i in BottomUp) w.Write(Six[i] & 0xFF00 | Six[i] >> 16 & 0xFF | (Six[i] & 0xFF) << 16);
        }));
    }

    [Fact]
    public void What_we_copy_reads_back_the_same()
    {
        var pixels = Picture(61, 33);
        var dib = new byte[Bitmaps.Size(61, 33)];
        Bitmaps.Write(pixels, 61, 33, dib);
        Assert.Equal(pixels, ImageCodec.LoadDib(dib, out int width, out int height));
        Assert.Equal((61, 33), (width, height));
    }

    [Fact]
    public void Damaged_bitmaps_are_refused()
    {
        var good = Dib(32, 0, w => { foreach (int i in BottomUp) w.Write(Six[i]); });
        Assert.NotNull(ImageCodec.LoadDib(good, out _, out _));
        for (int length = 0; length < 41; length++) Assert.Null(ImageCodec.LoadDib(good.AsSpan(0, length), out _, out _));
        var random = new Random(9);
        for (int i = 0; i < 400; i++)
        {
            // Never a crash, whatever the header says; a picture is allowed.
            var damaged = (byte[])good.Clone();
            for (int k = 0; k < 3; k++) damaged[random.Next(40)] = (byte)random.Next(256);
            ImageCodec.LoadDib(damaged, out _, out _);
        }
    }

    [Fact]
    public void A_list_of_files_is_read()
    {
        byte[] names = System.Text.Encoding.Unicode.GetBytes("C:\\a b.png\0D:\\图片.jpg\0\0left over\0");
        byte[] drop = [20, 0, 0, 0, .. new byte[12], 1, 0, 0, 0, .. names];
        Assert.Equal(["C:\\a b.png", "D:\\图片.jpg"], Bitmaps.FileNames(drop));
        for (int length = 0; length <= 20; length++) Assert.Empty(Bitmaps.FileNames(drop.AsSpan(0, length)));
    }
}
