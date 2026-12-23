namespace ScreenShotX.Core.Tests;

/// <summary>
/// The pixel work against the plainest way to write it down. The kernels work on several pixels
/// at once and in parallel; the sizes here are chosen so that both the parallel path and the odd
/// pixels at the end of a row are taken.
/// </summary>
public class PixelKernelTests
{
    public static TheoryData<int, int> Sizes => new() { { 1, 1 }, { 3, 2 }, { 7, 5 }, { 33, 17 }, { 257, 301 }, { 640, 480 } };

    private static byte[] Noise(int width, int height, int seed = 5)
    {
        var pixels = new byte[width * height * 4];
        new Random(seed + width * 31 + height).NextBytes(pixels);
        return pixels;
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Grayscale_IsTheRoundedWeightedSum(int width, int height)
    {
        var source = Noise(width, height);
        var expected = (byte[])source.Clone();
        for (int i = 0; i < source.Length; i += 4)
            expected[i] = expected[i + 1] = expected[i + 2] = (byte)((source[i] * 114 + source[i + 1] * 587 + source[i + 2] * 299 + 500) / 1000);
        Assert.Equal(expected, ImageOps.Grayscale(source));
    }

    [Fact]
    public void Grayscale_IsRightForEveryGreyAndEveryPureColour()
    {
        var source = new byte[256 * 4 * 4];
        for (int v = 0; v < 256; v++)
        {
            new[] { v, v, v, 9, v, 0, 0, 9, 0, v, 0, 9, 0, 0, v, 9 }.Select(x => (byte)x).ToArray().CopyTo(source, v * 16);
        }
        var got = ImageOps.Grayscale(source);
        for (int i = 0; i < source.Length; i += 4)
            Assert.Equal((source[i] * 114 + source[i + 1] * 587 + source[i + 2] * 299 + 500) / 1000, got[i]);
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Invert_KeepsTheFourthByte(int width, int height)
    {
        var source = Noise(width, height);
        var expected = source.Select((b, i) => i % 4 == 3 ? b : (byte)(255 - b)).ToArray();
        Assert.Equal(expected, ImageOps.Invert(source));
    }

    [Theory]
    [MemberData(nameof(Sizes))]
    public void Flatten_IsTheRoundedBlend(int width, int height)
    {
        var source = Noise(width, height);
        const uint background = 0x3399F0;
        int[] under = [0xF0, 0x99, 0x33];
        var expected = new byte[source.Length];
        for (int i = 0; i < source.Length; i += 4)
        {
            int a = source[i + 3];
            for (int c = 0; c < 3; c++) expected[i + c] = (byte)((source[i + c] * a + under[c] * (255 - a) + 127) / 255);
            expected[i + 3] = 255;
        }
        Assert.Equal(expected, AlphaImage.Flatten(source, background));
    }

    [Fact]
    public void Transparency_IsFoundWhereverItIs()
    {
        var pixels = new byte[41 * 4];
        Array.Fill(pixels, (byte)255);
        Assert.False(AlphaImage.HasTransparency(pixels));
        for (int i = 0; i < 41; i++)
        {
            pixels[i * 4 + 3] = 254;
            Assert.True(AlphaImage.HasTransparency(pixels), $"pixel {i}");
            pixels[i * 4 + 3] = 255;
            pixels[i * 4] = 0;
        }
        Assert.False(AlphaImage.HasTransparency(pixels));
    }

    [Theory]
    [InlineData(1, 1, 3)]
    [InlineData(5, 40, 1)]
    [InlineData(40, 5, 2)]
    [InlineData(33, 17, 9)]
    [InlineData(130, 61, 127)]
    [InlineData(300, 260, 12)]
    public void Blur_IsThreeRoundedBoxBlursInARow(int width, int height, int radius)
    {
        var source = Noise(width, height);
        var expected = source.Select(b => (int)b).ToArray();
        for (int pass = 0; pass < 3; pass++)
        {
            expected = Box(expected, width, height, radius, 1, 0);
            expected = Box(expected, width, height, radius, 0, 1);
        }
        for (int i = 3; i < expected.Length; i += 4) expected[i] = 255;
        Assert.Equal(expected.Select(v => (byte)v), ImageOps.Blur(source, width, height, radius));
    }

    // Each pixel the rounded mean of its neighbours along one axis; past the edge the outermost pixel repeats.
    private static int[] Box(int[] source, int width, int height, int radius, int dx, int dy)
    {
        var result = new int[source.Length];
        int window = radius * 2 + 1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                for (int c = 0; c < 4; c++)
                {
                    int sum = 0;
                    for (int k = -radius; k <= radius; k++)
                        sum += source[(Math.Clamp(y + k * dy, 0, height - 1) * width + Math.Clamp(x + k * dx, 0, width - 1)) * 4 + c];
                    result[(y * width + x) * 4 + c] = (sum + window / 2) / window;
                }
        return result;
    }

    [Theory]
    [InlineData(33, 17, 5)]
    [InlineData(257, 301, 12)]
    [InlineData(640, 480, 64)]
    public void Mosaic_IsTheMeanOfEachCell(int width, int height, int block)
    {
        var source = Noise(width, height);
        var expected = new byte[source.Length];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int left = x / block * block, top = y / block * block, right = Math.Min(left + block, width), bottom = Math.Min(top + block, height);
                if (x == left && y == top)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        long sum = 0;
                        for (int v = top; v < bottom; v++)
                            for (int u = left; u < right; u++) sum += source[(v * width + u) * 4 + c];
                        expected[(y * width + x) * 4 + c] = (byte)(sum / ((right - left) * (bottom - top)));
                    }
                    expected[(y * width + x) * 4 + 3] = 255;
                }
                else
                {
                    Array.Copy(expected, (top * width + left) * 4, expected, (y * width + x) * 4, 4);
                }
            }
        Assert.Equal(expected, ImageOps.Pixelate(source, width, height, block));
    }
}
