using System.Text.Json.Nodes;
using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class AnnotationJsonTests
{
    private static Annotation Make(AnnotationKind kind, params float[] xy)
    {
        var points = new List<PointF2>();
        for (int i = 0; i < xy.Length; i += 2) points.Add(new PointF2(xy[i], xy[i + 1]));
        return new Annotation { Id = 0, Kind = kind, Points = points, Color = 0x112233, StrokeWidth = 4, FontSize = 20, Strength = 10 };
    }

    [Fact]
    public void Write_HasTheSharedShape_WithPointsFromThePicturesCorner()
    {
        var a = Make(AnnotationKind.Rectangle, 110, 220, 150.5f, 260) with { Opacity = 0.5f };
        var file = JsonNode.Parse(AnnotationJson.Write([a], new PointF2(100, 200)))!.AsObject();

        Assert.Equal(1, (int)file["version"]!);
        var item = file["annotations"]![0]!.AsObject();
        Assert.Equal(a.Uuid, (string)item["id"]!);
        Assert.Equal(a.Uuid.ToUpperInvariant(), a.Uuid);
        Assert.True(Guid.TryParseExact(a.Uuid, "D", out _));
        Assert.Equal("rectangle", (string)item["tool"]!);
        Assert.Equal(10, (double)item["points"]![0]![0]!);
        Assert.Equal(20, (double)item["points"]![0]![1]!);
        Assert.Equal(50.5, (double)item["points"]![1]![0]!);
        var style = item["style"]!.AsObject();
        Assert.Equal(0x11, (int)style["color"]!["red"]!);
        Assert.Equal(0x22, (int)style["color"]!["green"]!);
        Assert.Equal(0x33, (int)style["color"]!["blue"]!);
        Assert.Equal(0.5, (double)style["opacity"]!);
        Assert.Equal(4, (double)style["lineWidth"]!);
        Assert.Equal(20, (double)style["fontSize"]!);
        Assert.Equal(10, (double)style["strength"]!);
        // What macOS does not write is left out unless it is in use.
        Assert.False(style.ContainsKey("lineStyle"));
        Assert.False(style.ContainsKey("filled"));
        Assert.False(style.ContainsKey("cornerRadius"));
        Assert.False(item.ContainsKey("text"));
    }

    [Fact]
    public void EveryTool_SurvivesARoundTrip()
    {
        var all = new List<Annotation>
        {
            Make(AnnotationKind.Rectangle, 1, 2, 30, 40) with { Filled = true, CornerRadius = 6, Line = LineStyle.Dashed },
            Make(AnnotationKind.Ellipse, 1, 2, 30, 40) with { Line = LineStyle.Dotted },
            Make(AnnotationKind.Line, 1, 2, 30, 40, 50, 10),
            Make(AnnotationKind.Arrow, 1, 2, 30, 40),
            Make(AnnotationKind.Pen, 1, 2, 3, 4, 5, 6),
            Make(AnnotationKind.Marker, 1, 2, 3, 4) with { Opacity = 0.4f },
            Make(AnnotationKind.Mosaic, 1, 2, 30, 40),
            Make(AnnotationKind.Blur, 1, 2, 30, 40),
            Make(AnnotationKind.Text, 5, 6) with { Text = "两行\ntext" },
            Make(AnnotationKind.Eraser, 1, 2, 3, 4),
            Make(AnnotationKind.Number, 9, 9) with { Text = "3" },
        };
        var origin = new PointF2(-40, 25);
        var back = AnnotationJson.Read(AnnotationJson.Write(all, origin), origin)!;

        Assert.Equal(all.Count, back.Count);
        for (int i = 0; i < all.Count; i++)
        {
            Assert.Equal(all[i].Kind, back[i].Kind);
            Assert.Equal(all[i].Points, back[i].Points);
            Assert.Equal(all[i] with { Points = [] }, back[i] with { Points = [] });
        }
    }

    [Fact]
    public void Read_TakesADocumentWrittenByMacOS()
    {
        // Sorted keys and all five style values, as its encoder writes them.
        const string json = """
            { "annotations" : [ { "id" : "6F9619FF-8B86-D011-B42D-00C04FC964FF", "points" : [ [ 10, 20 ], [ 110.5, 80 ] ],
                "style" : { "color" : { "blue" : 36, "green" : 28, "red" : 237 }, "fontSize" : 18, "lineWidth" : 3, "opacity" : 1, "strength" : 12 },
                "tool" : "arrow" },
              { "id" : "7F9619FF-8B86-D011-B42D-00C04FC964FF", "points" : [ [ 5, 5 ] ], "text" : "2",
                "style" : { "color" : { "blue" : 0, "green" : 242, "red" : 255 }, "fontSize" : 18, "lineWidth" : 16, "opacity" : 0.4, "strength" : 12 },
                "tool" : "number" } ], "version" : 1 }
            """;
        var read = AnnotationJson.Read(json, new PointF2(1000, 500))!;

        Assert.Equal(2, read.Count);
        Assert.Equal(AnnotationKind.Arrow, read[0].Kind);
        Assert.Equal([new PointF2(1010, 520), new PointF2(1110.5f, 580)], read[0].Points);
        Assert.Equal(0xED1C24u, read[0].Color);
        Assert.Equal(3, read[0].StrokeWidth);
        Assert.Equal("6F9619FF-8B86-D011-B42D-00C04FC964FF", read[0].Uuid);
        Assert.Equal("2", read[1].Text);
        Assert.Equal(0.4f, read[1].Opacity);
    }

    [Fact]
    public void Read_SkipsWhatItCannotUse_AndKeepsTheRest()
    {
        const string json = """
            { "version": 1, "annotations": [
              { "tool": "hologram", "points": [[1, 2]], "style": {} },
              { "tool": "rectangle", "points": [[1, 2]] },
              { "tool": "pencil", "points": "none" },
              17,
              { "tool": "pencil", "points": [[1, 2], ["x", 3], [4, 5]], "style": { "lineWidth": "wide", "futureKey": true } } ] }
            """;
        var read = AnnotationJson.Read(json, default)!;

        var only = Assert.Single(read);
        Assert.Equal([new PointF2(1, 2), new PointF2(4, 5)], only.Points);
        Assert.Equal(ToolStyle.Default(AnnotationKind.Pen).LineWidth, only.StrokeWidth);
        Assert.Equal(ToolStyle.DefaultColor, only.Color);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("{ \"version\": 1 }")]
    public void Read_ReturnsNull_ForWhatIsNotADocument(string json) => Assert.Null(AnnotationJson.Read(json, default));

    [Theory]
    [InlineData("\"version\": 1,", true)]
    [InlineData("", true)]
    [InlineData("\"version\": 2,", false)]
    public void Read_SkipsADocumentOfAVersionItDoesNotKnow(string version, bool known)
    {
        var read = AnnotationJson.Read($$"""{ {{version}} "annotations": [ { "tool": "pencil", "points": [[1, 2]], "style": {} } ] }""", default);
        Assert.Equal(known ? 1 : null, read?.Count);
    }

    [Fact]
    public void Document_Load_GivesFreshIdsAndNothingToUndo()
    {
        var doc = new AnnotationDocument();
        doc.Add(Make(AnnotationKind.Pen, 1, 1));
        doc.Load([Make(AnnotationKind.Line, 0, 0, 5, 5), Make(AnnotationKind.Line, 0, 0, 9, 9)]);

        Assert.Equal(2, doc.Items.Count);
        Assert.NotEqual(doc.Items[0].Id, doc.Items[1].Id);
        Assert.False(doc.CanUndo);
        Assert.Same(doc.Items[1], doc.Find(doc.Items[1].Id));
    }

    [Fact]
    public void ToolStyles_RememberPerTool_AndComeBackFromJson()
    {
        var styles = new ToolStyles();
        Assert.Equal(0.4f, styles[AnnotationKind.Marker].Opacity);
        Assert.Equal(16f, styles[AnnotationKind.Eraser].LineWidth);
        Assert.Equal(3f, styles[AnnotationKind.Rectangle].LineWidth);

        styles[AnnotationKind.Rectangle] = styles[AnnotationKind.Rectangle] with { Color = 0x00FF00, LineWidth = 7, Filled = true, Line = LineStyle.Dotted, CornerRadius = 10 };
        styles[AnnotationKind.Text] = styles[AnnotationKind.Text].WithSizeStep(AnnotationKind.Text, 4);
        string json = styles.ToJson();
        var back = ToolStyles.FromJson(json);

        Assert.Equal(styles[AnnotationKind.Rectangle], back[AnnotationKind.Rectangle]);
        Assert.Equal(22f, back[AnnotationKind.Text].FontSize);
        Assert.Equal(3f, back[AnnotationKind.Text].LineWidth);
        Assert.Equal(ToolStyle.Default(AnnotationKind.Marker), back[AnnotationKind.Marker]);
        // Tools left at their defaults are not written.
        Assert.DoesNotContain("marker", json);
        Assert.Equal(ToolStyle.Default(AnnotationKind.Pen), ToolStyles.FromJson("{ broken")[AnnotationKind.Pen]);
    }

    [Fact]
    public void SizeSteps_StayInRange()
    {
        var style = new ToolStyle();
        Assert.Equal(ToolStyle.MinLineWidth, style.WithSizeStep(AnnotationKind.Pen, -50).LineWidth);
        Assert.Equal(ToolStyle.MaxLineWidth, style.WithSizeStep(AnnotationKind.Pen, 500).LineWidth);
        Assert.Equal(ToolStyle.MaxFontSize, style.WithSizeStep(AnnotationKind.Text, 500).FontSize);
    }
}

public class AnnotationEditingTests
{
    private static Annotation Shape(AnnotationKind kind, float x0, float y0, float x1, float y1, bool filled = false) => new()
    {
        Id = 1, Kind = kind, Points = [new PointF2(x0, y0), new PointF2(x1, y1)], StrokeWidth = 2, Filled = filled,
    };

    [Fact]
    public void HollowRectangle_IsHitOnItsOutlineOnly()
    {
        var r = Shape(AnnotationKind.Rectangle, 100, 100, 200, 180);
        Assert.True(AnnotationGeometry.HitTest(r, new PointF2(150, 101), 3));
        Assert.True(AnnotationGeometry.HitTest(r, new PointF2(203, 140), 3));
        Assert.False(AnnotationGeometry.HitTest(r, new PointF2(150, 140), 3));
        Assert.False(AnnotationGeometry.HitTest(r, new PointF2(150, 90), 3));
        Assert.True(AnnotationGeometry.HitTest(r with { Filled = true }, new PointF2(150, 140), 3));
    }

    [Fact]
    public void Ellipse_IsHitOnItsOutline_OrAnywhereInsideWhenFilled()
    {
        var e = Shape(AnnotationKind.Ellipse, 100, 100, 300, 200);
        Assert.True(AnnotationGeometry.HitTest(e, new PointF2(200, 100), 3));
        Assert.True(AnnotationGeometry.HitTest(e, new PointF2(100, 150), 3));
        Assert.False(AnnotationGeometry.HitTest(e, new PointF2(200, 150), 3));
        // The corner of its box is well outside the curve.
        Assert.False(AnnotationGeometry.HitTest(e, new PointF2(102, 102), 3));
        Assert.True(AnnotationGeometry.HitTest(e with { Filled = true }, new PointF2(200, 150), 3));
    }

    [Fact]
    public void Line_IsHitAlongItsLength()
    {
        var line = Shape(AnnotationKind.Arrow, 0, 0, 100, 100);
        Assert.True(AnnotationGeometry.HitTest(line, new PointF2(50, 52), 3));
        Assert.False(AnnotationGeometry.HitTest(line, new PointF2(50, 60), 3));
        Assert.False(AnnotationGeometry.HitTest(line, new PointF2(110, 110), 3));
    }

    [Fact]
    public void TextAndNumber_AreHitInsideTheirBox()
    {
        var text = new Annotation { Id = 1, Kind = AnnotationKind.Text, Points = [new PointF2(10, 10)], Text = "abc", FontSize = 20 };
        Assert.True(AnnotationGeometry.HitTest(text, new PointF2(40, 20), 2, (60, 24)));
        Assert.False(AnnotationGeometry.HitTest(text, new PointF2(80, 20), 2, (60, 24)));

        var number = new Annotation { Id = 1, Kind = AnnotationKind.Number, Points = [new PointF2(50, 50)], Text = "1", StrokeWidth = 3 };
        float radius = AnnotationGeometry.BadgeRadius(3);
        Assert.Equal(12, radius);
        Assert.Equal(9, AnnotationGeometry.BadgeRadius(1));
        Assert.True(AnnotationGeometry.HitTest(number, new PointF2(50 + radius, 50), 1));
        Assert.False(AnnotationGeometry.HitTest(number, new PointF2(50 + radius + 3, 50), 1));
        Assert.Equal((38, 38, 62, 62), AnnotationGeometry.Bounds(number));
    }

    [Fact]
    public void OnlyShapesTextAndNumbers_CanBePickedUpAgain()
    {
        Assert.True(AnnotationGeometry.CanSelect(Shape(AnnotationKind.Rectangle, 0, 0, 5, 5)));
        Assert.True(AnnotationGeometry.CanSelect(Shape(AnnotationKind.Arrow, 0, 0, 5, 5)));
        Assert.False(AnnotationGeometry.CanSelect(Shape(AnnotationKind.Pen, 0, 0, 5, 5)));
        Assert.False(AnnotationGeometry.CanSelect(Shape(AnnotationKind.Mosaic, 0, 0, 5, 5)));
        var polyline = Shape(AnnotationKind.Line, 0, 0, 5, 5) with { Points = [new PointF2(0, 0), new PointF2(5, 5), new PointF2(9, 0)] };
        Assert.False(AnnotationGeometry.CanSelect(polyline));
    }

    [Fact]
    public void Grips_AreFoundBeforeTheBody()
    {
        var r = Shape(AnnotationKind.Rectangle, 100, 100, 200, 180, filled: true);
        Assert.Equal(8, AnnotationGeometry.Grips(r).Count);
        Assert.Equal(AnnotationGrip.TopLeft, AnnotationGeometry.GripAt(r, new PointF2(101, 99), 4));
        Assert.Equal(AnnotationGrip.Bottom, AnnotationGeometry.GripAt(r, new PointF2(150, 181), 4));
        Assert.Equal(AnnotationGrip.Body, AnnotationGeometry.GripAt(r, new PointF2(150, 140), 4));
        Assert.Equal(AnnotationGrip.None, AnnotationGeometry.GripAt(r, new PointF2(300, 300), 4));

        var line = Shape(AnnotationKind.Line, 0, 0, 100, 0);
        Assert.Equal(AnnotationGrip.End, AnnotationGeometry.GripAt(line, new PointF2(99, 1), 4));
        Assert.Equal(AnnotationGrip.Body, AnnotationGeometry.GripAt(line, new PointF2(50, 1), 4));
        Assert.Empty(AnnotationGeometry.Grips(new Annotation { Id = 1, Kind = AnnotationKind.Text, Points = [new PointF2(0, 0)], Text = "x" }));
    }

    [Fact]
    public void Drag_MovesTheBody_OrOneEdgeOrEnd()
    {
        var r = Shape(AnnotationKind.Rectangle, 100, 100, 200, 180);
        Assert.Equal([new PointF2(110, 95), new PointF2(210, 175)], AnnotationGeometry.Drag(r, AnnotationGrip.Body, 10, -5).Points);
        Assert.Equal((100, 100, 230, 180), AnnotationGeometry.Drag(r, AnnotationGrip.Right, 30, 99).Box());
        Assert.Equal((90, 80, 200, 180), AnnotationGeometry.Drag(r, AnnotationGrip.TopLeft, -10, -20).Box());
        // Dragging an edge past the opposite one turns the box over instead of breaking it.
        Assert.Equal((200, 100, 250, 180), AnnotationGeometry.Drag(r, AnnotationGrip.Left, 150, 0).Box());

        var line = Shape(AnnotationKind.Arrow, 0, 0, 100, 0);
        Assert.Equal([new PointF2(0, 0), new PointF2(100, 40)], AnnotationGeometry.Drag(line, AnnotationGrip.End, 0, 40).Points);
        Assert.Equal([new PointF2(-5, 5), new PointF2(100, 0)], AnnotationGeometry.Drag(line, AnnotationGrip.Start, -5, 5).Points);
        var snapped = AnnotationGeometry.Drag(line, AnnotationGrip.End, 0, 4, constrain: true).Points[1];
        Assert.Equal(0, snapped.Y, 3);
        Assert.Same(line, AnnotationGeometry.Drag(line, AnnotationGrip.None, 5, 5));
    }

    [Fact]
    public void NextNumber_IsOneMoreThanTheHighest()
    {
        Annotation N(string text) => new() { Id = 0, Kind = AnnotationKind.Number, Points = [new PointF2(0, 0)], Text = text };
        Assert.Equal(1, AnnotationGeometry.NextNumber([]));
        Assert.Equal(6, AnnotationGeometry.NextNumber([N("2"), N("5"), N("x"), Shape(AnnotationKind.Line, 0, 0, 1, 1) with { Text = "99" }]));
    }

    [Fact]
    public void AccidentalClicks_AreNegligible_ThinBoxesAreNot()
    {
        Assert.True(AnnotationGeometry.IsNegligible(Shape(AnnotationKind.Rectangle, 10, 10, 11, 11)));
        Assert.False(AnnotationGeometry.IsNegligible(Shape(AnnotationKind.Rectangle, 10, 10, 11, 90)));
        Assert.True(AnnotationGeometry.IsNegligible(Shape(AnnotationKind.Arrow, 10, 10, 11, 10)));
        Assert.False(AnnotationGeometry.IsNegligible(Shape(AnnotationKind.Arrow, 10, 10, 30, 10)));
        Assert.False(AnnotationGeometry.IsNegligible(new Annotation { Id = 0, Kind = AnnotationKind.Pen, Points = [new PointF2(1, 1)] }));
        Assert.True(AnnotationGeometry.IsNegligible(new Annotation { Id = 0, Kind = AnnotationKind.Text, Points = [new PointF2(1, 1)], Text = "  " }));
    }

    [Fact]
    public void Siblings_PairUpTheTools()
    {
        Assert.Equal(AnnotationKind.Ellipse, AnnotationGeometry.Sibling(AnnotationKind.Rectangle));
        Assert.Equal(AnnotationKind.Line, AnnotationGeometry.Sibling(AnnotationKind.Arrow));
        Assert.Equal(AnnotationKind.Mosaic, AnnotationGeometry.Sibling(AnnotationKind.Blur));
        Assert.Null(AnnotationGeometry.Sibling(AnnotationKind.Pen));
    }
}

public class CaptureScreenLayoutTests
{
    private static readonly RectI Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void Toolbar_PutsOptionsAfterTheSwatches()
    {
        var layout = ToolbarLayout.Compute(new RectI(500, 300, 900, 400), Screen, 17, 8, 30, 4, 8, optionCount: 5);
        Assert.Equal(5, layout.Options.Length);
        Assert.Equal(layout.Swatches[7].Right, layout.Options[0].Left);
        Assert.Equal(layout.Swatches[0].Top, layout.Options[4].Top);
        Assert.Equal(3, layout.OptionAt(new PointI(layout.Options[3].X + 2, layout.Options[3].Y + 2)));
        Assert.Equal(-1, layout.OptionAt(new PointI(layout.Swatches[0].X + 2, layout.Swatches[0].Y + 2)));
        Assert.Equal(17 * 30 + 8, layout.Bar.Width);
    }

    [Fact]
    public void Toolbar_HasASecondRow_ForOptionsWithoutSwatches()
    {
        var with = ToolbarLayout.Compute(new RectI(500, 300, 900, 400), Screen, 17, 0, 30, 4, 8, optionCount: 3);
        var without = ToolbarLayout.Compute(new RectI(500, 300, 900, 400), Screen, 17, 0, 30, 4, 8);
        Assert.True(with.Bar.Height > without.Bar.Height);
        Assert.Equal(with.Buttons[0].Left, with.Options[0].Left);
    }

    [Fact]
    public void Hints_SitBottomLeft_AndMoveOutOfTheWay()
    {
        Assert.Equal(new RectI(12, 868, 300, 200), PanelPlacement.Place(Screen, 300, 200, 12, []));
        // The size label is in the bottom-left corner: go to the bottom-right one.
        Assert.Equal(new RectI(1608, 868, 300, 200), PanelPlacement.Place(Screen, 300, 200, 12, [new RectI(20, 900, 90, 20)]));
        // Both bottom corners are taken.
        Assert.Equal(new RectI(1608, 12, 300, 200),
            PanelPlacement.Place(Screen, 300, 200, 12, [new RectI(20, 900, 90, 20), new RectI(1700, 1000, 10, 10)]));
        // Nowhere is free: stay where it would have been.
        Assert.Equal(new RectI(12, 868, 300, 200), PanelPlacement.Place(Screen, 300, 200, 12, [Screen]));
    }

    [Fact]
    public void Space_MovesTheSelectionBeingDrawn_ThenTheDragGoesOn()
    {
        var model = new SelectionModel(Screen);
        model.BeginDrag(new PointI(100, 100), 6);
        model.DragTo(new PointI(300, 200));
        Assert.Equal(new RectI(100, 100, 201, 101), model.Selection);

        model.DragTo(new PointI(350, 260), moveWhole: true);
        Assert.Equal(new RectI(150, 160, 201, 101), model.Selection);

        // Space released: the corner under the pointer is dragged again, from the moved anchor.
        model.DragTo(new PointI(400, 300));
        Assert.Equal(new RectI(150, 160, 251, 141), model.Selection);
    }

    [Fact]
    public void Space_StopsAtTheEdgeOfTheScreens_WithoutChangingTheSize()
    {
        var model = new SelectionModel(Screen);
        model.BeginDrag(new PointI(100, 100), 6);
        model.DragTo(new PointI(300, 200));
        model.DragTo(new PointI(50, 20), moveWhole: true);
        Assert.Equal(new RectI(0, 0, 201, 101), model.Selection);
    }

    [Fact]
    public void Space_AlsoMovesASelectionBeingResized()
    {
        var model = new SelectionModel(Screen);
        model.Select(new RectI(100, 100, 200, 100));
        model.BeginDrag(new PointI(299, 150), 6);
        Assert.Equal(DragKind.Resize, model.Drag);
        model.DragTo(new PointI(349, 150));
        Assert.Equal(new RectI(100, 100, 250, 100), model.Selection);
        model.DragTo(new PointI(359, 170), moveWhole: true);
        Assert.Equal(new RectI(110, 120, 250, 100), model.Selection);
        model.DragTo(new PointI(379, 170));
        Assert.Equal(new RectI(110, 120, 270, 100), model.Selection);
    }
}

public class CaptureSettingsTests
{
    [Fact]
    public void NewKeys_HaveDefaults_AndAreWrittenOnlyWhenChanged()
    {
        var s = new Settings();
        Assert.False(s.CrossLinesOnStart);
        Assert.Empty(s.RegionPresets);
        Assert.DoesNotContain("regionPresets", s.ToJson());

        s.CrossLinesOnStart = true;
        s.RegionPresets.Add(new RegionPreset("图标 Icon", 256, 256));
        var back = Settings.FromJson(s.ToJson());
        Assert.True(back.CrossLinesOnStart);
        Assert.Equal([new RegionPreset("图标 Icon", 256, 256)], back.RegionPresets);
    }

    [Fact]
    public void RegionPresets_AreReadLeniently()
    {
        var s = Settings.FromJson("""
            { "regionPresets": [
                { "name": "HD", "width": 1280, "height": 720 },
                { "name": "", "width": 10, "height": 10 },
                { "name": "no size" },
                { "name": "negative", "width": -5, "height": 10 },
                "text", { "name": " padded ", "width": 5, "height": 6.5 }, { "name": " ok ", "width": 5, "height": 6 } ] }
            """);
        Assert.Equal([new RegionPreset("HD", 1280, 720), new RegionPreset("ok", 5, 6)], s.RegionPresets);
        Assert.Empty(Settings.FromJson("""{ "regionPresets": "none" }""").RegionPresets);
    }

    [Fact]
    public void Whiteboard_IsACommandWithoutOptions()
    {
        Assert.IsType<WhiteboardCommand>(CommandLine.Parse(["whiteboard"], ".", out _)!.Command);
        Assert.Null(CommandLine.Parse(["whiteboard", "--red"], ".", out string? error));
        Assert.NotNull(error);
        Assert.Contains("whiteboard", CommandLine.Usage);
    }
}
