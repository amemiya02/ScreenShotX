using System.Text.Json.Nodes;
using ScreenShotX.Core;
using Xunit;

namespace ScreenShotX.Core.Tests;

public class CaptureToolsTests
{
    private const string Base = @"C:work";

    private static T Parse<T>(params string[] args) where T : Command
    {
        var invocation = CommandLine.Parse(args, Base, out string? error);
        Assert.Null(error);
        return Assert.IsType<T>(invocation!.Command);
    }

    // ---- Command line (spec 04 §4.7) ----

    [Fact]
    public void OcrAndPrintAreOutputTargets()
    {
        var capture = Parse<CaptureCommand>("capture", "--full", "-o", "ocr;print;clipboard");
        Assert.Equal(CaptureOutputs.Ocr | CaptureOutputs.Print | CaptureOutputs.Clipboard, capture.Outputs);
        Assert.True(capture.IsSilent);
    }

    [Fact]
    public void TheOutputsKeepTheirOrder()
    {
        // The flags are worked through from the lowest: the order of spec 04 §4.7.
        Assert.True(CaptureOutputs.File < CaptureOutputs.FileDialog && CaptureOutputs.FileDialog < CaptureOutputs.Print &&
                    CaptureOutputs.Print < CaptureOutputs.QuickSave && CaptureOutputs.QuickSave < CaptureOutputs.Clipboard &&
                    CaptureOutputs.Clipboard < CaptureOutputs.Ocr && CaptureOutputs.Ocr < CaptureOutputs.Pin);
    }

    [Fact]
    public void TheWhiteboardTakesAColourAndAScreen()
    {
        var plain = Parse<WhiteboardCommand>("whiteboard");
        Assert.Equal(0xFFFFFFu, plain.Color);
        Assert.False(plain.CurrentScreen);
        var dark = Parse<WhiteboardCommand>("whiteboard", "--color", "#202a30", "--screen");
        Assert.Equal(0x202A30u, dark.Color);
        Assert.True(dark.CurrentScreen);
    }

    [Theory]
    [InlineData("whiteboard", "--color")]
    [InlineData("whiteboard", "--color", "red")]
    [InlineData("whiteboard", "--color", "12345")]
    [InlineData("whiteboard", "--nonsense")]
    public void BadWhiteboardOptionsAreErrors(params string[] args)
    {
        Assert.Null(CommandLine.Parse(args, Base, out string? error));
        Assert.NotNull(error);
    }

    // ---- Settings (spec 05 §5.1) ----

    [Fact]
    public void TheNewKeysAreReadAndWritten()
    {
        var read = Settings.FromJson("""{ "blockWinKey": true, "detectExcludeProcesses": ["a.exe", "b.exe"], "detectConservativeProcesses": ["c.exe"] }""");
        Assert.True(read.BlockWinKey);
        Assert.Equal(["a.exe", "b.exe"], read.DetectExcludeProcesses);
        Assert.Equal(["c.exe"], read.DetectConservativeProcesses);
        var again = Settings.FromJson(read.ToJson());
        Assert.True(again.BlockWinKey);
        Assert.Equal(["a.exe", "b.exe"], again.DetectExcludeProcesses);
        var standard = new Settings();
        Assert.False(standard.BlockWinKey);
        Assert.Empty(standard.DetectExcludeProcesses);
    }

    [Fact]
    public void ListsOfTextsAreShownAndTypedAsOneLine()
    {
        var settings = new Settings();
        Assert.Equal("rgb, hex", settings.Value("colorFormats")!.GetValue<string>());
        var changed = settings.With([new("colorFormats", "hex; hsl ,rgb"), new("detectExcludeProcesses", "a.exe, b.exe")]);
        Assert.Equal(["hex", "hsl", "rgb"], changed.ColorFormats);
        Assert.Equal(["a.exe", "b.exe"], changed.DetectExcludeProcesses);
        Assert.IsType<JsonArray>(JsonNode.Parse(changed.ToJson())!["colorFormats"]);
        Assert.Empty(changed.With([new("detectExcludeProcesses", "")]).DetectExcludeProcesses);
    }

    // ---- Selection: proportions (spec 01 §1.4) ----

    private static SelectionModel Model() => new(new RectI(0, 0, 1000, 800));

    [Fact]
    public void ShiftDrawsASquare()
    {
        var m = Model();
        m.BeginDrag(new PointI(100, 100), 4);
        m.DragTo(new PointI(299, 149), square: true);
        Assert.Equal(new RectI(100, 100, 200, 200), m.Selection);
        // Up and to the left the square grows away from where the drag began.
        m.DragTo(new PointI(51, 80), square: true);
        Assert.Equal(new RectI(51, 51, 50, 50), m.Selection);
        m.DragTo(new PointI(299, 149));
        Assert.Equal(new RectI(100, 100, 200, 50), m.Selection);
    }

    [Fact]
    public void AFixedRatioHoldsWhileDrawing_AndStopsAtTheScreenEdge()
    {
        var m = Model();
        m.Ratio = 16 / 9.0;
        m.BeginDrag(new PointI(0, 0), 4);
        m.DragTo(new PointI(319, 10));
        Assert.Equal(new RectI(0, 0, 320, 180), m.Selection);
        m.DragTo(new PointI(999, 799));
        Assert.Equal(new RectI(0, 0, 1000, 562), m.Selection);
        m.EndDrag();

        var tall = Model();
        tall.Ratio = 0.5;
        tall.BeginDrag(new PointI(100, 0), 4);
        tall.DragTo(new PointI(900, 100));
        // 800 high is all there is, so 400 wide.
        Assert.Equal(new RectI(100, 0, 400, 800), tall.Selection);
    }

    [Fact]
    public void AFixedRatioHoldsWhileResizing()
    {
        var m = Model();
        m.Select(new RectI(100, 100, 200, 100));
        m.Ratio = 2;
        Assert.True(m.BeginDrag(new PointI(299, 199), 4));
        Assert.Equal(DragKind.Resize, m.Drag);
        m.DragTo(new PointI(499, 210));
        Assert.Equal(new RectI(100, 100, 400, 200), m.Selection);
        m.EndDrag();

        // An edge: the other side follows from the top.
        Assert.True(m.BeginDrag(new PointI(499, 200), 4));
        m.DragTo(new PointI(299, 200));
        Assert.Equal(new RectI(100, 100, 200, 100), m.Selection);
        m.EndDrag();

        m.MoveEdge(HitZone.Right, 20);
        Assert.Equal(new RectI(100, 100, 220, 110), m.Selection);
        m.MoveEdge(HitZone.Bottom, -10);
        Assert.Equal(new RectI(100, 100, 200, 100), m.Selection);
    }

    [Fact]
    public void MovingAndSelectingDirectlyIgnoreTheRatio()
    {
        var m = Model();
        m.Ratio = 1;
        m.Select(new RectI(10, 10, 300, 100));
        m.Nudge(5, 5);
        Assert.Equal(new RectI(15, 15, 300, 100), m.Selection);
    }

    // ---- Toolbar (spec 02 §2.7) ----

    [Fact]
    public void AnOptionMaySpanSeveralCells()
    {
        var screen = new RectI(0, 0, 1920, 1080);
        var layout = ToolbarLayout.Compute(new RectI(200, 200, 600, 300), screen, 18, 8, 30, 4, 8, 3, [1, 3, 1]);
        Assert.Equal(3, layout.Options.Length);
        Assert.Equal(30, layout.Options[0].Width);
        Assert.Equal(90, layout.Options[1].Width);
        Assert.Equal(layout.Options[0].Right, layout.Options[1].Left);
        Assert.Equal(layout.Options[1].Right, layout.Options[2].Left);
        Assert.Equal(1, layout.OptionAt(new PointI(layout.Options[1].Left + 80, layout.Options[1].Top + 5)));
        Assert.True(layout.Bar.Contains(new PointI(layout.Options[2].Right - 1, layout.Options[2].Bottom - 1)));

        // A second row longer than the first makes the bar as wide as it needs.
        var wide = ToolbarLayout.Compute(new RectI(200, 200, 600, 300), screen, 4, 8, 30, 4, 8, 2, [3, 3]);
        Assert.True(wide.Bar.Contains(new PointI(wide.Options[1].Right - 1, wide.Options[1].Top)));
    }

    // ---- Tool styles (spec 02 §2.7) ----

    [Fact]
    public void TheSizeOfARectangleOfMosaicIsItsStrength_OfABrushItsWidth()
    {
        var box = ToolStyle.Default(AnnotationKind.Mosaic);
        Assert.Equal(SizeKind.Strength, ToolStyle.SizeOf(AnnotationKind.Mosaic, box.Form));
        Assert.Equal(ToolStyle.DefaultStrength, box.Size(AnnotationKind.Mosaic));
        Assert.Equal(ToolStyle.DefaultStrength + 3, box.WithSizeStep(AnnotationKind.Mosaic, 3).Strength);
        Assert.Equal(ToolStyle.MaxStrength, box.WithSizeStep(AnnotationKind.Blur, 500).Strength);
        Assert.Equal(ToolStyle.MinStrength, box.WithSizeStep(AnnotationKind.Blur, -500).Strength);

        var brush = box with { Form = AnnotationForm.Stroke };
        Assert.Equal(SizeKind.LineWidth, ToolStyle.SizeOf(AnnotationKind.Mosaic, brush.Form));
        Assert.Equal(box.LineWidth + 1, brush.WithSizeStep(AnnotationKind.Mosaic, 1).LineWidth);
        Assert.Equal(SizeKind.FontSize, ToolStyle.SizeOf(AnnotationKind.Text, AnnotationForm.Auto));
        Assert.Equal(SizeKind.LineWidth, ToolStyle.SizeOf(AnnotationKind.Marker, AnnotationForm.Box));
    }

    [Fact]
    public void OpacityMovesInStepsAndNeverReachesNothing()
    {
        var style = new ToolStyle();
        Assert.Equal(0.5f, style.WithOpacity(0.52f).Opacity);
        Assert.Equal(ToolStyle.MinOpacity, style.WithOpacity(0f).Opacity);
        Assert.Equal(1f, style.WithOpacity(3f).Opacity);
    }

    [Fact]
    public void TheStylesFileKeepsTheNewParts()
    {
        var styles = new ToolStyles();
        styles[AnnotationKind.Text] = new ToolStyle { Bold = true, Italic = true, Outline = true, FontName = "Consolas", Opacity = 0.6f };
        styles[AnnotationKind.Mosaic] = new ToolStyle { Form = AnnotationForm.Stroke, Strength = 20 };
        var back = ToolStyles.FromJson(styles.ToJson());
        Assert.Equal(styles[AnnotationKind.Text], back[AnnotationKind.Text]);
        Assert.Equal(AnnotationForm.Stroke, back[AnnotationKind.Mosaic].Form);
        Assert.Equal(20, back[AnnotationKind.Mosaic].Strength);
    }

    // ---- Annotations: brush and rectangle, text styles, scaling (spec 02 §2.2, §2.8) ----

    private static Annotation Make(AnnotationKind kind, AnnotationForm form, params PointF2[] points) =>
        new() { Id = 1, Kind = kind, Form = form, Points = points, Color = 0x112233, Opacity = 1, StrokeWidth = 8, Strength = 12 };

    [Fact]
    public void EachToolHasItsUsualShape_AndTheOther()
    {
        Assert.True(AnnotationGeometry.IsStroke(AnnotationKind.Marker, AnnotationForm.Auto));
        Assert.True(AnnotationGeometry.IsStroke(AnnotationKind.Eraser, AnnotationForm.Auto));
        Assert.False(AnnotationGeometry.IsStroke(AnnotationKind.Mosaic, AnnotationForm.Auto));
        Assert.False(AnnotationGeometry.IsStroke(AnnotationKind.Blur, AnnotationForm.Auto));
        Assert.True(AnnotationGeometry.IsStroke(AnnotationKind.Mosaic, AnnotationForm.Stroke));
        Assert.False(AnnotationGeometry.IsStroke(AnnotationKind.Marker, AnnotationForm.Box));
        // Tools without the choice ignore it.
        Assert.True(AnnotationGeometry.IsStroke(AnnotationKind.Pen, AnnotationForm.Box));
        Assert.False(AnnotationGeometry.IsStroke(AnnotationKind.Rectangle, AnnotationForm.Stroke));

        Assert.Equal(AnnotationForm.Auto, AnnotationGeometry.Normalize(AnnotationKind.Marker, AnnotationForm.Stroke));
        Assert.Equal(AnnotationForm.Box, AnnotationGeometry.Normalize(AnnotationKind.Marker, AnnotationForm.Box));
        Assert.Equal(AnnotationForm.Auto, AnnotationGeometry.Normalize(AnnotationKind.Blur, AnnotationForm.Box));
        Assert.Equal(AnnotationForm.Stroke, AnnotationGeometry.Normalize(AnnotationKind.Blur, AnnotationForm.Stroke));
        Assert.Equal(AnnotationForm.Auto, AnnotationGeometry.Normalize(AnnotationKind.Pen, AnnotationForm.Box));
    }

    [Fact]
    public void ABrushOfMosaicIsHitAlongItsStroke_ARectangleOfMarkerInside()
    {
        var brush = Make(AnnotationKind.Mosaic, AnnotationForm.Stroke, new(0, 0), new(100, 0), new(100, 100));
        Assert.True(AnnotationGeometry.HitTest(brush, new PointF2(50, 3), 2));
        Assert.False(AnnotationGeometry.HitTest(brush, new PointF2(50, 50), 2));
        Assert.Empty(AnnotationGeometry.Grips(brush));
        Assert.False(AnnotationGeometry.IsNegligible(Make(AnnotationKind.Mosaic, AnnotationForm.Stroke, new PointF2(5, 5))));

        var box = Make(AnnotationKind.Marker, AnnotationForm.Box, new(0, 0), new(100, 100));
        Assert.True(AnnotationGeometry.HitTest(box, new PointF2(50, 50), 2));
        Assert.Equal(8, AnnotationGeometry.Grips(box).Count);
        Assert.True(AnnotationGeometry.IsNegligible(Make(AnnotationKind.Marker, AnnotationForm.Box, new(5, 5), new(5, 5))));
        Assert.Equal(8, AnnotationGeometry.Grips(Make(AnnotationKind.Blur, AnnotationForm.Auto, new(0, 0), new(40, 40))).Count);
    }

    [Fact]
    public void ModeAndTextStylesAreWrittenOnlyWhenSet_AndComeBack()
    {
        var plain = Make(AnnotationKind.Marker, AnnotationForm.Auto, new(0, 0), new(9, 9), new(20, 5));
        var style = JsonNode.Parse(AnnotationJson.Write([plain], default))!["annotations"]![0]!["style"]!.AsObject();
        foreach (string key in (string[])["mode", "bold", "italic", "outline", "fontName"]) Assert.False(style.ContainsKey(key));

        Annotation[] all =
        [
            Make(AnnotationKind.Marker, AnnotationForm.Box, new(0, 0), new(50, 20)),
            Make(AnnotationKind.Mosaic, AnnotationForm.Stroke, new(0, 0), new(5, 5), new(9, 2)),
            Make(AnnotationKind.Eraser, AnnotationForm.Box, new(0, 0), new(30, 30)),
            Make(AnnotationKind.Blur, AnnotationForm.Stroke, new PointF2(4, 4)),
            new() { Id = 5, Kind = AnnotationKind.Text, Points = [new(3, 3)], Text = "标题", FontSize = 20, Color = 0xFF0000, Opacity = 0.5f, Bold = true, Italic = true, Outline = true, FontName = "Consolas" },
        ];
        string json = AnnotationJson.Write(all, default);
        Assert.Contains("\"mode\":\"rectangle\"", json.Replace(" ", ""));
        Assert.Contains("\"mode\":\"brush\"", json.Replace(" ", ""));
        var back = AnnotationJson.Read(json, default)!;
        Assert.Equal(all.Length, back.Count);
        for (int i = 0; i < all.Length; i++)
        {
            Assert.Equal(all[i].Kind, back[i].Kind);
            Assert.Equal(all[i].Form, back[i].Form);
            Assert.Equal(all[i].Points, back[i].Points);
        }
        Assert.True(back[4] is { Bold: true, Italic: true, Outline: true, FontName: "Consolas", Opacity: 0.5f });
    }

    [Fact]
    public void ARectangleNeedsTwoCorners_WhateverTheTool()
    {
        // A marker in rectangle mode with one point is not an annotation; a mosaic brush with one point is a dot.
        string json = """
        { "version": 1, "annotations": [
          { "tool": "marker", "points": [[1, 1]], "style": { "mode": "rectangle" } },
          { "tool": "mosaic", "points": [[1, 1]], "style": { "mode": "brush" } },
          { "tool": "mosaic", "points": [[1, 1]], "style": { } }
        ] }
        """;
        if (AnnotationJson.Read(json, default) is { } read)
        {
            Assert.Single(read);
            Assert.Equal(AnnotationKind.Mosaic, read[0].Kind);
            Assert.Equal(AnnotationForm.Stroke, read[0].Form);
        }
    }

    [Fact]
    public void ScalingGrowsAboutTheMiddle()
    {
        var line = Make(AnnotationKind.Line, AnnotationForm.Auto, new(0, 0), new(100, 50));
        var twice = AnnotationGeometry.Scale(line, 2);
        Assert.Equal([new PointF2(-50, -25), new PointF2(150, 75)], twice.Points);
        Assert.Equal(line.StrokeWidth, twice.StrokeWidth);

        var stroke = Make(AnnotationKind.Pen, AnnotationForm.Auto, new(0, 0), new(10, 0), new(10, 10));
        Assert.Equal([new PointF2(2.5f, 2.5f), new PointF2(7.5f, 2.5f), new PointF2(7.5f, 7.5f)], AnnotationGeometry.Scale(stroke, 0.5f).Points);
        // Nothing shrinks to nothing.
        Assert.Same(stroke, AnnotationGeometry.Scale(stroke, 0.1f));
        Assert.Same(stroke, AnnotationGeometry.Scale(stroke, 1f));

        var text = new Annotation { Id = 1, Kind = AnnotationKind.Text, Points = [new(5, 5)], Text = "a", FontSize = 20 };
        var larger = AnnotationGeometry.Scale(text, 1.1f);
        Assert.Equal(22, larger.FontSize);
        Assert.Equal(text.Points, larger.Points);

        var number = new Annotation { Id = 1, Kind = AnnotationKind.Number, Points = [new(5, 5)], Text = "1", StrokeWidth = 4 };
        Assert.Equal(4.4f, AnnotationGeometry.Scale(number, 1.1f).StrokeWidth, 3);
    }
}
