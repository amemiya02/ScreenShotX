using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class AnnotationTests
{
    private static Annotation Rect(float x, float y) => new()
    {
        Id = 0,
        Kind = AnnotationKind.Rectangle,
        Points = [new PointF2(x, y), new PointF2(x + 10, y + 10)],
    };

    [Fact]
    public void Add_AssignsDistinctIds()
    {
        var doc = new AnnotationDocument();
        var a = doc.Add(Rect(0, 0));
        var b = doc.Add(Rect(5, 5));

        Assert.NotEqual(a.Id, b.Id);
        Assert.Equal(2, doc.Items.Count);
    }

    [Fact]
    public void UndoAndRedo_StepThroughAdditions()
    {
        var doc = new AnnotationDocument();
        doc.Add(Rect(0, 0));
        doc.Add(Rect(5, 5));

        Assert.True(doc.Undo());
        Assert.Single(doc.Items);
        Assert.True(doc.Undo());
        Assert.Empty(doc.Items);
        Assert.False(doc.Undo());

        Assert.True(doc.Redo());
        Assert.True(doc.Redo());
        Assert.Equal(2, doc.Items.Count);
        Assert.False(doc.Redo());
    }

    [Fact]
    public void AddingAfterUndo_DiscardsTheRedoHistory()
    {
        var doc = new AnnotationDocument();
        doc.Add(Rect(0, 0));
        doc.Undo();
        doc.Add(Rect(5, 5));

        Assert.False(doc.CanRedo);
        Assert.Single(doc.Items);
    }

    [Fact]
    public void Replace_IsUndoable_AndCoversEditsNotJustAdditions()
    {
        var doc = new AnnotationDocument();
        var a = doc.Add(Rect(0, 0));
        Assert.True(doc.Replace(a with { Color = 0xFF0000 }));
        Assert.Equal(0xFF0000u, doc.Items[0].Color);

        doc.Undo();
        Assert.Equal(0u, doc.Items[0].Color);
    }

    [Fact]
    public void ClearAll_CannotBeUndone()
    {
        var doc = new AnnotationDocument();
        doc.Add(Rect(0, 0));
        doc.ClearAll();

        Assert.Empty(doc.Items);
        Assert.False(doc.CanUndo);
    }

    [Fact]
    public void ShiftConstraint_MakesSquares_KeepingTheDragDirection()
    {
        var p = AnnotationGeometry.Constrain(AnnotationKind.Rectangle, new PointF2(100, 100), new PointF2(60, 130));
        Assert.Equal(new PointF2(60, 140), p);
    }

    [Theory]
    [InlineData(100, 8, 100, 0)]   // nearly horizontal -> horizontal
    [InlineData(5, -100, 0, -100)] // nearly vertical -> vertical
    public void ShiftConstraint_SnapsLinesToAxes(float dx, float dy, float expectedDx, float expectedDy)
    {
        var start = new PointF2(50, 50);
        var p = AnnotationGeometry.Constrain(AnnotationKind.Arrow, start, new PointF2(50 + dx, 50 + dy));
        float length = MathF.Sqrt(dx * dx + dy * dy);
        float scale = length / MathF.Sqrt(expectedDx * expectedDx + expectedDy * expectedDy);
        Assert.Equal(50 + expectedDx * scale, p.X, 2);
        Assert.Equal(50 + expectedDy * scale, p.Y, 2);
    }

    [Fact]
    public void ShiftConstraint_SnapsLinesToDiagonals()
    {
        var p = AnnotationGeometry.Constrain(AnnotationKind.Line, new PointF2(0, 0), new PointF2(100, 80));
        Assert.Equal(p.X, p.Y, 2);
    }

    [Fact]
    public void Pixelate_AveragesEachBlock()
    {
        // 2 x 2 image, one block: values 0, 100, 200, 100 average to 100.
        byte[] src = [0, 0, 0, 0, 100, 100, 100, 0, 200, 200, 200, 0, 100, 100, 100, 0];
        var result = ImageOps.Pixelate(src, 2, 2, 2);
        Assert.All(Enumerable.Range(0, 4), i => Assert.Equal(new byte[] { 100, 100, 100, 255 }, result.AsSpan(i * 4, 4).ToArray()));
    }

    [Fact]
    public void Pixelate_HandlesPartialBlocksAtTheEdges()
    {
        // 3 x 1 image, block 2: the first two pixels merge, the third stands alone.
        byte[] src = [10, 10, 10, 0, 30, 30, 30, 0, 90, 90, 90, 0];
        var result = ImageOps.Pixelate(src, 3, 1, 2);
        Assert.Equal(new byte[] { 20, 20, 90 }, new[] { result[0], result[4], result[8] });
    }
}

public class ToolbarLayoutTests
{
    private static readonly RectI Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void SitsBelowTheSelection_RightAligned()
    {
        var layout = ToolbarLayout.Compute(new RectI(500, 300, 600, 400), Screen, 10, 0, 30, 4, 6);
        Assert.Equal(1100, layout.Bar.Right);
        Assert.Equal(706, layout.Bar.Top);
        Assert.Equal(10, layout.Buttons.Length);
    }

    [Fact]
    public void MovesAbove_WhenThereIsNoRoomBelow()
    {
        var layout = ToolbarLayout.Compute(new RectI(500, 600, 600, 470), Screen, 10, 0, 30, 4, 6);
        Assert.Equal(600 - 6, layout.Bar.Bottom);
    }

    [Fact]
    public void GoesInside_WhenTheSelectionFillsTheScreen()
    {
        var layout = ToolbarLayout.Compute(Screen, Screen, 10, 8, 30, 4, 6);
        Assert.True(layout.Bar.Bottom <= 1080 && layout.Bar.Top >= 0 && layout.Bar.Right <= 1920);
        Assert.Equal(8, layout.Swatches.Length);
    }

    [Fact]
    public void StaysOnScreen_ForANarrowSelectionAtTheLeftEdge()
    {
        var layout = ToolbarLayout.Compute(new RectI(0, 100, 50, 50), Screen, 10, 0, 30, 4, 6);
        Assert.Equal(0, layout.Bar.Left);
    }

    [Fact]
    public void HitTesting_FindsButtonsAndSwatches()
    {
        var layout = ToolbarLayout.Compute(new RectI(500, 300, 600, 400), Screen, 10, 8, 30, 4, 6);
        var third = layout.Buttons[2];
        Assert.Equal(2, layout.ButtonAt(new PointI(third.X + 5, third.Y + 5)));
        Assert.Equal(-1, layout.ButtonAt(new PointI(0, 0)));
        var swatch = layout.Swatches[7];
        Assert.Equal(7, layout.SwatchAt(new PointI(swatch.X + 1, swatch.Y + 1)));
    }
}
