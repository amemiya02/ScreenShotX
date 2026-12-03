using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class SelectionModelTests
{
    // A 1920×1080 primary monitor with a 2560×1440 secondary monitor to its left, top edges aligned.
    private static readonly RectI Bounds = RectI.FromEdges(-2560, 0, 1920, 1440);

    private static SelectionModel WithSelection(RectI rect)
    {
        var m = new SelectionModel(Bounds);
        m.Select(rect);
        return m;
    }

    [Fact]
    public void DragCreatesSelection_IncludingStartAndEndPixels()
    {
        var m = new SelectionModel(Bounds);
        Assert.True(m.BeginDrag(new PointI(10, 20), 6));
        m.DragTo(new PointI(109, 69));
        m.EndDrag();

        Assert.Equal(new RectI(10, 20, 100, 50), m.Selection);
    }

    [Fact]
    public void DraggingInReverse_YieldsSameRect()
    {
        var m = new SelectionModel(Bounds);
        m.BeginDrag(new PointI(109, 69), 6);
        m.DragTo(new PointI(10, 20));

        Assert.Equal(new RectI(10, 20, 100, 50), m.Selection);
    }

    [Fact]
    public void ClickInPlace_CreatesNoSelection()
    {
        var m = new SelectionModel(Bounds);
        m.BeginDrag(new PointI(10, 20), 6);
        m.DragTo(new PointI(10, 20));
        m.EndDrag();

        Assert.Null(m.Selection);
    }

    [Fact]
    public void DragToBottomRightCorner_SelectsLastRowAndColumn()
    {
        var m = new SelectionModel(Bounds);
        m.BeginDrag(new PointI(0, 0), 6);
        m.DragTo(new PointI(5000, 5000));

        Assert.Equal(RectI.FromEdges(0, 0, 1920, 1440), m.Selection);
    }

    [Fact]
    public void SelectionCanSpanOntoSecondaryMonitorWithNegativeCoordinates()
    {
        var m = new SelectionModel(Bounds);
        m.BeginDrag(new PointI(-100, 100), 6);
        m.DragTo(new PointI(99, 199));

        Assert.Equal(new RectI(-100, 100, 200, 100), m.Selection);
    }

    [Theory]
    [InlineData(100, 100, HitZone.TopLeft)]
    [InlineData(299, 100, HitZone.TopRight)]
    [InlineData(100, 199, HitZone.BottomLeft)]
    [InlineData(299, 199, HitZone.BottomRight)]
    [InlineData(200, 98, HitZone.Top)]
    [InlineData(200, 201, HitZone.Bottom)]
    [InlineData(97, 150, HitZone.Left)]
    [InlineData(302, 150, HitZone.Right)]
    [InlineData(200, 150, HitZone.Inside)]
    [InlineData(200, 80, HitZone.None)]
    [InlineData(320, 150, HitZone.None)]
    public void HitTest_ReturnsExpectedZone(int x, int y, HitZone expected)
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        Assert.Equal(expected, m.HitTest(new PointI(x, y), 6));
    }

    [Fact]
    public void TinySelection_CenterIsStillDraggable()
    {
        var m = WithSelection(new RectI(100, 100, 8, 8));
        Assert.Equal(HitZone.Inside, m.HitTest(new PointI(104, 104), 6));
    }

    [Fact]
    public void PressOutsideExistingSelection_DoesNotStartDrag()
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        Assert.False(m.BeginDrag(new PointI(600, 600), 6));
        Assert.Equal(DragKind.None, m.Drag);
        Assert.Equal(new RectI(100, 100, 200, 100), m.Selection);
    }

    [Fact]
    public void MovingSelection_StaysWithinBoundingRectOfAllScreens()
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        m.BeginDrag(new PointI(200, 150), 6);
        m.DragTo(new PointI(9000, -9000));

        Assert.Equal(new RectI(1720, 0, 200, 100), m.Selection);
    }

    [Fact]
    public void DraggingRightEdge_ChangesOnlyWidth()
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        m.BeginDrag(new PointI(301, 150), 6);
        Assert.Equal(DragKind.Resize, m.Drag);
        m.DragTo(new PointI(399, 500));

        Assert.Equal(new RectI(100, 100, 300, 100), m.Selection);
    }

    [Fact]
    public void DraggingTopLeftPastBottomRight_FlipsSelectionInsteadOfGoingNegative()
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        m.BeginDrag(new PointI(100, 100), 6);
        m.DragTo(new PointI(349, 249));

        Assert.Equal(RectI.FromEdges(299, 199, 350, 250), m.Selection);
    }

    [Fact]
    public void ClickWithoutMoving_AdoptsHoveredWindow()
    {
        var m = new SelectionModel(Bounds);
        m.SetHover(new RectI(100, 100, 800, 600));
        Assert.Equal(new RectI(100, 100, 800, 600), m.Shown);
        Assert.Null(m.Selection);

        m.BeginDrag(new PointI(300, 300), 6);
        m.DragTo(new PointI(300, 300));
        m.EndDrag();
        Assert.True(m.AdoptHover());

        Assert.Equal(new RectI(100, 100, 800, 600), m.Selection);
        Assert.Null(m.Hover);
    }

    [Fact]
    public void DraggingOverHoveredWindow_MakesFreeSelectionInstead()
    {
        var m = new SelectionModel(Bounds);
        m.SetHover(new RectI(100, 100, 800, 600));
        m.BeginDrag(new PointI(300, 300), 6);
        m.DragTo(new PointI(399, 349));
        m.EndDrag();

        Assert.False(m.AdoptHover());
        Assert.Equal(new RectI(300, 300, 100, 50), m.Selection);
    }

    [Fact]
    public void Hover_IsIgnoredOnceThereIsASelection()
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        m.SetHover(new RectI(0, 0, 500, 500));
        Assert.Null(m.Hover);
        Assert.Equal(new RectI(100, 100, 200, 100), m.Shown);
    }

    [Fact]
    public void Nudge_MovesByPixelsAndStopsAtScreenEdge()
    {
        var m = WithSelection(new RectI(100, 2, 200, 100));
        m.Nudge(1, 0);
        Assert.Equal(new RectI(101, 2, 200, 100), m.Selection);
        m.Nudge(0, -5);
        Assert.Equal(new RectI(101, 0, 200, 100), m.Selection);
    }

    [Fact]
    public void MoveEdge_GrowsOutwardsAndShrinksInwards()
    {
        var m = WithSelection(new RectI(100, 100, 200, 100));
        m.MoveEdge(HitZone.Left, 1);
        m.MoveEdge(HitZone.Bottom, 1);
        Assert.Equal(RectI.FromEdges(99, 100, 300, 201), m.Selection);
        m.MoveEdge(HitZone.Right, -1);
        m.MoveEdge(HitZone.Top, -1);
        Assert.Equal(RectI.FromEdges(99, 101, 299, 201), m.Selection);
    }

    [Fact]
    public void MoveEdge_NeverShrinksBelowOnePixel()
    {
        var m = WithSelection(new RectI(100, 100, 2, 2));
        for (int i = 0; i < 5; i++) m.MoveEdge(HitZone.Right, -1);
        for (int i = 0; i < 5; i++) m.MoveEdge(HitZone.Top, -1);
        Assert.Equal(new RectI(100, 101, 1, 1), m.Selection);
    }

    [Fact]
    public void Select_ClipsToBounds_NoSelectionWhenFullyOutside()
    {
        var m = new SelectionModel(Bounds);
        m.Select(new RectI(1900, 1400, 100, 100));
        Assert.Equal(new RectI(1900, 1400, 20, 40), m.Selection);

        m.Select(new RectI(5000, 5000, 10, 10));
        Assert.Null(m.Selection);
    }
}
