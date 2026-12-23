namespace ScreenShotX.Core;

/// <summary>Buttons of the annotation toolbar, in display order (spec 02 §2.7).</summary>
public enum ToolbarButton
{
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Pen,
    Marker,
    Mosaic,
    Blur,
    Text,
    Number,
    Eraser,
    Undo,
    Redo,
    /// <summary>Recognizes the text in the selection and copies it (spec 01 §1.10).</summary>
    Ocr,
    /// <summary>Joins what scrolls through the selection into one tall picture (spec 01 §1.15).</summary>
    Scroll,
    Cancel,
    Pin,
    Save,
    Copy,
}

/// <summary>What the second row of the toolbar offers after the colour swatches (spec 02 §2.7).</summary>
public enum ToolOption
{
    /// <summary>Opens the colour dialog; shows the current colour.</summary>
    MoreColors,
    SizeDown,
    /// <summary>Shows the current size; not a button.</summary>
    SizeValue,
    SizeUp,
    /// <summary>Steps through solid, dashed and dotted.</summary>
    LineStyle,
    Filled,
    Rounded,
    /// <summary>A slider, three cells wide.</summary>
    Opacity,
    /// <summary>Brush or rectangle, for the tools that come as both.</summary>
    Mode,
    Bold,
    Italic,
    Outline,
    /// <summary>Opens the font dialog.</summary>
    Font,
}

/// <summary>
/// The annotations of one capture and what is being done to them: the document, the selected
/// tool, the shape being drawn and the annotation picked up again (spec 02). Knows nothing about
/// windows or drawing.
///
/// The toolbar's size and the palette are provisional: the reference product's toolbar on
/// Windows has not been observed yet (spec 02 §2.7).
/// </summary>
/// <param name="gesture">What the left button holds; shared with everything else that can be dragged.</param>
/// <param name="styles">The style last used with each tool.</param>
public sealed class AnnotationEditor(PointerGesture? gesture = null, ToolStyles? styles = null)
{
    public static readonly ToolbarButton[] Buttons = Enum.GetValues<ToolbarButton>();

    public static readonly uint[] Palette =
        [0xE53935, 0xFB8C00, 0xFDD835, 0x43A047, 0x1E88E5, 0x8E24AA, 0x000000, 0xFFFFFF];

    public const float ButtonDip = 30f;
    public const float PaddingDip = 4f;
    public const float GapDip = 8f;
    public const float CornerRadiusDip = 10f;
    /// <summary>How near the pointer must be to an annotation or one of its handles to take it.</summary>
    public const float GripDip = 5f;

    private readonly PointerGesture _gesture = gesture ?? new PointerGesture();
    private readonly ToolStyles _styles = styles ?? new ToolStyles();
    private List<PointF2> _draftPoints = [];
    // Where a straight piece drawn with Shift began: how many points of the stroke lie before it; 0 while there is none.
    private int _straightFrom;
    private (RectI Selection, RectI Screen, float Scale, AnnotationKind? Tool, AnnotationForm Form) _layoutKey;
    private ToolbarLayout? _layoutCache;
    // The text annotation whose text is in the edit box right now; it is not drawn meanwhile.
    private int? _retyping;

    public AnnotationDocument Document { get; } = new();

    /// <summary>Scale factor of the screen at a point; sizes are multiplied by it when something is drawn there.</summary>
    public Func<PointI, float> ScaleAt { get; init; } = _ => 1f;

    /// <summary>The size of a text annotation as it is drawn.</summary>
    public Func<Annotation, (float Width, float Height)> MeasureText { get; init; } = _ => default;

    /// <summary>The selected tool; null when not annotating.</summary>
    public AnnotationKind? Tool { get; private set; }

    /// <summary>Selects a tool, or none. Whatever was being drawn is finished and nothing stays picked up.</summary>
    public void SelectTool(AnnotationKind? tool)
    {
        FinishPending();
        SelectedId = null;
        Tool = tool;
    }

    /// <summary>The style of the selected tool.</summary>
    public ToolStyle Style => _styles[Tool ?? AnnotationKind.Rectangle];

    public uint Color => Style.Color;

    /// <summary>The size shown on the toolbar, in logical units: the font size for text, the strength for a rectangle of mosaic or blur, else the stroke width.</summary>
    public float StrokeDip => Style.Size(Tool ?? AnnotationKind.Rectangle);

    /// <summary>What the size on the toolbar is, for its label.</summary>
    public SizeKind SizeKind => ToolStyle.SizeOf(Tool ?? AnnotationKind.Rectangle, Style.Form);

    /// <summary>Whether the selected tool draws freehand strokes right now.</summary>
    public bool ToolIsStroke => Tool is { } tool && AnnotationGeometry.IsStroke(tool, Style.Form);

    /// <summary>The shape being drawn; not part of the document until it is finished.</summary>
    public Annotation? Draft { get; private set; }

    /// <summary>True while a polyline is being laid out click by click.</summary>
    public bool InPolyline { get; private set; }

    public bool HasContent => Document.Items.Count > 0;

    /// <summary>Everything to draw: the document, with the annotation being changed as it is right now, and the draft.</summary>
    public IEnumerable<Annotation> Visible
    {
        get
        {
            foreach (var a in Document.Items)
            {
                if (a.Id == _retyping) continue;
                yield return Preview is { } moved && moved.Id == a.Id ? moved : a;
            }
            if (Draft is not null) yield return Draft;
        }
    }

    // ---- Toolbar ----

    public int SwatchCount => Tool is { } tool && AnnotationGeometry.UsesColor(tool) ? Palette.Length : 0;

    /// <summary>The cells after the swatches in the toolbar's second row, for the selected tool.</summary>
    public IReadOnlyList<ToolOption> Options => Tool switch
    {
        AnnotationKind.Rectangle => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Opacity, ToolOption.LineStyle, ToolOption.Filled, ToolOption.Rounded],
        AnnotationKind.Ellipse => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Opacity, ToolOption.LineStyle, ToolOption.Filled],
        AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Pen => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Opacity, ToolOption.LineStyle],
        AnnotationKind.Marker => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Opacity, ToolOption.Mode],
        AnnotationKind.Text => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Opacity, ToolOption.Bold, ToolOption.Italic, ToolOption.Outline, ToolOption.Font],
        AnnotationKind.Number => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Opacity],
        AnnotationKind.Eraser or AnnotationKind.Mosaic or AnnotationKind.Blur => [ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.Mode],
        _ => [],
    };

    /// <summary>How many cells wide an option is.</summary>
    public static int Span(ToolOption option) => option == ToolOption.Opacity ? 3 : 1;

    /// <param name="screen">The screen the toolbar has to stay on, and its scale factor.</param>
    public ToolbarLayout Layout(RectI selection, RectI screen, float scale)
    {
        var key = (selection, screen, scale, Tool, Style.Form);
        if (_layoutCache is not null && _layoutKey == key) return _layoutCache;
        _layoutKey = key;
        return _layoutCache = ToolbarLayout.Compute(selection, screen, Buttons.Length, SwatchCount,
            Dip.Px(ButtonDip, scale), Dip.Px(PaddingDip, scale), Dip.Px(GapDip, scale), Options.Count, [.. Options.Select(Span)]);
    }

    /// <summary>Where the slider's track runs inside its cell, in screen coordinates.</summary>
    public static (int Left, int Right) OpacityTrack(RectI cell) => (cell.Left + cell.Height / 3, cell.Right - cell.Height / 3);

    public static AnnotationKind? ToolOf(ToolbarButton button) => button switch
    {
        ToolbarButton.Rectangle => AnnotationKind.Rectangle,
        ToolbarButton.Ellipse => AnnotationKind.Ellipse,
        ToolbarButton.Line => AnnotationKind.Line,
        ToolbarButton.Arrow => AnnotationKind.Arrow,
        ToolbarButton.Pen => AnnotationKind.Pen,
        ToolbarButton.Mosaic => AnnotationKind.Mosaic,
        ToolbarButton.Marker => AnnotationKind.Marker,
        ToolbarButton.Blur => AnnotationKind.Blur,
        ToolbarButton.Text => AnnotationKind.Text,
        ToolbarButton.Number => AnnotationKind.Number,
        ToolbarButton.Eraser => AnnotationKind.Eraser,
        _ => null,
    };

    // ---- Style of the selected tool; a picked-up annotation follows ----

    /// <summary>Changes the selected tool's colour, and that of the annotation picked up.</summary>
    public void SetColor(uint rgb) => Restyle(StylePart.Color, s => s with { Color = rgb & 0xFFFFFF });

    /// <summary>The wheel, the size keys and the toolbar's − and +.</summary>
    public void StepSize(int steps)
    {
        if (steps != 0)
            Restyle(SizeKind switch { SizeKind.FontSize => StylePart.FontSize, SizeKind.Strength => StylePart.Strength, _ => StylePart.LineWidth },
                s => s.WithSizeStep(Tool!.Value, steps), "size");
    }

    public void StepLineStyle() => Restyle(StylePart.LineStyle, s => s with { Line = (LineStyle)(((int)s.Line + 1) % 3) });

    public void ToggleFilled() => Restyle(StylePart.Filled, s => s with { Filled = !s.Filled });

    public void ToggleRounded() => Restyle(StylePart.Rounded, s => s with { CornerRadius = s.CornerRadius > 0 ? 0 : CornerRadiusDip });

    public void ToggleBold() => Restyle(StylePart.Text, s => s with { Bold = !s.Bold });

    public void ToggleItalic() => Restyle(StylePart.Text, s => s with { Italic = !s.Italic });

    public void ToggleOutline() => Restyle(StylePart.Text, s => s with { Outline = !s.Outline });

    /// <summary>The font of the text tool; null or empty for the standard one.</summary>
    public void SetFont(string? name, bool bold, bool italic) =>
        Restyle(StylePart.Text, s => s with { FontName = string.IsNullOrWhiteSpace(name) ? null : name.Trim(), Bold = bold, Italic = italic });

    /// <summary>Brush or rectangle, for marker, eraser, mosaic and blur. What is drawn already keeps its shape.</summary>
    public void ToggleMode()
    {
        if (Tool is not { } tool || !AnnotationGeometry.HasForms(tool)) return;
        SelectTool(tool);
        _styles[tool] = Style with { Form = AnnotationGeometry.Normalize(tool, ToolIsStroke ? AnnotationForm.Box : AnnotationForm.Stroke) };
    }

    /// <param name="change">Names changes that make one undo step when they follow each other.</param>
    private void Restyle(StylePart part, Func<ToolStyle, ToolStyle> restyle, string? change = null)
    {
        // What is being drawn or dragged right now stays as it began.
        if (Tool is not { } tool || _gesture.IsHeld) return;
        _styles[tool] = restyle(Style);
        if (Selected is { } a) Document.Replace(Restyled(a, part), change);
    }

    private Annotation Restyled(Annotation a, StylePart part) => AnnotationGeometry.Restyled(a, part, Style, ScaleAt(At(a.Points[0])));

    /// <summary>
    /// The opacity slider was pressed (spec 02 §2.3): it and the annotation picked up follow the
    /// pointer until the button is let go.
    /// </summary>
    /// <param name="cell">The slider's cell of the toolbar.</param>
    public void BeginOpacity(PointI p, RectI cell)
    {
        if (Tool is not { } tool) return;
        var before = Style;
        var (left, right) = OpacityTrack(cell);
        _gesture.Begin((to, _) =>
        {
            _styles[tool] = before.WithOpacity((to.X - left) / (float)Math.Max(1, right - left));
            if (SelectedId is { } id && Document.Find(id) is { } a) Preview = Restyled(a, StylePart.Opacity);
        }, keep =>
        {
            if (!keep) _styles[tool] = before;
            EndPreview(keep);
        });
        _gesture.Move(p);
    }

    /// <summary>Shift + wheel: the annotation picked up gets a tenth larger or smaller per notch (spec 02 §2.2).</summary>
    public bool ScaleSelected(int notches) =>
        !_gesture.IsHeld && Selected is { } a && Document.Replace(AnnotationGeometry.Scale(a, MathF.Pow(1.1f, notches)), "scale");

    private static PointI At(PointF2 p) => new((int)p.X, (int)p.Y);

    // ---- Drawing a new shape ----

    /// <summary>A new annotation in the selected tool's style.</summary>
    private Annotation New(AnnotationKind kind, PointI at, IReadOnlyList<PointF2> points, string? text = null)
    {
        var style = Style;
        float scale = ScaleAt(at);
        return new Annotation
        {
            Id = 0,
            Kind = kind,
            Points = points,
            Text = text,
            Color = style.Color,
            Opacity = style.Opacity,
            StrokeWidth = style.LinePx(scale),
            Strength = style.StrengthPx(scale),
            FontSize = style.FontPx(scale),
            CornerRadius = style.CornerRadius * scale,
            Line = style.Line,
            Filled = style.Filled,
            Form = AnnotationGeometry.Normalize(kind, style.Form),
            Bold = style.Bold,
            Italic = style.Italic,
            Outline = style.Outline,
            FontName = style.FontName,
        };
    }

    /// <summary>Starts drawing with the selected tool; the shape follows the pointer until the button is let go.</summary>
    public void BeginDraft(PointI p)
    {
        if (Tool is not { } tool || tool is AnnotationKind.Text or AnnotationKind.Number) return;
        FinishPending();
        SelectedId = null;
        _straightFrom = 0;
        var start = new PointF2(p.X, p.Y);
        _draftPoints = ToolIsStroke ? [start] : [start, start];
        Draft = New(tool, p, _draftPoints);
        _gesture.Begin(UpdateDraft, EndDraft);
    }

    private void UpdateDraft(PointI p, PointerKeys keys)
    {
        if (Draft is not { } draft) return;
        var point = new PointF2(p.X, p.Y);
        bool shift = keys.HasFlag(PointerKeys.Shift);
        if (!AnnotationGeometry.IsStroke(draft))
        {
            // The last point follows the pointer; for a polyline the points before it are settled.
            _draftPoints[^1] = shift ? AnnotationGeometry.Constrain(draft.Kind, _draftPoints[^2], point) : point;
            return;
        }
        if (!shift) _straightFrom = 0;
        else
        {
            // Shift makes the marker straight as a whole, the other brushes from here on (spec 02 §2.2).
            bool marker = draft.Kind == AnnotationKind.Marker;
            if (_straightFrom == 0) _straightFrom = marker ? 1 : _draftPoints.Count;
            _draftPoints.RemoveRange(_straightFrom, _draftPoints.Count - _straightFrom);
            if (marker) point = AnnotationGeometry.Constrain(draft.Kind, _draftPoints[0], point);
            else _draftPoints.AddRange(StrokeSmoothing.Straight(_draftPoints[^1], point));
        }
        if (_draftPoints[^1] != point) _draftPoints.Add(point);
    }

    private void EndDraft(bool keep)
    {
        if (Draft is not { } draft) return;
        // A line or arrow clicked without dragging becomes a polyline: every further click adds a point (spec 02 §2.2).
        if (keep && draft.Kind is AnnotationKind.Line or AnnotationKind.Arrow && AnnotationGeometry.IsNegligible(draft))
        {
            InPolyline = true;
            _draftPoints[^1] = _draftPoints[0];
            return;
        }
        DropDraft();
        // An accidental click is dropped.
        if (!keep || AnnotationGeometry.IsNegligible(draft)) return;
        var added = Document.Add(draft);
        // A new shape stays selected so it can be adjusted right away (spec 02 §2.5).
        if (AnnotationGeometry.CanSelect(added)) SelectedId = added.Id;
    }

    // The points now belong to the shape alone: the next one gets a list of its own.
    private void DropDraft()
    {
        Draft = null;
        _draftPoints = [];
        InPolyline = false;
    }

    /// <summary>The pointer moved while a polyline is being laid out: its last piece follows.</summary>
    public void MovePolyline(PointI p, PointerKeys keys)
    {
        if (InPolyline) UpdateDraft(p, keys);
    }

    /// <summary>A click while a polyline is being laid out: the point under the pointer is settled.</summary>
    public void AddPolylinePoint(PointI p, PointerKeys keys)
    {
        if (!InPolyline) return;
        UpdateDraft(p, keys);
        if (_draftPoints[^1] != _draftPoints[^2]) _draftPoints.Add(_draftPoints[^1]);
    }

    /// <summary>Ends the polyline being laid out. Returns whether it became an annotation: one point alone does not.</summary>
    public bool FinishPolyline()
    {
        if (!InPolyline || Draft is not { } draft) return false;
        // The last point was only following the pointer.
        PointF2[] settled = [.. _draftPoints.Take(_draftPoints.Count - 1)];
        DropDraft();
        if (settled.Length < 2) return false;
        Document.Add(draft with { Points = settled });
        return true;
    }

    /// <summary>Finishes whatever is half done: a drag, a polyline.</summary>
    public void FinishPending()
    {
        _gesture.End(keep: true);
        FinishPolyline();
    }

    /// <summary>Places the next step number with its centre at p (spec 02 §2.7).</summary>
    public void PlaceNumber(PointI p) =>
        SelectedId = Document.Add(New(AnnotationKind.Number, p, [new PointF2(p.X, p.Y)],
            AnnotationGeometry.NextNumber(Document.Items).ToString(System.Globalization.CultureInfo.InvariantCulture))).Id;

    /// <summary>
    /// The text that was typed becomes an annotation, or replaces the one that was being retyped.
    /// An empty text box produces no annotation (spec 02 §2.4), and removes the one retyped.
    /// </summary>
    public void AddText(string text, PointI topLeft, float fontPx)
    {
        text = text.Replace("\r\n", "\n");
        bool empty = string.IsNullOrWhiteSpace(text);
        if (_retyping is { } id)
        {
            _retyping = null;
            if (Document.Find(id) is not { } old) return;
            if (empty) Document.Remove(id);
            else Document.Replace(old with { Text = text });
            SelectedId = empty ? null : id;
        }
        else if (!empty) SelectedId = Document.Add(New(AnnotationKind.Text, topLeft, [new PointF2(topLeft.X, topLeft.Y)], text) with { FontSize = fontPx }).Id;
    }

    /// <summary>The text annotation at p goes back into the edit box. Returns it, or null if there is none there.</summary>
    public Annotation? BeginRetype(PointI p)
    {
        if (Document.Items.LastOrDefault(a => a.Kind == AnnotationKind.Text && Hits(a, p)) is not { } text) return null;
        _gesture.End(keep: true);
        _retyping = text.Id;
        SelectedId = null;
        return text;
    }

    // ---- Picking an annotation up again (spec 02 §2.5) ----

    public int? SelectedId { get; private set; }

    /// <summary>The annotation picked up, as it is right now.</summary>
    public Annotation? Selected => SelectedId is { } id ? Preview ?? Document.Find(id) : null;

    /// <summary>The annotation picked up while it is being dragged or restyled, before that is part of the document.</summary>
    public Annotation? Preview { get; private set; }

    /// <summary>An annotation is being moved or resized.</summary>
    public bool IsDragging { get; private set; }

    private float Tolerance(PointI p) => GripDip * ScaleAt(p);

    private (float Width, float Height) TextSize(Annotation a) => a.Kind == AnnotationKind.Text ? MeasureText(a) : default;

    private bool Hits(Annotation a, PointI p) => AnnotationGeometry.HitTest(a, new PointF2(p.X, p.Y), Tolerance(p), TextSize(a));

    /// <summary>
    /// What a press at p would take hold of: a handle or the body of the annotation picked up,
    /// or the body of another annotation made with the selected tool. Null when nothing.
    /// </summary>
    /// <param name="any">Ctrl is held: any annotation counts, whatever made it, strokes and polylines too (spec 02 §2.2).</param>
    public (Annotation Annotation, AnnotationGrip Grip)? GripAt(PointI p, bool any = false)
    {
        if (Draft is not null || (Tool is null && !any)) return null;
        if (Selected is { } selected && AnnotationGeometry.GripAt(selected, new PointF2(p.X, p.Y), Tolerance(p), TextSize(selected)) is var grip && grip != AnnotationGrip.None)
            return (selected, grip);
        return Document.Items.LastOrDefault(a => (any || (a.Kind == Tool && AnnotationGeometry.CanSelect(a))) && Hits(a, p)) is { } hit ? (hit, AnnotationGrip.Body) : null;
    }

    /// <summary>Takes hold of whatever is at p. Returns false, changing nothing, if there is nothing there.</summary>
    public bool BeginEdit(PointI p, bool any = false)
    {
        if (GripAt(p, any) is not { } hit) return false;
        SelectedId = hit.Annotation.Id;
        _gesture.Begin(
            (to, keys) => Preview = AnnotationGeometry.Drag(hit.Annotation, hit.Grip, to.X - p.X, to.Y - p.Y, keys.HasFlag(PointerKeys.Shift)),
            EndPreview);
        IsDragging = true;
        return true;
    }

    /// <summary>The drag is over: what it changed becomes one step that undo takes back.</summary>
    private void EndPreview(bool keep)
    {
        if (keep && Preview is { } changed) Document.Replace(changed);
        Preview = null;
        IsDragging = false;
    }

    public void Deselect() => SelectedId = null;

    public bool DeleteSelected()
    {
        _gesture.End(keep: false);
        if (SelectedId is not { } id) return false;
        SelectedId = null;
        return Document.Remove(id);
    }

    /// <summary>The arrow keys move the annotation picked up (spec 02 §2.2). Returns false if there is none.</summary>
    public bool NudgeSelected(int dx, int dy)
    {
        if (Selected is not { } a) return false;
        if (!_gesture.IsHeld) Document.Replace(AnnotationGeometry.Drag(a, AnnotationGrip.Body, dx, dy), "move");
        return true;
    }

    public void Undo()
    {
        FinishPending();
        Document.Undo();
        KeepSelected();
    }

    public void Redo()
    {
        FinishPending();
        Document.Redo();
        KeepSelected();
    }

    /// <summary>Takes back, without a trace, what led from one state of the document to another, if nothing has happened since.</summary>
    public void TakeBack(AnnotationState before, AnnotationState after)
    {
        if (!ReferenceEquals(Document.State, after)) return;
        Document.State = before;
        KeepSelected();
    }

    private void KeepSelected()
    {
        if (SelectedId is { } id && Document.Find(id) is null) SelectedId = null;
    }

    public void ClearAll()
    {
        _gesture.End(keep: false);
        DropDraft();
        SelectedId = null;
        _retyping = null;
        Document.ClearAll();
    }
}
