using System.Collections.Immutable;
using System.Globalization;

namespace ScreenShotX.Core;

public readonly record struct PointF2(float X, float Y);

/// <summary>The annotation tools of spec 02 §2.2 that exist so far.</summary>
public enum AnnotationKind
{
    Rectangle,
    Ellipse,
    /// <summary>A straight line, or a polyline when it has more than two points.</summary>
    Line,
    /// <summary>Like <see cref="Line"/>, with a head at the last point.</summary>
    Arrow,
    Pen,
    Mosaic,
    Text,
    /// <summary>A wide, see-through freehand stroke.</summary>
    Marker,
    /// <summary>A rectangle that shows the picture blurred.</summary>
    Blur,
    /// <summary>A freehand stroke that shows the unannotated picture again.</summary>
    Eraser,
    /// <summary>A step number: a filled circle with a number in it.</summary>
    Number,
}

/// <summary>How an outline or stroke is drawn (spec 02 §2.2).</summary>
public enum LineStyle
{
    Solid,
    Dashed,
    Dotted,
}

/// <summary>
/// Which of its two shapes an annotation has (spec 02 §2.2: brush and rectangle modes). Marker
/// and eraser are strokes unless told otherwise, mosaic and blur are rectangles.
/// </summary>
public enum AnnotationForm
{
    /// <summary>The tool's usual shape.</summary>
    Auto,
    /// <summary>A freehand stroke: the points are the stroke.</summary>
    Stroke,
    /// <summary>A rectangle: the points are two opposite corners.</summary>
    Box,
}

/// <summary>
/// One annotation. Every annotation is an addressable object with its own id, so later editing
/// does not have to go through undo and redo (spec 02 §2.7).
///
/// Coordinates are physical pixels in the space of whatever is being annotated: the virtual
/// screen during a capture, the image for a pin.
/// Points: two opposite corners for Rectangle, Ellipse, Mosaic and Blur; the vertices for Line
/// and Arrow; the whole stroke for Pen, Marker and Eraser; the top-left corner for Text; the
/// centre for Number. <see cref="Form"/> swaps the two shapes for Marker, Eraser, Mosaic and Blur.
/// </summary>
public sealed record Annotation
{
    /// <summary>Addresses the annotation inside its document; assigned by the document.</summary>
    public required int Id { get; init; }
    public required AnnotationKind Kind { get; init; }
    public required IReadOnlyList<PointF2> Points { get; init; }

    /// <summary>Colour as 0xRRGGBB.</summary>
    public uint Color { get; init; }
    public float Opacity { get; init; } = 1f;
    public float StrokeWidth { get; init; } = 1f;
    /// <summary>The text of a Text annotation; the number of a Number annotation, as text.</summary>
    public string? Text { get; init; }
    public float FontSize { get; init; }
    public LineStyle Line { get; init; }
    /// <summary>Rectangle and Ellipse: painted solid instead of outlined.</summary>
    public bool Filled { get; init; }
    /// <summary>Rectangle: radius of the rounded corners; 0 for square corners.</summary>
    public float CornerRadius { get; init; }
    /// <summary>The side of a Mosaic block, or twice the radius of a Blur, in pixels.</summary>
    public float Strength { get; init; }
    /// <summary>Marker, Eraser, Mosaic, Blur: stroke or rectangle, when it is not the tool's usual shape.</summary>
    public AnnotationForm Form { get; init; }
    /// <summary>Text only.</summary>
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    /// <summary>Text: drawn with a contrasting outline around the letters.</summary>
    public bool Outline { get; init; }
    /// <summary>Text: the font family; null or empty for the standard one.</summary>
    public string? FontName { get; init; }

    /// <summary>The id the annotation has in stored data (spec 02 §2.8): an upper-case UUID.</summary>
    public string Uuid { get; init; } = Guid.NewGuid().ToString("D").ToUpperInvariant();

    /// <summary>Axis-aligned box through the first two points, with left ≤ right and top ≤ bottom.</summary>
    public (float Left, float Top, float Right, float Bottom) Box()
    {
        if (Points.Count == 0) return default;
        var a = Points[0];
        var b = Points.Count > 1 ? Points[1] : a;
        return (MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y));
    }
}

/// <summary>The parts of a style that can be changed one by one on an annotation picked up again (spec 02 §2.7).</summary>
public enum StylePart
{
    Color,
    Opacity,
    LineWidth,
    FontSize,
    Strength,
    LineStyle,
    Filled,
    Rounded,
    /// <summary>Bold, italic, outline and the font.</summary>
    Text,
}

/// <summary>A document at one moment. It never changes, so it can be kept and put back.</summary>
public sealed record AnnotationState(IReadOnlyList<Annotation> Items, ImmutableStack<IReadOnlyList<Annotation>> Undo, ImmutableStack<IReadOnlyList<Annotation>> Redo)
{
    public static readonly AnnotationState Empty = new([], [], []);

    /// <summary>The annotation changed last and how, when more changes of that kind belong to the same undo step.</summary>
    public (int Id, string Change)? Last { get; init; }
}

/// <summary>The annotations on one image, with undo and redo (spec 02 §2.5).</summary>
public sealed class AnnotationDocument
{
    private int _nextId = 1;

    public AnnotationState State { get; set; } = AnnotationState.Empty;

    public IReadOnlyList<Annotation> Items => State.Items;
    public bool CanUndo => !State.Undo.IsEmpty;
    public bool CanRedo => !State.Redo.IsEmpty;

    /// <summary>Adds an annotation; the id of the one passed in is replaced with a fresh one.</summary>
    public Annotation Add(Annotation annotation)
    {
        var added = annotation with { Id = _nextId++ };
        Change([.. Items, added]);
        return added;
    }

    /// <summary>
    /// Replaces the annotation with the same id. Counts as one undoable step, or as none when
    /// nothing is different. Changes of the same annotation that follow each other and have the
    /// same <paramref name="change"/> are one step together.
    /// </summary>
    public bool Replace(Annotation annotation, string? change = null)
    {
        if (Find(annotation.Id) is not { } old || Same(old, annotation)) return false;
        Change([.. Items.Select(a => a == old ? annotation : a)], change is null ? null : (annotation.Id, change));
        return true;
    }

    public bool Remove(int id)
    {
        if (Find(id) is null) return false;
        Change([.. Items.Where(a => a.Id != id)]);
        return true;
    }

    public Annotation? Find(int id) => Items.FirstOrDefault(a => a.Id == id);

    /// <summary>
    /// Starts over with stored annotations (a replayed capture, spec 01 §1.8). Each gets a fresh
    /// id; there is nothing to undo afterwards.
    /// </summary>
    public void Load(IEnumerable<Annotation> annotations) =>
        State = AnnotationState.Empty with { Items = [.. annotations.Select(a => a with { Id = _nextId++ })] };

    public bool Undo()
    {
        if (!CanUndo) return false;
        State = new AnnotationState(State.Undo.Peek(), State.Undo.Pop(), State.Redo.Push(Items));
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo) return false;
        State = new AnnotationState(State.Redo.Peek(), State.Undo.Push(Items), State.Redo.Pop());
        return true;
    }

    /// <summary>Removes everything. This cannot be undone (spec 02 §2.5).</summary>
    public void ClearAll() => State = AnnotationState.Empty;

    private void Change(IReadOnlyList<Annotation> items, (int Id, string Change)? change = null) =>
        State = new AnnotationState(items, change is not null && change == State.Last ? State.Undo : State.Undo.Push(Items), []) { Last = change };

    private static bool Same(Annotation a, Annotation b) => a.Points.SequenceEqual(b.Points) && a with { Points = b.Points } == b;
}

/// <summary>What of a selected annotation the pointer is on (spec 02 §2.5, re-editing).</summary>
public enum AnnotationGrip
{
    None,
    /// <summary>The shape itself: dragging moves it.</summary>
    Body,
    /// <summary>First and last point of a line or arrow.</summary>
    Start,
    End,
    TopLeft,
    Top,
    TopRight,
    Right,
    BottomRight,
    Bottom,
    BottomLeft,
    Left,
}

public static class AnnotationGeometry
{
    public static bool IsFreehand(AnnotationKind kind) => kind is AnnotationKind.Pen or AnnotationKind.Marker or AnnotationKind.Eraser;

    public static bool IsBox(AnnotationKind kind) =>
        kind is AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Mosaic or AnnotationKind.Blur;

    /// <summary>Tools that come as a brush and as a rectangle (spec 02 §2.2).</summary>
    public static bool HasForms(AnnotationKind kind) =>
        kind is AnnotationKind.Marker or AnnotationKind.Eraser or AnnotationKind.Mosaic or AnnotationKind.Blur;

    /// <summary>Whether a tool with this form draws a freehand stroke (its points are the stroke).</summary>
    public static bool IsStroke(AnnotationKind kind, AnnotationForm form) => HasForms(kind)
        ? form == AnnotationForm.Stroke || (form == AnnotationForm.Auto && IsFreehand(kind))
        : IsFreehand(kind);

    public static bool IsStroke(Annotation a) => IsStroke(a.Kind, a.Form);

    /// <summary>Whether the annotation is a box through two opposite corners.</summary>
    public static bool IsBoxShape(Annotation a) => HasForms(a.Kind) ? !IsStroke(a) : IsBox(a.Kind);

    /// <summary>The form to store: Auto when it is the tool's usual one, so plain annotations stay plain.</summary>
    public static AnnotationForm Normalize(AnnotationKind kind, AnnotationForm form) =>
        !HasForms(kind) || form == AnnotationForm.Auto || IsStroke(kind, form) == IsFreehand(kind) ? AnnotationForm.Auto : form;

    /// <summary>Tools that paint with a colour; the others rework the pixels below.</summary>
    public static bool UsesColor(AnnotationKind kind) => kind is not (AnnotationKind.Mosaic or AnnotationKind.Blur or AnnotationKind.Eraser);

    /// <summary>The other shape of a pair; Tab switches between the two (spec 02 §2.2).</summary>
    public static AnnotationKind? Sibling(AnnotationKind kind) => kind switch
    {
        AnnotationKind.Rectangle => AnnotationKind.Ellipse,
        AnnotationKind.Ellipse => AnnotationKind.Rectangle,
        AnnotationKind.Line => AnnotationKind.Arrow,
        AnnotationKind.Arrow => AnnotationKind.Line,
        AnnotationKind.Mosaic => AnnotationKind.Blur,
        AnnotationKind.Blur => AnnotationKind.Mosaic,
        _ => null,
    };

    /// <summary>
    /// Applies the Shift constraint of spec 02 §2.2 to the point being dragged: a square for
    /// rectangles, ellipses and mosaic areas; horizontal, vertical or 45° for lines and arrows.
    /// </summary>
    public static PointF2 Constrain(AnnotationKind kind, PointF2 start, PointF2 end)
    {
        float dx = end.X - start.X, dy = end.Y - start.Y;
        switch (kind)
        {
            case AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Mosaic or AnnotationKind.Blur:
                float side = MathF.Max(MathF.Abs(dx), MathF.Abs(dy));
                return new PointF2(start.X + MathF.CopySign(side, dx), start.Y + MathF.CopySign(side, dy));

            case AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Marker:
                float length = MathF.Sqrt(dx * dx + dy * dy);
                if (length == 0) return end;
                // Snap the direction to the nearest multiple of 45°.
                float angle = MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 4)) * (MathF.PI / 4);
                return new PointF2(start.X + MathF.Cos(angle) * length, start.Y + MathF.Sin(angle) * length);

            default:
                return end;
        }
    }

    /// <summary>Radius of a step number's circle for a stroke width (the same rule on both platforms).</summary>
    public static float BadgeRadius(float strokeWidth) => MathF.Max(9f, strokeWidth * 3f + 3f);

    /// <summary>The number the next step number gets: one more than the highest so far (spec 02 §2.7).</summary>
    public static int NextNumber(IEnumerable<Annotation> annotations)
    {
        int highest = 0;
        foreach (var a in annotations)
            if (a.Kind == AnnotationKind.Number && int.TryParse(a.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > highest) highest = n;
        return highest < int.MaxValue ? highest + 1 : int.MaxValue;
    }

    /// <summary>
    /// Whether a freshly drawn shape is too small to keep: an accidental click (spec 02 §2.2).
    /// A long thin box is deliberate; only one that is tiny both ways is an accident.
    /// </summary>
    public static bool IsNegligible(Annotation a)
    {
        if (a.Points.Count == 0) return true;
        switch (a.Kind)
        {
            case AnnotationKind.Text:
                return string.IsNullOrWhiteSpace(a.Text);
            case AnnotationKind.Number:
                return string.IsNullOrEmpty(a.Text);
            case AnnotationKind.Line or AnnotationKind.Arrow:
                if (a.Points.Count < 2) return true;
                float length = 0;
                for (int i = 1; i < a.Points.Count; i++) length += Distance(a.Points[i - 1], a.Points[i]);
                return length < 2;
            case AnnotationKind.Pen:
                // A click without movement leaves a dot.
                return false;
            default:
                if (IsStroke(a)) return false;
                if (a.Points.Count < 2) return true;
                var (l, t, r, b) = a.Box();
                return r - l < 2 && b - t < 2;
        }
    }

    /// <summary>
    /// Whether an annotation can be picked up again after it is drawn. Strokes and polylines
    /// cannot: that is too easy to do by accident (spec 02 §2.2).
    /// </summary>
    public static bool CanSelect(Annotation a) => a.Kind switch
    {
        AnnotationKind.Rectangle or AnnotationKind.Ellipse or AnnotationKind.Text or AnnotationKind.Number => true,
        AnnotationKind.Line or AnnotationKind.Arrow => a.Points.Count == 2,
        _ => false,
    };

    /// <summary>The box around an annotation. textSize is the measured size of a Text annotation.</summary>
    public static (float Left, float Top, float Right, float Bottom) Bounds(Annotation a, (float Width, float Height) textSize = default)
    {
        if (a.Points.Count == 0) return default;
        var p = a.Points[0];
        switch (a.Kind)
        {
            case AnnotationKind.Text:
                return (p.X, p.Y, p.X + textSize.Width, p.Y + textSize.Height);
            case AnnotationKind.Number:
                float radius = BadgeRadius(a.StrokeWidth);
                return (p.X - radius, p.Y - radius, p.X + radius, p.Y + radius);
            default:
                float l = p.X, t = p.Y, r = p.X, b = p.Y;
                foreach (var q in a.Points)
                {
                    l = MathF.Min(l, q.X); t = MathF.Min(t, q.Y);
                    r = MathF.Max(r, q.X); b = MathF.Max(b, q.Y);
                }
                return (l, t, r, b);
        }
    }

    /// <summary>Whether a point is on the visible part of an annotation, give or take tolerance.</summary>
    public static bool HitTest(Annotation a, PointF2 p, float tolerance, (float Width, float Height) textSize = default)
    {
        if (a.Points.Count == 0) return false;
        float reach = tolerance + a.StrokeWidth / 2;
        switch (a.Kind)
        {
            case AnnotationKind.Number:
            {
                float r = BadgeRadius(a.StrokeWidth) + tolerance;
                return DistanceSquared(a.Points[0], p) <= r * r;
            }
            case AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Pen:
            case AnnotationKind.Marker or AnnotationKind.Eraser or AnnotationKind.Mosaic or AnnotationKind.Blur when IsStroke(a):
            {
                float reachSq = reach * reach;
                if (a.Points.Count == 1) return DistanceSquared(a.Points[0], p) <= reachSq;
                for (int i = 1; i < a.Points.Count; i++)
                    if (DistanceToSegmentSquared(p, a.Points[i - 1], a.Points[i]) <= reachSq) return true;
                return false;
            }
            default:
            {
                var (l, t, r, b) = Bounds(a, textSize);
                if (a.Kind == AnnotationKind.Rectangle)
                {
                    if (p.X < l - reach || p.X > r + reach || p.Y < t - reach || p.Y > b + reach) return false;
                    return a.Filled || !(p.X > l + reach && p.X < r - reach && p.Y > t + reach && p.Y < b - reach);
                }
                if (a.Kind == AnnotationKind.Ellipse)
                {
                    float cx = (l + r) / 2, cy = (t + b) / 2, rx = (r - l) / 2, ry = (b - t) / 2;
                    if (!InEllipse(p, cx, cy, rx + reach, ry + reach)) return false;
                    return a.Filled || rx <= reach || ry <= reach || !InEllipse(p, cx, cy, rx - reach, ry - reach);
                }
                return p.X >= l - tolerance && p.X <= r + tolerance && p.Y >= t - tolerance && p.Y <= b + tolerance;
            }
        }
    }

    /// <summary>Where the handles of a selected annotation are. Text, numbers, strokes and polylines have none: they only move.</summary>
    public static IReadOnlyList<(AnnotationGrip Grip, PointF2 At)> Grips(Annotation a)
    {
        switch (a.Kind)
        {
            case AnnotationKind.Line or AnnotationKind.Arrow when a.Points.Count == 2:
                return [(AnnotationGrip.Start, a.Points[0]), (AnnotationGrip.End, a.Points[1])];
            case not (AnnotationKind.Line or AnnotationKind.Arrow) when IsBoxShape(a) && a.Points.Count >= 2:
                var (l, t, r, b) = a.Box();
                float mx = (l + r) / 2, my = (t + b) / 2;
                return
                [
                    (AnnotationGrip.TopLeft, new PointF2(l, t)), (AnnotationGrip.Top, new PointF2(mx, t)), (AnnotationGrip.TopRight, new PointF2(r, t)),
                    (AnnotationGrip.Right, new PointF2(r, my)), (AnnotationGrip.BottomRight, new PointF2(r, b)), (AnnotationGrip.Bottom, new PointF2(mx, b)),
                    (AnnotationGrip.BottomLeft, new PointF2(l, b)), (AnnotationGrip.Left, new PointF2(l, my)),
                ];
            default:
                return [];
        }
    }

    /// <summary>What of an annotation is at p: one of its handles, its body, or nothing.</summary>
    public static AnnotationGrip GripAt(Annotation a, PointF2 p, float tolerance, (float Width, float Height) textSize = default)
    {
        foreach (var (grip, at) in Grips(a))
            if (MathF.Abs(p.X - at.X) <= tolerance && MathF.Abs(p.Y - at.Y) <= tolerance) return grip;
        return HitTest(a, p, tolerance, textSize) ? AnnotationGrip.Body : AnnotationGrip.None;
    }

    /// <summary>
    /// The annotation after its grip has been dragged by (dx, dy) from where it was. constrain is
    /// the Shift key: an end point of a line then keeps to multiples of 45°.
    /// </summary>
    public static Annotation Drag(Annotation original, AnnotationGrip grip, float dx, float dy, bool constrain = false)
    {
        switch (grip)
        {
            case AnnotationGrip.None:
                return original;
            case AnnotationGrip.Body:
                return original with { Points = [.. original.Points.Select(q => new PointF2(q.X + dx, q.Y + dy))] };
            case AnnotationGrip.Start or AnnotationGrip.End:
            {
                if (original.Points.Count != 2) return original;
                int moved = grip == AnnotationGrip.Start ? 0 : 1;
                var fixedPoint = original.Points[1 - moved];
                var to = new PointF2(original.Points[moved].X + dx, original.Points[moved].Y + dy);
                if (constrain) to = Constrain(AnnotationKind.Line, fixedPoint, to);
                return original with { Points = moved == 0 ? [to, fixedPoint] : [fixedPoint, to] };
            }
            default:
            {
                if (original.Points.Count == 0) return original;
                var (l, t, r, b) = original.Box();
                if (grip is AnnotationGrip.TopLeft or AnnotationGrip.Left or AnnotationGrip.BottomLeft) l += dx;
                if (grip is AnnotationGrip.TopRight or AnnotationGrip.Right or AnnotationGrip.BottomRight) r += dx;
                if (grip is AnnotationGrip.TopLeft or AnnotationGrip.Top or AnnotationGrip.TopRight) t += dy;
                if (grip is AnnotationGrip.BottomLeft or AnnotationGrip.Bottom or AnnotationGrip.BottomRight) b += dy;
                return original with { Points = [new PointF2(l, t), new PointF2(r, b)] };
            }
        }
    }

    /// <summary>
    /// The annotation with one part of a style, or as it is when its kind has no such part: a
    /// text has no line width, a mosaic no colour.
    /// </summary>
    /// <param name="scale">Scale factor of the screen the annotation is on; sizes in a style are in logical units.</param>
    public static Annotation Restyled(Annotation a, StylePart part, ToolStyle style, float scale)
    {
        bool outline = a.Kind is AnnotationKind.Rectangle or AnnotationKind.Ellipse;
        bool line = outline || a.Kind is AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Pen;
        return part switch
        {
            StylePart.Color when UsesColor(a.Kind) => a with { Color = style.Color },
            StylePart.Opacity when UsesColor(a.Kind) => a with { Opacity = style.Opacity },
            StylePart.LineWidth when line || IsStroke(a) || a.Kind == AnnotationKind.Number => a with { StrokeWidth = style.LinePx(scale) },
            StylePart.FontSize when a.Kind == AnnotationKind.Text => a with { FontSize = style.FontPx(scale) },
            StylePart.Strength when a.Kind is AnnotationKind.Mosaic or AnnotationKind.Blur => a with { Strength = style.StrengthPx(scale) },
            StylePart.LineStyle when line => a with { Line = style.Line },
            StylePart.Filled when outline => a with { Filled = style.Filled },
            StylePart.Rounded when a.Kind == AnnotationKind.Rectangle => a with { CornerRadius = style.CornerRadius * scale },
            StylePart.Text when a.Kind == AnnotationKind.Text => a with { Bold = style.Bold, Italic = style.Italic, Outline = style.Outline, FontName = style.FontName },
            _ => a,
        };
    }

    /// <summary>
    /// The annotation made larger or smaller about its middle (spec 02 §2.2, Shift + wheel): the
    /// points move away from or towards the middle of their bounds; a text changes its font size
    /// and a step number its circle instead. Nothing gets smaller than a couple of pixels.
    /// </summary>
    public static Annotation Scale(Annotation a, float factor)
    {
        if (a.Points.Count == 0 || !float.IsFinite(factor) || factor <= 0 || factor == 1f) return a;
        switch (a.Kind)
        {
            case AnnotationKind.Text:
                return a with { FontSize = Math.Clamp(MathF.Round(a.FontSize * factor), 6f, 400f) };
            case AnnotationKind.Number:
                return a with { StrokeWidth = Math.Clamp(a.StrokeWidth * factor, 1f, 60f) };
        }
        var (l, t, r, b) = Bounds(a);
        if (factor < 1f && MathF.Max(r - l, b - t) * factor < 4f) return a;
        float cx = (l + r) / 2, cy = (t + b) / 2;
        return a with { Points = [.. a.Points.Select(q => new PointF2(cx + (q.X - cx) * factor, cy + (q.Y - cy) * factor))] };
    }

    private static bool InEllipse(PointF2 p, float cx, float cy, float rx, float ry)
    {
        if (rx <= 0 || ry <= 0) return false;
        float x = (p.X - cx) / rx, y = (p.Y - cy) / ry;
        return x * x + y * y <= 1f;
    }

    private static float DistanceSquared(PointF2 a, PointF2 b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    private static float Distance(PointF2 a, PointF2 b) => MathF.Sqrt(DistanceSquared(a, b));

    private static float DistanceToSegmentSquared(PointF2 p, PointF2 a, PointF2 b)
    {
        float dx = b.X - a.X, dy = b.Y - a.Y;
        float lengthSquared = dx * dx + dy * dy;
        if (lengthSquared == 0) return DistanceSquared(p, a);
        float t = Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / lengthSquared, 0f, 1f);
        return DistanceSquared(p, new PointF2(a.X + dx * t, a.Y + dy * t));
    }
}
