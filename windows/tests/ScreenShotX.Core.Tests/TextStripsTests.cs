namespace ScreenShotX.Core.Tests;

public class TextStripsTests
{
    // White, with lines of "text" where asked for.
    private static byte[] Picture(int width, int height, Func<int, bool> inked)
    {
        var bgra = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            byte v = inked(y) && x % 3 == 0 ? (byte)20 : (byte)255;
            bgra.AsSpan((y * width + x) * 4, 4).Fill(v);
        }
        return bgra;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(299)]
    [InlineData(300)]
    public void A_picture_that_fits_is_one_strip(int height) =>
        Assert.Equal([(0, height)], TextStrips.Cut(Picture(20, height, _ => true), 20, height, 300));

    [Fact]
    public void Cuts_fall_between_lines_of_text()
    {
        // Lines of 14 rows, 10 rows apart.
        static bool Ink(int y) => y % 24 < 14;
        var strips = TextStrips.Cut(Picture(60, 2000, Ink), 60, 2000, 300);
        Assert.True(strips.Count is >= 7 and <= 9, $"{strips.Count} strips");
        foreach (var (top, _) in strips.Skip(1))
        for (int y = top - 3; y < top + 3; y++) Assert.False(Ink(y), $"cut at {top}");
    }

    [Fact]
    public void The_last_strip_is_never_a_sliver()
    {
        // The recognizer refuses pictures of only a few rows.
        for (int height = 301; height < 1300; height += 7)
        {
            var strips = TextStrips.Cut(Picture(20, height, y => y % 24 < 14), 20, height, 300);
            Assert.InRange(strips[^1].Height, 300 / 8, 300);
            Assert.Equal(height, strips.Sum(s => s.Height));
        }
    }

    [Fact]
    public void Without_any_gap_the_strips_still_cover_the_picture_once()
    {
        foreach (int tallest in new[] { 1, 2, 7, 100, 333 })
        {
            var strips = TextStrips.Cut(Picture(8, 700, _ => true), 8, 700, tallest);
            int next = 0;
            foreach (var (top, height) in strips)
            {
                Assert.Equal(next, top);
                Assert.InRange(height, 1, tallest);
                next += height;
            }
            Assert.Equal(700, next);
        }
    }
}
