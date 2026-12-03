using ScreenShotX.Core;
using Xunit;

namespace ScreenShotX.Core.Tests;

public class RegionHistoryTests
{
    private static readonly RectI Screen = new(0, 0, 1920, 1080);
    private static readonly RectI A = new(10, 10, 100, 100), B = new(20, 20, 200, 200), C = new(30, 30, 300, 300);

    private static RegionHistory Of(params RectI[] oldestFirst)
    {
        var history = new RegionHistory();
        foreach (var r in oldestFirst) history.Add(r);
        return history;
    }

    [Fact]
    public void StepsFromNewestToOldestAndWraps()
    {
        var history = Of(A, B, C);
        Assert.Equal(C, history.Step(false, Screen));
        Assert.Equal(B, history.Step(false, Screen));
        Assert.Equal(A, history.Step(false, Screen));
        Assert.Equal(C, history.Step(false, Screen));
    }

    [Fact]
    public void StepsBackward()
    {
        var history = Of(A, B, C);
        Assert.Equal(A, history.Step(true, Screen));
        Assert.Equal(B, history.Step(true, Screen));
        history.Rewind();
        Assert.Equal(C, history.Step(false, Screen));
        Assert.Equal(A, history.Step(true, Screen));
    }

    [Fact]
    public void EmptyHistoryGivesNothing()
    {
        Assert.Null(new RegionHistory().Step(false, Screen));
    }

    [Fact]
    public void SkipsRegionsOutsideTheScreens()
    {
        var gone = new RectI(3000, 0, 100, 100);
        var history = Of(A, gone);
        Assert.Equal(A, history.Step(false, Screen));
        Assert.Equal(A, history.Step(false, Screen));
        Assert.Null(Of(gone).Step(false, Screen));
    }

    [Fact]
    public void RepeatedRegionMovesToFrontAndCapacityHolds()
    {
        var history = new RegionHistory(2);
        history.Add(A);
        history.Add(B);
        history.Add(A);
        Assert.Equal([A, B], history.Regions);
        history.Add(C);
        Assert.Equal([C, A], history.Regions);
        history.Add(new RectI(0, 0, 0, 5));
        Assert.Equal(2, history.Regions.Count);
    }

    [Fact]
    public void LoweringTheCapacityDropsTheOldest_AndClearForgetsAll()
    {
        var history = Of(A, B, C);
        history.Capacity = 2;
        Assert.Equal([C, B], history.Regions);
        history.Clear();
        Assert.Empty(history.Regions);
        Assert.Equal(8, new RegionHistory().Capacity);
    }

    [Fact]
    public void TextRoundTrip()
    {
        var history = Of(A, new RectI(-1920, -5, 640, 480));
        var read = RegionHistory.FromText(history.ToText() + "\nrubbish\n1,2,3\n5,5,0,9\n");
        Assert.Equal(history.Regions, read.Regions);
        Assert.Empty(RegionHistory.FromText("").Regions);
    }
}
