namespace ScreenShotX.Core.Tests;

/// <summary>What a change of style, size or place does to the annotation picked up (spec 02 §2.7), and to the undo list.</summary>
public class EditorStyleTests
{
    private static AnnotationEditor With(AnnotationKind kind, AnnotationKind? tool = null, AnnotationForm form = AnnotationForm.Auto)
    {
        var editor = new AnnotationEditor { MeasureText = _ => (50, 50) };
        PointF2[] points = kind switch
        {
            AnnotationKind.Text or AnnotationKind.Number => [new(100, 100)],
            _ when AnnotationGeometry.IsStroke(kind, form) => [new(100, 100), new(140, 120), new(180, 100)],
            _ => [new(100, 100), new(180, 160)],
        };
        editor.Document.Load([new Annotation { Id = 0, Kind = kind, Form = form, Points = points, Text = kind is AnnotationKind.Text or AnnotationKind.Number ? "1" : null, StrokeWidth = 7, FontSize = 30, Strength = 9, Color = 0x123456 }]);
        editor.SelectTool(tool ?? kind);
        Assert.True(editor.BeginEdit(new PointI(kind == AnnotationKind.Ellipse ? 140 : 100, 100), any: true));
        editor.FinishPending();
        return editor;
    }

    private static int Undos(AnnotationEditor editor)
    {
        int n = 0;
        while (editor.Document.Undo()) n++;
        return n;
    }

    public static TheoryData<AnnotationKind> Kinds => [.. Enum.GetValues<AnnotationKind>()];

    /// <summary>What there is to change about each kind of annotation, by the cells its own tool offers.</summary>
    [Theory]
    [MemberData(nameof(Kinds))]
    public void An_annotation_takes_over_what_its_own_tool_offers_and_nothing_else(AnnotationKind kind)
    {
        foreach (var tool in Enum.GetValues<AnnotationKind>())
        {
            var own = new AnnotationEditor();
            own.SelectTool(kind);
            void Try(string what, bool has, Action<AnnotationEditor> change)
            {
                var editor = With(kind, tool);
                change(editor);
                Assert.True(has == (Undos(editor) == 1), $"{what} of {kind} with the tool {tool}");
            }
            Try("colour", AnnotationGeometry.UsesColor(kind), e => e.SetColor(0x445566));
            Try("fill", own.Options.Contains(ToolOption.Filled) && tool is AnnotationKind.Rectangle or AnnotationKind.Ellipse, e => { if (e.Options.Contains(ToolOption.Filled)) e.ToggleFilled(); });
            Try("line style", own.Options.Contains(ToolOption.LineStyle), e => e.StepLineStyle());
            Try("rounded corners", own.Options.Contains(ToolOption.Rounded), e => e.ToggleRounded());
            Try("bold", kind == AnnotationKind.Text, e => e.ToggleBold());
            var sizes = With(kind, tool);
            Try("size", sizes.SizeKind == own.SizeKind, e => e.StepSize(2));
        }
    }

    [Fact]
    public void A_colour_the_tool_has_already_still_reaches_the_annotation()
    {
        var editor = With(AnnotationKind.Rectangle);
        editor.SetColor(editor.Color);
        Assert.Equal(editor.Color, editor.Selected!.Color);
        editor.SetColor(editor.Color);
        Assert.Equal(1, Undos(editor));
    }

    [Fact]
    public void Small_steps_that_follow_each_other_are_one_undo_step()
    {
        var editor = With(AnnotationKind.Rectangle);
        for (int i = 0; i < 10; i++) editor.NudgeSelected(1, 0);
        for (int i = 0; i < 10; i++) editor.StepSize(1);
        for (int i = 0; i < 10; i++) editor.ScaleSelected(1);
        editor.Undo();
        Assert.Equal(13, editor.Selected!.StrokeWidth);
        Assert.Equal(110, editor.Selected!.Points[0].X);
        editor.Redo();
        // Undoing and redoing ends the row.
        editor.ScaleSelected(1);
        Assert.Equal(4, Undos(editor));
    }

    [Fact]
    public void A_style_does_not_change_under_a_drag()
    {
        var editor = With(AnnotationKind.Rectangle);
        editor.BeginDraft(new PointI(300, 300));
        editor.StepSize(5);
        editor.SetColor(0x010203);
        Assert.Equal(ToolStyle.Default(AnnotationKind.Rectangle), editor.Style);
        editor.FinishPending();
    }

    [Fact]
    public void Shift_draws_a_straight_piece_in_the_middle_of_a_stroke()
    {
        var gesture = new PointerGesture();
        var editor = new AnnotationEditor(gesture);
        editor.SelectTool(AnnotationKind.Pen);
        editor.BeginDraft(new PointI(0, 0));
        gesture.Move(new PointI(10, 5));
        gesture.Move(new PointI(20, 0));
        // The piece is straight wherever the pointer went on its way.
        gesture.Move(new PointI(60, 90), PointerKeys.Shift);
        gesture.Move(new PointI(120, 0), PointerKeys.Shift);
        gesture.Move(new PointI(120, 40));
        gesture.Move(new PointI(125, 80));
        gesture.End(keep: true);
        var points = editor.Document.Items.Single().Points;
        Assert.Equal([new(0, 0), new(10, 5), new(20, 0), new(23, 0), new(117, 0), new(120, 0), new(120, 40), new(125, 80)], points);
        // As it is drawn, the curve bends only close to the ends of the piece.
        var pieces = StrokeSmoothing.Curve(StrokeSmoothing.Thin(points, 2));
        var from = pieces[0].End;
        foreach (var (control, end) in pieces.Skip(1))
        {
            for (float t = 0; t <= 1; t += 0.1f)
            {
                float x = (1 - t) * (1 - t) * from.X + 2 * t * (1 - t) * control.X + t * t * end.X, y = (1 - t) * (1 - t) * from.Y + 2 * t * (1 - t) * control.Y + t * t * end.Y;
                if (x is > 23 and < 117 && y < 5) Assert.InRange(y, -0.01f, 0.01f);
            }
            from = end;
        }
    }

    [Fact]
    public void The_marker_is_straight_as_a_whole_with_Shift()
    {
        var gesture = new PointerGesture();
        var editor = new AnnotationEditor(gesture);
        editor.SelectTool(AnnotationKind.Marker);
        editor.BeginDraft(new PointI(0, 0));
        gesture.Move(new PointI(10, 25));
        gesture.Move(new PointI(100, 4), PointerKeys.Shift);
        gesture.End(keep: true);
        var points = editor.Document.Items.Single().Points;
        Assert.Equal(2, points.Count);
        Assert.Equal(0, points[1].Y, 3);
    }

    [Fact]
    public void Styles_know_whether_they_have_to_be_written()
    {
        var styles = new ToolStyles();
        styles[AnnotationKind.Pen] = ToolStyle.Default(AnnotationKind.Pen);
        Assert.False(styles.Changed);
        styles[AnnotationKind.Pen] = ToolStyle.Default(AnnotationKind.Pen) with { LineWidth = 9 };
        Assert.True(styles.Changed);
        Assert.False(ToolStyles.FromJson(styles.ToJson()).Changed);
    }
}
