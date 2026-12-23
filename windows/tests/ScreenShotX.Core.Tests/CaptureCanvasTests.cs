namespace ScreenShotX.Core.Tests;

/// <summary>The mouse on the capture screen, from the press to whatever ends the drag (spec 01 §1.2 to §1.4, 02 §2.2).</summary>
public class CaptureCanvasTests
{
    private static readonly RectI Screen = new(0, 0, 1000, 800), Region = new(100, 100, 600, 400);

    /// <summary>A capture with a region, as the program puts it together, and the mouse as Windows would hold it.</summary>
    private sealed class Capture
    {
        public CaptureCanvas Canvas { get; }
        public ToolStyles Styles { get; } = new();
        public bool MouseHeld { get; private set; }
        public AnnotationEditor Editor => Canvas.Editor;
        public SelectionModel Model => Canvas.Model;
        public AnnotationDocument Document => Editor.Document;
        public ToolbarLayout? Toolbar => Model is { Selection: { } s, Drag: DragKind.None } ? Editor.Layout(s, Screen, 1) : null;
        public RectI? Label => Editor.Tool is null && !Canvas.FixedRegion && Model.Selection is { } s ? new RectI(s.Left, s.Top - 26, 80, 20) : null;

        public Capture(RectI? region, AnnotationKind? tool = null, bool whiteboard = false, bool pin = false)
        {
            var gesture = new PointerGesture(Hold);
            var editor = new AnnotationEditor(gesture, Styles) { MeasureText = a => (a.Text!.Length * a.FontSize / 2, a.FontSize) };
            Canvas = new CaptureCanvas(new SelectionModel(Screen), gesture) { Editor = editor, Whiteboard = whiteboard, FixedRegion = whiteboard || pin };
            if (region is { } r) Model.Select(r);
            Editor.SelectTool(tool);
        }

        // Letting go of the mouse is reported back as a lost capture, as Windows does it.
        private void Hold(bool on)
        {
            Assert.NotEqual(on, MouseHeld);
            MouseHeld = on;
            if (!on) Canvas.Cancel();
        }

        public PressResult Press(int x, int y, PointerKeys keys = PointerKeys.None, bool second = false) => Canvas.Press(new PointI(x, y), keys, second, Toolbar, Label);

        public void Move(int x, int y, PointerKeys keys = PointerKeys.None) => Canvas.Move(new PointI(x, y), keys);

        public DragKind Release(int x, int y, PointerKeys keys = PointerKeys.None) => Canvas.Release(new PointI(x, y), keys);

        public void Click(int x, int y)
        {
            Press(x, y);
            Release(x, y);
        }

        public void Drag(int x, int y, int toX, int toY, PointerKeys keys = PointerKeys.None)
        {
            Press(x, y, keys);
            Move((x + toX) / 2, (y + toY) / 2, keys);
            Move(toX, toY, keys);
            Release(toX, toY, keys);
        }

        /// <summary>Two quick clicks, in the order Windows reports them. Returns what the second press was.</summary>
        public PressKind DoubleClick(int x, int y)
        {
            Click(x, y);
            var kind = Press(x, y, second: true).Kind;
            Release(x, y);
            return kind;
        }

        public PointI Middle(ToolbarButton button) => Middle(Toolbar!.Buttons[(int)button]);
        public PointI Middle(ToolOption option) => Middle(Toolbar!.Options[Editor.Options.ToList().IndexOf(option)]);
        private static PointI Middle(RectI r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    private static int Undos(AnnotationDocument document)
    {
        int n = 0;
        while (document.Undo()) n++;
        return n;
    }

    // ---- The selection ----

    [Theory]
    [InlineData(103, 300)]
    [InlineData(698, 497)]
    [InlineData(104, 104)]
    [InlineData(400, 300)]
    public void A_click_on_the_selection_without_moving_changes_nothing(int x, int y)
    {
        var c = new Capture(Region);
        c.Click(x, y);
        Assert.Equal(Region, c.Model.Selection);
        c.Press(x, y);
        c.Move(x + 40, y + 30);
        Assert.NotEqual(Region, c.Model.Selection);
    }

    [Fact]
    public void A_drag_given_up_leaves_the_selection_as_it_was()
    {
        var c = new Capture(Region);
        c.Press(100, 300);
        c.Move(300, 300);
        c.Canvas.Cancel();
        Assert.Equal(Region, c.Model.Selection);
        Assert.Equal(DragKind.None, c.Model.Drag);
        var none = new Capture(null);
        none.Press(100, 300);
        none.Move(300, 500);
        Assert.True(none.Canvas.Interrupt());
        Assert.Null(none.Model.Selection);
        Assert.False(none.MouseHeld);
    }

    [Fact]
    public void Shift_moves_the_selection_along_a_row_or_a_column()
    {
        var c = new Capture(Region);
        c.Press(400, 300);
        c.Move(430, 320, PointerKeys.Shift);
        Assert.Equal(Region.Offset(30, 0), c.Model.Selection);
        c.Move(430, 350, PointerKeys.Shift);
        Assert.Equal(Region.Offset(0, 50), c.Model.Selection);
        c.Move(430, 350);
        Assert.Equal(Region.Offset(30, 50), c.Model.Selection);
    }

    [Fact]
    public void A_click_takes_the_highlighted_window_also_when_the_hand_shakes_a_little()
    {
        var c = new Capture(null);
        c.Model.SetHover(Region);
        c.Press(300, 300);
        c.Move(301, 300);
        Assert.Equal(DragKind.Create, c.Release(301, 302));
        Assert.Equal(Region, c.Model.Selection);
        Assert.Equal(PressKind.DoubleClick, c.Press(301, 302, second: true).Kind);
    }

    [Fact]
    public void A_double_click_counts_even_where_the_toolbar_has_come_up_under_it()
    {
        var c = new Capture(null);
        c.Model.SetHover(Screen);
        c.Click(990, 770);
        Assert.True(c.Toolbar!.Bar.Contains(new PointI(985, 770)));
        Assert.Equal(PressKind.DoubleClick, c.Press(985, 770, second: true).Kind);
    }

    // ---- Double clicks ----

    [Fact]
    public void Fast_clicks_on_a_button_are_clicks()
    {
        var c = new Capture(Region, AnnotationKind.Rectangle);
        var undo = c.Middle(ToolbarButton.Undo);
        for (int i = 0; i < 4; i++)
        {
            var pressed = c.Press(undo.X, undo.Y, second: i % 2 == 1);
            Assert.Equal((PressKind.Button, ToolbarButton.Undo), (pressed.Kind, pressed.Button));
            c.Release(undo.X, undo.Y);
        }
        var plus = c.Middle(ToolOption.SizeUp);
        for (int i = 0; i < 4; i++)
        {
            var pressed = c.Press(plus.X, plus.Y, second: i % 2 == 1);
            Assert.Equal((PressKind.Option, ToolOption.SizeUp), (pressed.Kind, pressed.Option));
        }
    }

    [Theory]
    [InlineData(AnnotationKind.Pen)]
    [InlineData(AnnotationKind.Marker)]
    [InlineData(AnnotationKind.Eraser)]
    [InlineData(AnnotationKind.Number)]
    [InlineData(AnnotationKind.Rectangle)]
    [InlineData(AnnotationKind.Mosaic)]
    [InlineData(AnnotationKind.Arrow)]
    [InlineData(null)]
    public void The_first_click_of_a_double_click_leaves_nothing_behind(AnnotationKind? tool)
    {
        var c = new Capture(Region, AnnotationKind.Rectangle);
        c.Drag(150, 150, 250, 250);
        c.Drag(300, 150, 350, 250);
        c.Editor.Undo();
        c.Editor.SelectTool(tool);
        var before = c.Document.State;
        Assert.Equal(PressKind.DoubleClick, c.DoubleClick(500, 400));
        Assert.Equal(before.Items, c.Document.Items);
        // Not even in what can be undone and redone.
        Assert.True(c.Document.CanRedo);
        Assert.Equal(1, Undos(c.Document));
        Assert.False(c.Editor.InPolyline);
        Assert.False(c.MouseHeld);
    }

    [Fact]
    public void Two_quick_strokes_from_the_same_spot_are_two_strokes()
    {
        var c = new Capture(Region, AnnotationKind.Pen);
        c.Drag(300, 300, 340, 300);
        Assert.Equal(PressKind.None, c.Press(300, 300, second: true).Kind);
        c.Move(300, 340);
        c.Release(300, 340);
        Assert.Equal(2, c.Document.Items.Count);
    }

    [Fact]
    public void On_the_whiteboard_a_double_click_is_two_dots()
    {
        var c = new Capture(Screen, AnnotationKind.Pen, whiteboard: true);
        Assert.Equal(PressKind.None, c.DoubleClick(500, 400));
        Assert.Equal(2, c.Document.Items.Count);
        c.Editor.SelectTool(AnnotationKind.Line);
        Assert.Equal(PressKind.None, c.DoubleClick(500, 400));
        Assert.False(c.Editor.InPolyline);
        Assert.Equal(2, c.Document.Items.Count);
    }

    [Fact]
    public void A_double_click_ends_a_polyline_at_its_last_point_and_only_that()
    {
        var c = new Capture(Region, AnnotationKind.Arrow);
        c.Click(200, 200);
        c.Move(300, 200);
        c.Click(300, 200);
        c.Move(300, 300);
        Assert.Equal(PressKind.None, c.DoubleClick(300, 300));
        Assert.False(c.Editor.InPolyline);
        Assert.Equal([new(200, 200), new(300, 200), new(300, 300)], c.Document.Items.Single().Points);
    }

    [Fact]
    public void A_double_click_with_the_text_tool_opens_the_text_under_it()
    {
        var c = new Capture(Region, AnnotationKind.Text);
        Assert.Equal(PressKind.NewText, c.Press(300, 300).Kind);
        c.Editor.AddText("words", new PointI(300, 300), 20);
        c.Click(310, 310);
        var again = c.Press(310, 310, second: true);
        Assert.Equal((PressKind.Retype, "words"), (again.Kind, again.Text?.Text));
        Assert.Empty(c.Editor.Visible);
        c.Editor.AddText("others", new PointI(0, 0), 20);
        Assert.Equal("others", c.Document.Items.Single().Text);
    }

    [Fact]
    public void A_double_click_that_ends_typing_with_its_first_click_counts()
    {
        var c = new Capture(Region, AnnotationKind.Text);
        c.Press(300, 300);
        c.Editor.AddText("words", new PointI(300, 300), 20);
        var after = c.Document.State;
        PressResult Press(PointI p, bool second) => c.Canvas.Press(p, second: second, toolbar: c.Toolbar, spent: !second);
        Assert.Equal(PressKind.None, Press(new PointI(500, 400), false).Kind);
        Assert.Equal(PressKind.DoubleClick, Press(new PointI(500, 400), true).Kind);
        Assert.Same(after, c.Document.State);
        // On the toolbar the second press is a click of its own.
        c.Model.Select(Screen);
        var copy = c.Middle(ToolbarButton.Copy);
        Assert.True(Screen.Contains(copy));
        Assert.Equal(PressKind.None, Press(copy, false).Kind);
        Assert.Equal(PressKind.Button, Press(copy, true).Kind);
    }

    // ---- One gesture, one step ----

    [Fact]
    public void The_opacity_slider_is_one_step_and_goes_back_when_given_up()
    {
        var c = new Capture(Region, AnnotationKind.Rectangle);
        c.Drag(150, 150, 250, 250);
        var slider = c.Middle(ToolOption.Opacity);
        c.Press(slider.X, slider.Y);
        Assert.InRange(c.Editor.Style.Opacity, 0.45f, 0.55f);
        Assert.Equal(c.Editor.Style.Opacity, c.Editor.Visible.Single().Opacity);
        for (int x = 0; x < 30; x++) c.Move(slider.X - x, slider.Y);
        c.Canvas.Cancel();
        Assert.Equal(1f, c.Editor.Style.Opacity);
        Assert.Equal(1f, c.Editor.Visible.Single().Opacity);
        c.Press(slider.X, slider.Y);
        for (int x = 0; x < 500; x++) c.Move(slider.X - x, slider.Y);
        c.Release(slider.X - 500, slider.Y);
        Assert.Equal(ToolStyle.MinOpacity, c.Document.Items.Single().Opacity);
        Assert.Equal(2, Undos(c.Document));
    }

    [Fact]
    public void The_opacity_can_be_dragged_while_a_polyline_waits_for_its_next_point()
    {
        var c = new Capture(Region, AnnotationKind.Line);
        c.Click(150, 150);
        c.Click(200, 160);
        Assert.True(c.Editor.InPolyline);
        var slider = c.Middle(ToolOption.Opacity);
        c.Press(slider.X, slider.Y);
        c.Move(slider.X - 500, slider.Y);
        Assert.Equal(ToolStyle.MinOpacity, c.Editor.Style.Opacity);
        c.Release(slider.X - 500, slider.Y);
        Assert.True(c.Editor.InPolyline);
        c.Move(230, 230);
        c.Editor.FinishPolyline();
        Assert.Equal(2, c.Document.Items.Single().Points.Count);
    }

    [Fact]
    public void On_a_pin_the_edge_can_be_drawn_on_too()
    {
        // The area of a pin cannot be resized, so nothing is there to take hold of.
        var c = new Capture(Region, AnnotationKind.Rectangle, pin: true);
        c.Drag(Region.Left + 1, Region.Top + 1, Region.Left + 60, Region.Top + 60);
        Assert.Single(c.Document.Items);
        Assert.Equal(Region, c.Model.Selection);
    }

    [Fact]
    public void Another_button_keeps_what_is_being_drawn_and_does_nothing_else()
    {
        var c = new Capture(Region, AnnotationKind.Rectangle);
        c.Press(150, 150);
        c.Move(250, 250);
        Assert.True(c.Canvas.Interrupt());
        Assert.Single(c.Document.Items);
        // The left button comes up later, after nothing.
        c.Move(400, 400);
        Assert.Equal(DragKind.None, c.Release(400, 400));
        Assert.Equal([new(150, 150), new(250, 250)], c.Document.Items.Single().Points);
        Assert.False(c.Canvas.Interrupt());
    }

    [Fact]
    public void A_lost_mouse_takes_the_drawing_back()
    {
        var c = new Capture(Region, AnnotationKind.Rectangle);
        c.Drag(150, 150, 250, 250);
        var state = c.Document.State;
        c.Press(250, 250);
        c.Move(300, 300);
        c.Canvas.Cancel();
        c.Editor.Deselect();
        c.Press(400, 400);
        c.Move(500, 450);
        c.Canvas.Cancel();
        Assert.Same(state, c.Document.State);
        Assert.Null(c.Editor.Draft);
        Assert.Null(c.Editor.Preview);
    }

    [Fact]
    public void Ctrl_takes_hold_of_a_stroke_with_any_tool()
    {
        var c = new Capture(Region, AnnotationKind.Pen);
        c.Drag(200, 200, 300, 200);
        c.Editor.SelectTool(AnnotationKind.Text);
        c.Drag(250, 200, 270, 230, PointerKeys.Ctrl);
        Assert.Equal(new PointF2(220, 230), c.Document.Items.Single().Points[0]);
        Assert.Equal(2, Undos(c.Document));
    }

    // ---- Anything at all ----

    private enum Act { Press, Second, Move, Release, Other, Lost, Undo, Redo, Tool, Size, Color, Nudge, Delete, Key }

    private sealed record Step(Act Act, int X, int Y, PointerKeys Keys, int N);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Whatever_happens_a_drag_ends_cleanly_and_is_one_step(bool whiteboard) => Property.ForAll(
        "canvas" + whiteboard,
        r => Enumerable.Range(0, r.Next(1, 40)).Select(_ => new Step(
            r.Next(3) == 0 ? (Act)r.Next(Enum.GetValues<Act>().Length) : (Act)r.Next(4),
            // Mostly close together, so that annotations, handles, edges and the toolbar are hit.
            r.Next(4) == 0 ? r.Next(-50, 1050) : 90 + 20 * r.Next(8), r.Next(4) == 0 ? r.Next(-50, 850) : 90 + 20 * r.Next(8),
            (PointerKeys)r.Next(8), r.Next(20))).ToList(),
        steps =>
        {
            var c = new Capture(whiteboard ? Screen : steps.Count % 3 == 0 ? null : Region, whiteboard ? AnnotationKind.Pen : null, whiteboard);
            foreach (var step in steps) Do(c, step);
            c.Canvas.Cancel();
            Assert.False(c.MouseHeld);
            Assert.Equal(DragKind.None, c.Model.Drag);
            Assert.Null(c.Editor.Preview);
            Assert.True(c.Editor.Draft is null || c.Editor.InPolyline);
            // Undoing everything leads back to the empty picture.
            Undos(c.Document);
            Assert.Empty(c.Document.Items);
        },
        steps => Shrink.List(steps), trials: 3000, format: steps => string.Join("; ", steps));

    private static void Do(Capture c, Step s)
    {
        var before = c.Document.State;
        var selection = c.Model.Selection;
        int undos = before.Undo.Count();
        bool held = c.Canvas.Gesture.IsHeld;
        switch (s.Act)
        {
            case Act.Press or Act.Second:
                c.Press(s.X, s.Y, s.Keys, s.Act == Act.Second);
                break;
            case Act.Move:
                c.Move(s.X, s.Y, s.Keys);
                Assert.Same(before, c.Document.State);
                break;
            case Act.Release:
                c.Release(s.X, s.Y, s.Keys);
                Assert.False(c.Canvas.Gesture.IsHeld);
                break;
            case Act.Other:
                Assert.Equal(held, c.Canvas.Interrupt());
                break;
            case Act.Lost:
                var drag = c.Model.Drag;
                c.Canvas.Cancel();
                Assert.Same(before, c.Document.State);
                if (drag == DragKind.None) Assert.Equal(selection, c.Model.Selection);
                break;
            case Act.Undo: c.Editor.Undo(); break;
            case Act.Redo: c.Editor.Redo(); break;
            case Act.Tool: c.Editor.SelectTool(s.N < 11 ? (AnnotationKind)s.N : null); break;
            case Act.Size: c.Editor.StepSize(s.N - 10); break;
            case Act.Color: c.Editor.SetColor((uint)s.N * 1000); break;
            case Act.Nudge: c.Editor.NudgeSelected(1, s.N - 10); break;
            case Act.Delete: c.Editor.DeleteSelected(); break;
            case Act.Key: c.Editor.ScaleSelected(s.N - 10); break;
        }
        Assert.Equal(c.Canvas.Gesture.IsHeld, c.MouseHeld);
        if (c.Editor.SelectedId is { } id) Assert.NotNull(c.Document.Find(id));
        // A press may also finish what an earlier one left unfinished, and then place something itself.
        int most = s.Act is Act.Press or Act.Second ? 2 : 1;
        if (s.Act is not (Act.Undo or Act.Redo)) Assert.InRange(c.Document.State.Undo.Count(), 0, undos + most);
    }
}
