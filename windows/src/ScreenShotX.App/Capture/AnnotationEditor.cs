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
    public const float MosaicBlockDip = 10f;
    public const float BlurRadiusDip = 6f;
    public const float CornerRadiusDip = 10f;
    /// <summary>How near the pointer must be to an annotation or one of its handles to take it.</summary>
    public const float GripDip = 5f;

    private static bool _stylesDirty;
    private static string? _stylesFile;

    private byte[]? _mosaic, _blur, _original;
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

    /// <summary>The size shown on the toolbar, in logical units: the font size for text, else the stroke width.</summary>
    public float StrokeDip => Tool == AnnotationKind.Text ? Style.FontSize : Style.LineWidth;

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

    /// <summary>Whether an annotation is around that needs a reworked copy of the picture.</summary>
    public bool Needs(AnnotationKind kind) => Visible.Any(a => a.Kind == kind);

    /// <summary>The frame changed: the reworked copies are of the old picture.</summary>
    public void ForgetSources() => _mosaic = _blur = _original = null;

    // ---- Toolbar ----

    public int SwatchCount => Tool is { } tool && AnnotationGeometry.UsesColor(tool) ? Palette.Length : 0;

    /// <summary>The cells after the swatches in the toolbar's second row, for the selected tool.</summary>
    public IReadOnlyList<ToolOption> Options => Tool switch
    {
        AnnotationKind.Rectangle => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.LineStyle, ToolOption.Filled, ToolOption.Rounded],
        AnnotationKind.Ellipse => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.LineStyle, ToolOption.Filled],
        AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Pen => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp, ToolOption.LineStyle],
        AnnotationKind.Marker or AnnotationKind.Text or AnnotationKind.Number => [ToolOption.MoreColors, ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp],
        AnnotationKind.Eraser => [ToolOption.SizeDown, ToolOption.SizeValue, ToolOption.SizeUp],
        _ => [],
    };

    public ToolbarLayout Layout(RectI selection, MonitorInfo monitor)
    {
        float s = monitor.Scale;
        return ToolbarLayout.Compute(selection, monitor.Bounds, Buttons.Length, SwatchCount,
            OverlayStyle.Px(ButtonDip, s), OverlayStyle.Px(PaddingDip, s), OverlayStyle.Px(GapDip, s), Options.Count);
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
        Document.Replace(tool == AnnotationKind.Text ? a with { FontSize = FontPx(scale) } : a with { StrokeWidth = StrokePx(scale) });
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
            Points = AnnotationGeometry.IsFreehand(tool) ? [start] : [start, start],
            Color = style.Color,
            Opacity = style.Opacity,
            StrokeWidth = StrokePx(scale),
            Line = style.Line,
            Filled = style.Filled && tool is AnnotationKind.Rectangle or AnnotationKind.Ellipse,
            CornerRadius = tool == AnnotationKind.Rectangle ? style.CornerRadius * scale : 0,
            // What the fixed block size and radius come to (spec 02 §2.7); kept for the record.
            Strength = tool == AnnotationKind.Blur ? 2 * OverlayStyle.Px(BlurRadiusDip, scale) : tool == AnnotationKind.Mosaic ? OverlayStyle.Px(MosaicBlockDip, scale) : style.Strength,
            FontSize = style.FontSize,
        };
    }

    public void UpdateDraft(PointI p, bool constrain)
    {
        if (Draft is not { } draft) return;
        var point = new PointF2(p.X, p.Y);
        if (AnnotationGeometry.IsFreehand(draft.Kind))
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
        if (AnnotationGeometry.CanSelect(added)) SelectedId = added.Id;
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
        a.Kind == AnnotationKind.Text ? AnnotationRenderer.MeasureText(a.Text, a.FontSize) : default;

    /// <summary>
    /// What a press at p would take hold of: a handle or the body of the annotation picked up,
    /// or the body of another annotation made with the selected tool. Null when nothing.
    /// </summary>
    public (Annotation Annotation, AnnotationGrip Grip)? GripAt(PointI p)
    {
        if (Tool is not { } tool || Draft is not null) return null;
        float tolerance = GripDip * ScaleAt(p);
        var point = new PointF2(p.X, p.Y);
        if (Selected is { } selected && AnnotationGeometry.GripAt(selected, point, tolerance, TextSize(selected)) is var grip && grip != AnnotationGrip.None)
            return (selected, grip);
        for (int i = Document.Items.Count - 1; i >= 0; i--)
        {
            var a = Document.Items[i];
            if (a.Kind == tool && AnnotationGeometry.CanSelect(a) && AnnotationGeometry.HitTest(a, point, tolerance, TextSize(a)))
                return (a, AnnotationGrip.Body);
        }
        return null;
    }

    /// <summary>Starts dragging whatever is at p. Returns false, changing nothing, if there is nothing there.</summary>
    public bool BeginEdit(PointI p)
    {
        if (GripAt(p) is not { } hit) return false;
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
    /// The copy of the whole frozen frame that a kind of annotation reveals: pixelated, blurred,
    /// or untouched for the eraser. Made the first time such an annotation is drawn and shared
    /// by the screen and the final image so both show the same.
    /// </summary>
    public byte[] Source(AnnotationKind kind, Frame frame, float scale) => kind switch
    {
        AnnotationKind.Blur => _blur ??= ImageOps.Blur(frame.CopyOpaque(frame.Bounds), frame.Width, frame.Height, OverlayStyle.Px(BlurRadiusDip, scale)),
        AnnotationKind.Eraser => _original ??= frame.CopyOpaque(frame.Bounds),
        _ => _mosaic ??= ImageOps.Pixelate(frame.CopyOpaque(frame.Bounds), frame.Width, frame.Height, OverlayStyle.Px(MosaicBlockDip, scale)),
    };

    public static readonly AnnotationKind[] SourceKinds = [AnnotationKind.Mosaic, AnnotationKind.Blur, AnnotationKind.Eraser];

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
                foreach (var kind in SourceKinds)
                    if (Needs(kind)) renderer.SetSource(kind, Source(kind, frame, scale), frame.Bounds, selection);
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
