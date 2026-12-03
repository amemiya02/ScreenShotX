using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Capture;

/// <summary>Buttons of the annotation toolbar, in display order (spec 02 §2.6, §2.7).</summary>
internal enum ToolbarButton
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
    Cancel,
    /// <summary>Recognizes the text in the selection and copies it (spec 01 §1.10).</summary>
    Ocr,
    Pin,
    Save,
    Copy,
}

/// <summary>What the second row of the toolbar offers after the colour swatches (spec 02 §2.7).</summary>
internal enum ToolOption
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
/// Annotation state of one capture: the document, the selected tool, the shape currently being
/// drawn and the annotation picked up for editing. Knows nothing about windows.
///
/// The toolbar's size and the palette are provisional: the reference product's toolbar on
/// Windows has not been observed yet (spec 02 §2.7).
/// </summary>
internal sealed class AnnotationEditor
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

    private static bool _stylesDirty;
    private static string? _stylesFile;

    // The reworked copies of the frame, newest last; each is as large as the frame, so only a few are kept.
    private readonly List<(SourceKey Key, byte[] Pixels)> _sources = new();
    private const int MaxSources = 4;
    private bool _polyline;
    private AnnotationGrip _grip;
    private PointI _gripFrom;
    private Annotation? _gripOriginal;
    // The text annotation whose text is in the edit box right now; it is not drawn meanwhile.
    private int? _retyping;

    /// <summary>The style last used with each tool; shared by every capture and kept across restarts (spec 02 §2.7).</summary>
    public static ToolStyles Styles { get; private set; } = new();

    /// <summary>Where the styles are kept between runs; null keeps them in memory only. Setting it reads the file.</summary>
    public static string? StylesFile
    {
        get => _stylesFile;
        set
        {
            _stylesFile = value;
            _stylesDirty = false;
            Styles = new ToolStyles();
            try
            {
                if (value is not null && File.Exists(value)) Styles = ToolStyles.FromJson(File.ReadAllText(value));
            }
            catch (Exception ex)
            {
                Log.Error("The annotation styles could not be read", ex);
            }
        }
    }

    /// <summary>Writes the styles if they changed. Called when a capture ends, not at every turn of the wheel.</summary>
    public static void SaveStyles()
    {
        if (!_stylesDirty || _stylesFile is not { } file) return;
        _stylesDirty = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Styles.ToJson());
        }
        catch (Exception ex)
        {
            Log.Error("The annotation styles could not be written", ex);
        }
    }

    public AnnotationDocument Document { get; } = new();

    /// <summary>Scale factor of the screen at a point; sizes are multiplied by it when something is drawn there.</summary>
    public Func<PointI, float> ScaleAt { get; init; } = _ => 1f;

    /// <summary>The selected tool; null when not annotating.</summary>
    public AnnotationKind? Tool { get; private set; }

    /// <summary>Selects a tool, or none. Whatever was being drawn is finished and nothing stays picked up.</summary>
    public void SelectTool(AnnotationKind? tool)
    {
        FinishPending();
        Deselect();
        Tool = tool;
    }

    /// <summary>The style of the selected tool.</summary>
    public ToolStyle Style => Styles[Tool ?? AnnotationKind.Rectangle];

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
    public bool InPolyline => _polyline;

    public bool HasContent => Document.Items.Count > 0;

    /// <summary>Everything to draw: the document, with the annotation being dragged as it is right now, and the draft.</summary>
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

    /// <summary>The reworked copies of the picture that the annotations around need, each once.</summary>
    public List<SourceKey> NeededSources()
    {
        var keys = new List<SourceKey>();
        foreach (var a in Visible)
            if (SourceKey.Of(a) is { } key && !keys.Contains(key)) keys.Add(key);
        return keys;
    }

    /// <summary>The frame changed: the reworked copies are of the old picture.</summary>
    public void ForgetSources() => _sources.Clear();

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

    public ToolbarLayout Layout(RectI selection, MonitorInfo monitor)
    {
        float s = monitor.Scale;
        var options = Options;
        return ToolbarLayout.Compute(selection, monitor.Bounds, Buttons.Length, SwatchCount,
            OverlayStyle.Px(ButtonDip, s), OverlayStyle.Px(PaddingDip, s), OverlayStyle.Px(GapDip, s), options.Count, [.. options.Select(Span)]);
    }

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
    public void SetColor(uint rgb)
    {
        if (!ChangeStyle(s => s with { Color = rgb & 0xFFFFFF })) return;
        if (Selected is { } a) Document.Replace(a with { Color = rgb & 0xFFFFFF });
    }

    /// <summary>The wheel, the size keys and the toolbar's − and +.</summary>
    public void StepSize(int steps)
    {
        if (Tool is not { } tool || steps == 0 || !ChangeStyle(s => s.WithSizeStep(tool, steps))) return;
        if (Selected is not { } a) return;
        float scale = ScaleAt(At(a.Points[0]));
        Document.Replace(SizeKind switch
        {
            SizeKind.FontSize => a with { FontSize = FontPx(scale) },
            SizeKind.Strength => a with { Strength = StrengthPx(scale) },
            _ => a with { StrokeWidth = StrokePx(scale) },
        });
    }

    /// <summary>The opacity slider (spec 02 §2.3): 0 to 1, kept away from nothing at all.</summary>
    public void SetOpacity(float opacity)
    {
        if (!ChangeStyle(s => s.WithOpacity(opacity))) return;
        if (Selected is { } a) Document.Replace(a with { Opacity = Style.Opacity });
    }

    /// <summary>Brush or rectangle, for marker, eraser, mosaic and blur. What is drawn already keeps its shape.</summary>
    public void ToggleMode()
    {
        if (Tool is not { } tool || !AnnotationGeometry.HasForms(tool)) return;
        FinishPending();
        Deselect();
        ChangeStyle(s => s with { Form = AnnotationGeometry.Normalize(tool, AnnotationGeometry.IsStroke(tool, s.Form) ? AnnotationForm.Box : AnnotationForm.Stroke) });
    }

    public void ToggleBold() => ChangeText(s => s with { Bold = !s.Bold });

    public void ToggleItalic() => ChangeText(s => s with { Italic = !s.Italic });

    public void ToggleOutline() => ChangeText(s => s with { Outline = !s.Outline });

    /// <summary>The font of the text tool; null or empty for the standard one.</summary>
    public void SetFont(string? name, bool bold, bool italic) =>
        ChangeText(s => s with { FontName = string.IsNullOrWhiteSpace(name) || name == AnnotationRenderer.TextFont ? null : name.Trim(), Bold = bold, Italic = italic });

    private void ChangeText(Func<ToolStyle, ToolStyle> change)
    {
        if (Tool != AnnotationKind.Text || !ChangeStyle(change)) return;
        var style = Style;
        if (Selected is { Kind: AnnotationKind.Text } a)
            Document.Replace(a with { Bold = style.Bold, Italic = style.Italic, Outline = style.Outline, FontName = style.FontName });
    }

    /// <summary>Shift + wheel: the annotation picked up gets a tenth larger or smaller per notch (spec 02 §2.2).</summary>
    public bool ScaleSelected(int notches)
    {
        if (Selected is not { } a || IsDragging || notches == 0) return false;
        var scaled = AnnotationGeometry.Scale(a, MathF.Pow(1.1f, notches));
        if (scaled == a) return false;
        Document.Replace(scaled);
        return true;
    }

    public void StepLineStyle()
    {
        if (!ChangeStyle(s => s with { Line = (LineStyle)(((int)s.Line + 1) % 3) })) return;
        if (Selected is { } a) Document.Replace(a with { Line = Style.Line });
    }

    public void ToggleFilled()
    {
        if (!ChangeStyle(s => s with { Filled = !s.Filled })) return;
        if (Selected is { } a) Document.Replace(a with { Filled = Style.Filled });
    }

    public void ToggleRounded()
    {
        if (!ChangeStyle(s => s with { CornerRadius = s.CornerRadius > 0 ? 0 : CornerRadiusDip })) return;
        if (Selected is { Kind: AnnotationKind.Rectangle } a) Document.Replace(a with { CornerRadius = Style.CornerRadius * ScaleAt(At(a.Points[0])) });
    }

    private bool ChangeStyle(Func<ToolStyle, ToolStyle> change)
    {
        if (Tool is not { } tool) return false;
        var before = Styles[tool];
        var after = change(before);
        if (after == before) return false;
        Styles[tool] = after;
        _stylesDirty = true;
        return true;
    }

    private float StrokePx(float scale) => MathF.Max(1f, MathF.Round(Style.LineWidth * scale));

    /// <summary>Mosaic block side, or twice the blur radius, in pixels.</summary>
    private float StrengthPx(float scale) => MathF.Max(2f, MathF.Round(Style.Strength * scale));

    public int FontPx(float scale) => OverlayStyle.Px(Style.FontSize, scale);

    private static PointI At(PointF2 p) => new((int)p.X, (int)p.Y);

    // ---- Drawing a new shape ----

    public void BeginDraft(PointI p)
    {
        if (Tool is not { } tool || tool is AnnotationKind.Text or AnnotationKind.Number) return;
        Deselect();
        float scale = ScaleAt(p);
        var style = Style;
        var start = new PointF2(p.X, p.Y);
        _polyline = false;
        Draft = new Annotation
        {
            Id = 0,
            Kind = tool,
            Points = AnnotationGeometry.IsStroke(tool, style.Form) ? [start] : [start, start],
            Form = AnnotationGeometry.Normalize(tool, style.Form),
            Color = style.Color,
            Opacity = style.Opacity,
            StrokeWidth = StrokePx(scale),
            Line = style.Line,
            Filled = style.Filled && tool is AnnotationKind.Rectangle or AnnotationKind.Ellipse,
            CornerRadius = tool == AnnotationKind.Rectangle ? style.CornerRadius * scale : 0,
            Strength = tool is AnnotationKind.Blur or AnnotationKind.Mosaic ? StrengthPx(scale) : style.Strength,
            FontSize = style.FontSize,
        };
    }

    public void UpdateDraft(PointI p, bool constrain)
    {
        if (Draft is not { } draft) return;
        var point = new PointF2(p.X, p.Y);
        if (AnnotationGeometry.IsStroke(draft))
        {
            // Shift keeps the marker straight (spec 02 §2.2).
            if (draft.Kind == AnnotationKind.Marker && constrain)
                Draft = draft with { Points = [draft.Points[0], AnnotationGeometry.Constrain(draft.Kind, draft.Points[0], point)] };
            else if (draft.Points[^1] != point) Draft = draft with { Points = [.. draft.Points, point] };
            return;
        }
        // The last point follows the pointer; for a polyline the points before it are settled.
        var from = draft.Points[^2];
        if (constrain) point = AnnotationGeometry.Constrain(draft.Kind, from, point);
        Draft = draft with { Points = [.. draft.Points.Take(draft.Points.Count - 1), point] };
    }

    /// <summary>
    /// The button was released. A line or arrow tool clicked without dragging starts a polyline
    /// (spec 02 §2.2): the draft stays, and every further click adds a point. Returns true in
    /// that case, false when the shape is finished.
    /// </summary>
    public bool EndDraftDrag()
    {
        if (Draft is not { } draft) return false;
        if (_polyline) return true;
        if (draft.Kind is AnnotationKind.Line or AnnotationKind.Arrow && AnnotationGeometry.IsNegligible(draft))
        {
            _polyline = true;
            Draft = draft with { Points = [draft.Points[0], draft.Points[0]] };
            return true;
        }
        CommitDraft();
        return false;
    }

    /// <summary>A click while a polyline is being laid out: the point under the pointer is settled.</summary>
    public void AddPolylinePoint(PointI p, bool constrain)
    {
        if (!_polyline || Draft is not { } draft) return;
        UpdateDraft(p, constrain);
        draft = Draft!;
        if (draft.Points[^1] != draft.Points[^2] || draft.Points.Count == 2) Draft = draft with { Points = [.. draft.Points, draft.Points[^1]] };
    }

    /// <summary>Ends the polyline being laid out. Returns false if there was none.</summary>
    public bool FinishPolyline()
    {
        if (!_polyline || Draft is not { } draft) return false;
        _polyline = false;
        // The last point was only following the pointer.
        var settled = new List<PointF2>();
        foreach (var p in draft.Points.Take(draft.Points.Count - 1))
            if (settled.Count == 0 || settled[^1] != p) settled.Add(p);
        Draft = null;
        if (settled.Count >= 2) Document.Add(draft with { Points = settled });
        return true;
    }

    /// <summary>Adds the finished shape to the document and leaves it picked up. An accidental click is dropped.</summary>
    public void CommitDraft()
    {
        if (Draft is not { } draft) return;
        Draft = null;
        _polyline = false;
        if (AnnotationGeometry.IsNegligible(draft)) return;
        var added = Document.Add(draft);
        // A new shape stays selected so it can be adjusted right away (spec 02 §2.5).
        if (AnnotationGeometry.CanSelect(added) && !AnnotationGeometry.HasForms(added.Kind)) SelectedId = added.Id;
    }

    public void CancelDraft()
    {
        Draft = null;
        _polyline = false;
    }

    /// <summary>Finishes whatever is half done: a polyline, a drag.</summary>
    public void FinishPending()
    {
        if (!FinishPolyline()) CommitDraft();
        EndEdit();
    }

    /// <summary>Places the next step number with its centre at p (spec 02 §2.7).</summary>
    public void PlaceNumber(PointI p)
    {
        var style = Style;
        var added = Document.Add(new Annotation
        {
            Id = 0,
            Kind = AnnotationKind.Number,
            Points = [new PointF2(p.X, p.Y)],
            Color = style.Color,
            Opacity = style.Opacity,
            StrokeWidth = StrokePx(ScaleAt(p)),
            Text = AnnotationGeometry.NextNumber(Document.Items).ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        SelectedId = added.Id;
    }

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
            else if (old.Text != text) Document.Replace(old with { Text = text });
            SelectedId = empty ? null : id;
            return;
        }
        if (empty) return;
        var added = Document.Add(new Annotation
        {
            Id = 0,
            Kind = AnnotationKind.Text,
            Points = [new PointF2(topLeft.X, topLeft.Y)],
            Color = Style.Color,
            Opacity = Style.Opacity,
            Text = text,
            FontSize = fontPx,
            Bold = Style.Bold,
            Italic = Style.Italic,
            Outline = Style.Outline,
            FontName = Style.FontName,
        });
        SelectedId = added.Id;
    }

    /// <summary>The text annotation at p goes back into the edit box. Returns it, or null if there is none there.</summary>
    public Annotation? BeginRetype(PointI p)
    {
        float tolerance = GripDip * ScaleAt(p);
        for (int i = Document.Items.Count - 1; i >= 0; i--)
        {
            var a = Document.Items[i];
            if (a.Kind != AnnotationKind.Text || !AnnotationGeometry.HitTest(a, new PointF2(p.X, p.Y), tolerance, TextSize(a))) continue;
            EndEdit();
            _retyping = a.Id;
            SelectedId = null;
            return a;
        }
        return null;
    }

    // ---- Picking an annotation up again (spec 02 §2.5) ----

    public int? SelectedId { get; private set; }

    /// <summary>The annotation picked up, as it is right now.</summary>
    public Annotation? Selected => SelectedId is { } id ? Preview ?? Document.Find(id) : null;

    /// <summary>The annotation being dragged, before the drag is part of the document.</summary>
    public Annotation? Preview { get; private set; }

    public bool IsDragging => _grip != AnnotationGrip.None;

    public static (float Width, float Height) TextSize(Annotation a) =>
        a.Kind == AnnotationKind.Text ? AnnotationRenderer.MeasureText(a) : default;

    /// <summary>
    /// What a press at p would take hold of: a handle or the body of the annotation picked up,
    /// or the body of another annotation made with the selected tool. Null when nothing.
    /// </summary>
    /// <param name="any">Ctrl is held: any annotation counts, whatever made it, strokes and polylines too (spec 02 §2.2).</param>
    public (Annotation Annotation, AnnotationGrip Grip)? GripAt(PointI p, bool any = false)
    {
        if (Draft is not null || (Tool is null && !any)) return null;
        var tool = Tool;
        float tolerance = GripDip * ScaleAt(p);
        var point = new PointF2(p.X, p.Y);
        if (Selected is { } selected && AnnotationGeometry.GripAt(selected, point, tolerance, TextSize(selected)) is var grip && grip != AnnotationGrip.None)
            return (selected, grip);
        for (int i = Document.Items.Count - 1; i >= 0; i--)
        {
            var a = Document.Items[i];
            if ((any || (a.Kind == tool && AnnotationGeometry.CanSelect(a) && !AnnotationGeometry.HasForms(a.Kind))) && AnnotationGeometry.HitTest(a, point, tolerance, TextSize(a)))
                return (a, AnnotationGrip.Body);
        }
        return null;
    }

    /// <summary>Starts dragging whatever is at p. Returns false, changing nothing, if there is nothing there.</summary>
    public bool BeginEdit(PointI p, bool any = false)
    {
        if (GripAt(p, any) is not { } hit) return false;
        SelectedId = hit.Annotation.Id;
        _grip = hit.Grip;
        _gripFrom = p;
        _gripOriginal = hit.Annotation;
        Preview = null;
        return true;
    }

    public void DragEdit(PointI p, bool constrain)
    {
        if (_gripOriginal is not { } original) return;
        Preview = AnnotationGeometry.Drag(original, _grip, p.X - _gripFrom.X, p.Y - _gripFrom.Y, constrain);
    }

    /// <summary>The drag is over: what it changed becomes one step that undo takes back.</summary>
    public void EndEdit()
    {
        if (Preview is { } moved && _gripOriginal is { } original && !moved.Points.SequenceEqual(original.Points)) Document.Replace(moved);
        CancelEdit();
    }

    public void CancelEdit()
    {
        Preview = null;
        _gripOriginal = null;
        _grip = AnnotationGrip.None;
    }

    public void Deselect()
    {
        CancelEdit();
        SelectedId = null;
    }

    public bool DeleteSelected()
    {
        if (SelectedId is not { } id) return false;
        Deselect();
        return Document.Remove(id);
    }

    /// <summary>The arrow keys move the annotation picked up (spec 02 §2.2). Returns false if there is none.</summary>
    public bool NudgeSelected(int dx, int dy)
    {
        if (Selected is not { } a || IsDragging) return false;
        Document.Replace(AnnotationGeometry.Drag(a, AnnotationGrip.Body, dx, dy));
        return true;
    }

    public void Undo()
    {
        FinishPending();
        Document.Undo();
        if (SelectedId is { } id && Document.Find(id) is null) SelectedId = null;
    }

    public void Redo()
    {
        FinishPending();
        Document.Redo();
        if (SelectedId is { } id && Document.Find(id) is null) SelectedId = null;
    }

    public void ClearAll()
    {
        CancelDraft();
        Deselect();
        _retyping = null;
        Document.ClearAll();
    }

    // ---- Pictures ----

    /// <summary>
    /// The copy of the whole frozen frame that an annotation reveals: pixelated, blurred, or
    /// untouched for the eraser. Made the first time such an annotation is drawn and shared by
    /// the screen and the final image so both show the same.
    /// </summary>
    public byte[] Source(SourceKey key, Frame frame)
    {
        int at = _sources.FindIndex(s => s.Key == key);
        if (at >= 0) return _sources[at].Pixels;
        byte[] pixels = frame.CopyOpaque(frame.Bounds);
        if (key.Kind == AnnotationKind.Blur) pixels = ImageOps.Blur(pixels, frame.Width, frame.Height, Math.Max(1, key.Strength / 2));
        else if (key.Kind == AnnotationKind.Mosaic) pixels = ImageOps.Pixelate(pixels, frame.Width, frame.Height, Math.Max(2, key.Strength));
        if (_sources.Count >= MaxSources) _sources.RemoveAt(0);
        _sources.Add((key, pixels));
        return pixels;
    }

    /// <summary>The selected part of the frame with the annotations drawn into it, as top-down opaque BGRA.</summary>
    public unsafe byte[] Compose(Frame frame, RectI selection, float scale)
    {
        using var canvas = Frame.Create(selection);
        PInvoke.BitBlt(canvas.DC, 0, 0, selection.Width, selection.Height, frame.DC,
            selection.Left - frame.Bounds.Left, selection.Top - frame.Bounds.Top, ROP_CODE.SRCCOPY);

        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
            dpiX = 96,
            dpiY = 96,
        };
        ID2D1DCRenderTarget* target;
        Graphics.D2D->CreateDCRenderTarget(&props, &target);
        try
        {
            var area = new RECT { right = selection.Width, bottom = selection.Height };
            target->BindDC(canvas.DC, &area);
            target->BeginDraw();
            using (var renderer = new AnnotationRenderer((ID2D1RenderTarget*)target) { Origin = new PointI(selection.Left, selection.Top) })
            {
                foreach (var key in NeededSources()) renderer.SetSource(key, Source(key, frame), frame.Bounds, selection);
                renderer.Draw(Document.Items, selection);
            }
            var hr = target->EndDraw();
            if (hr.Failed) Log.Warn($"Drawing annotations into the image failed 0x{hr.Value:X8}");
        }
        finally
        {
            target->Release();
        }
        PInvoke.GdiFlush();
        return canvas.CopyOpaque(selection);
    }
}

/// <summary>Which reworked copy of the picture an annotation shows: mosaic and blur by strength in pixels, the eraser the untouched one.</summary>
internal readonly record struct SourceKey(AnnotationKind Kind, int Strength)
{
    public static SourceKey? Of(Annotation a) => a.Kind switch
    {
        AnnotationKind.Mosaic or AnnotationKind.Blur => new SourceKey(a.Kind, Math.Max(2, (int)MathF.Round(a.Strength))),
        AnnotationKind.Eraser => new SourceKey(AnnotationKind.Eraser, 0),
        _ => null,
    };
}
