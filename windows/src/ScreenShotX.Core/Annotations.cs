namespace ScreenShotX.Core;

public readonly record struct PointF2(float X, float Y);

/// <summary>The annotation tools of spec 02 §2.2 that exist so far.</summary>
public enum AnnotationKind
{
    Rectangle,
    Ellipse,
    Line,
    Arrow,
    Pen,
    Mosaic,
    Text,
    /// <summary>A wide, see-through freehand stroke.</summary>
    Marker,
    /// <summary>A rectangle that shows the picture blurred.</summary>
    Blur,
}

/// <summary>
/// One annotation. Every annotation is an addressable object with its own id, so later editing
/// does not have to go through undo and redo (spec 02 §2.7).
///
/// Coordinates are physical pixels in the space of whatever is being annotated: the virtual
/// screen during a capture, the image for a pin.
/// Points: two opposite corners for Rectangle, Ellipse, Mosaic and Blur; start and end for Line and
/// Arrow; the whole stroke for Pen and Marker; the top-left corner for Text.
/// </summary>
public sealed record Annotation
{
    public required int Id { get; init; }
    public required AnnotationKind Kind { get; init; }
    public required IReadOnlyList<PointF2> Points { get; init; }

    /// <summary>Colour as 0xRRGGBB.</summary>
    public uint Color { get; init; }
    public float Opacity { get; init; } = 1f;
    public float StrokeWidth { get; init; } = 1f;
    public string? Text { get; init; }
    public float FontSize { get; init; }

    /// <summary>Axis-aligned box through the first two points, with left ≤ right and top ≤ bottom.</summary>
    public (float Left, float Top, float Right, float Bottom) Box()
    {
        var a = Points[0];
        var b = Points.Count > 1 ? Points[1] : a;
        return (MathF.Min(a.X, b.X), MathF.Min(a.Y, b.Y), MathF.Max(a.X, b.X), MathF.Max(a.Y, b.Y));
    }
}

/// <summary>The annotations on one image, with undo and redo (spec 02 §2.5).</summary>
public sealed class AnnotationDocument
{
    private readonly Stack<IReadOnlyList<Annotation>> _undo = new();
    private readonly Stack<IReadOnlyList<Annotation>> _redo = new();
    private List<Annotation> _items = new();
    private int _nextId = 1;

    public IReadOnlyList<Annotation> Items => _items;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    /// <summary>Adds an annotation; the id of the one passed in is replaced with a fresh one.</summary>
    public Annotation Add(Annotation annotation)
    {
        Remember();
        var added = annotation with { Id = _nextId++ };
        _items.Add(added);
        return added;
    }

    /// <summary>Replaces the annotation with the same id. Counts as one undoable step.</summary>
    public bool Replace(Annotation annotation)
    {
        int index = _items.FindIndex(a => a.Id == annotation.Id);
        if (index < 0) return false;
        Remember();
        _items[index] = annotation;
        return true;
    }

    public bool Remove(int id)
    {
        int index = _items.FindIndex(a => a.Id == id);
        if (index < 0) return false;
        Remember();
        _items.RemoveAt(index);
        return true;
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        _redo.Push(_items);
        _items = new List<Annotation>(_undo.Pop());
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        _undo.Push(_items);
        _items = new List<Annotation>(_redo.Pop());
        return true;
    }

    /// <summary>Removes everything. This cannot be undone (spec 02 §2.5).</summary>
    public void ClearAll()
    {
        _items = new List<Annotation>();
        _undo.Clear();
        _redo.Clear();
    }

    private void Remember()
    {
        _undo.Push(_items.ToArray());
        _redo.Clear();
    }
}

public static class AnnotationGeometry
{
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

            case AnnotationKind.Line or AnnotationKind.Arrow:
                float length = MathF.Sqrt(dx * dx + dy * dy);
                if (length == 0) return end;
                // Snap the direction to the nearest multiple of 45°.
                float angle = MathF.Round(MathF.Atan2(dy, dx) / (MathF.PI / 4)) * (MathF.PI / 4);
                return new PointF2(start.X + MathF.Cos(angle) * length, start.Y + MathF.Sin(angle) * length);

            default:
                return end;
        }
    }
}
