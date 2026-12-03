using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class ImageOpsTests
{
    // A 3 x 2 image whose pixels are numbered row by row:
    //   1 2 3
    //   4 5 6
    private static readonly byte[] Source = Pixels(1, 2, 3, 4, 5, 6);

    private static byte[] Pixels(params byte[] ids) => ids.SelectMany(id => new byte[] { id, id, id, 255 }).ToArray();

    private static byte[] Ids(byte[] pixels) => pixels.Where((_, i) => i % 4 == 0).ToArray();

    [Fact]
    public void RotateClockwise_TurnsRowsIntoColumns()
    {
        //   4 1
        //   5 2
        //   6 3
        Assert.Equal(new byte[] { 4, 1, 5, 2, 6, 3 }, Ids(ImageOps.RotateClockwise(Source, 3, 2)));
    }

    [Fact]
    public void RotateCounterClockwise_IsTheInverse()
    {
        //   3 6
        //   2 5
        //   1 4
        Assert.Equal(new byte[] { 3, 6, 2, 5, 1, 4 }, Ids(ImageOps.RotateCounterClockwise(Source, 3, 2)));

        var roundTrip = ImageOps.RotateCounterClockwise(ImageOps.RotateClockwise(Source, 3, 2), 2, 3);
        Assert.Equal(Source, roundTrip);
    }

    [Fact]
    public void Flips_MirrorEachAxis()
    {
        Assert.Equal(new byte[] { 3, 2, 1, 6, 5, 4 }, Ids(ImageOps.FlipHorizontal(Source, 3, 2)));
        Assert.Equal(new byte[] { 4, 5, 6, 1, 2, 3 }, Ids(ImageOps.FlipVertical(Source, 3, 2)));
    }

    [Fact]
    public void Orient_TurnsFirstThenMirrors()
    {
        int w = 3, h = 2;
        // Turned clockwise (4 1 / 5 2 / 6 3), then mirrored left to right.
        Assert.Equal(new byte[] { 1, 4, 2, 5, 3, 6 }, Ids(ImageOps.Orient(Source, ref w, ref h, 1, true, false)));
        Assert.Equal((2, 3), (w, h));

        w = 3; h = 2;
        Assert.Equal(new byte[] { 6, 5, 4, 3, 2, 1 }, Ids(ImageOps.Orient(Source, ref w, ref h, 2, false, false)));
        Assert.Equal((3, 2), (w, h));
        Assert.Equal(Ids(ImageOps.Orient(Source, ref w, ref h, 2, false, false)), Ids(ImageOps.Orient(Source, ref w, ref h, 0, true, true)));
    }

    [Fact]
    public void BlurLeavesAFlatImageAlone()
    {
        var src = new byte[8 * 6 * 4];
        for (int i = 0; i < src.Length; i += 4) { src[i] = 10; src[i + 1] = 120; src[i + 2] = 250; }
        var blurred = ImageOps.Blur(src, 8, 6, 3);
        for (int i = 0; i < src.Length; i += 4)
            Assert.Equal((10, 120, 250, 255), (blurred[i], blurred[i + 1], blurred[i + 2], blurred[i + 3]));
    }

    [Fact]
    public void BlurSpreadsAPointSymmetrically()
    {
        const int size = 21, mid = 10;
        var src = new byte[size * size * 4];
        src[(mid * size + mid) * 4 + 1] = 255;
        var blurred = ImageOps.Blur(src, size, size, 2);
        int At(int x, int y) => blurred[(y * size + x) * 4 + 1];
        Assert.InRange(At(mid, mid), 1, 60);
        Assert.Equal(At(mid - 2, mid), At(mid + 2, mid));
        Assert.Equal(At(mid, mid - 3), At(mid, mid + 3));
        Assert.True(At(mid, mid) >= At(mid + 1, mid) && At(mid + 1, mid) >= At(mid + 3, mid));
        Assert.Equal(0, At(0, 0));
        // Other channels stay untouched.
        Assert.Equal(0, blurred[(mid * size + mid) * 4]);
    }

    [Fact]
    public void BlurWithNoRadiusOnlyMakesItOpaque()
    {
        byte[] src = [1, 2, 3, 0, 4, 5, 6, 0];
        Assert.Equal(new byte[] { 1, 2, 3, 255, 4, 5, 6, 255 }, ImageOps.Blur(src, 2, 1, 0));
    }
}
