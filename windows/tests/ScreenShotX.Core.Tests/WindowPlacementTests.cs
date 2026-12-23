using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class WindowPlacementTests
{
    [Theory]
    [InlineData(1920, 1032, 1.5f)] // 1080 pixels high less the taskbar
    [InlineData(1366, 720, 1f)]
    [InlineData(1280, 672, 1.25f)]
    public void TheWholeWindowIsClearOfTheTaskbar(int width, int height, float scale)
    {
        var work = new RectI(0, 0, width, height);
        var window = WindowPlacement.Fit(work, (int)(1080 * scale), (int)(760 * scale));
        Assert.Equal(window, work.Intersect(window));
        Assert.True(window.Bottom < work.Bottom && window.Top > work.Top);
    }

    [Fact]
    public void AWindowIsAlwaysInsideTheWorkArea()
    {
        Property.ForAll(
            "window placement",
            r => (
                Work: new RectI(r.Next(-4000, 4000), r.Next(-3000, 3000), r.Next(200, 5000), r.Next(200, 3000)),
                Width: r.Next(1, 6000), Height: r.Next(1, 4000),
                At: r.Next(3) == 0 ? (PointI?)null : new PointI(r.Next(-9000, 9000), r.Next(-9000, 9000))),
            tc =>
            {
                var window = WindowPlacement.Fit(tc.Work, tc.Width, tc.Height, tc.At);
                Assert.Equal(window, tc.Work.Intersect(window));
                // It only gives way as far as it must: the size asked for when there is room, the corner when it fits there.
                Assert.True(window.Width == tc.Width || window.Width >= tc.Work.Width - 32);
                Assert.True(window.Height == tc.Height || window.Height >= tc.Work.Height - 32);
                if (tc.At is { } at && tc.Work.Intersect(new RectI(at.X, at.Y, window.Width, window.Height)) == new RectI(at.X, at.Y, window.Width, window.Height))
                    Assert.Equal(at, new PointI(window.X, window.Y));
            });
    }
}
