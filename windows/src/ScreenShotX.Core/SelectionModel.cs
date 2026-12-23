namespace ScreenShotX.Core;

public enum HitZone
{
    None,
    Inside,
    Left,
    Top,
    Right,
    Bottom,
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

public enum DragKind
{
    None,
    Create,
    Move,
    Resize,
}

/// <summary>
/// State of the capture selection (spec 01 §1.4). Pure geometry; knows nothing about windows or drawing.
/// All coordinates are physical pixels on the virtual screen.
/// </summary>
public sealed class SelectionModel
{
    private PointI _anchor;
    private RectI _origin;
    private HitZone _zone;
    // Where the pointer was at the last step of the drag, inside Bounds.
    private PointI _last;
    // The selection when the drag began.
    private RectI? _before;
    private bool _moved;
    private double? _ratio;

    public SelectionModel(RectI bounds)
    {
        if (bounds.IsEmpty) throw new ArgumentException("bounds must not be empty", nameof(bounds));
        Bounds = bounds;
    }

    /// <summary>Bounding rectangle of all screens; the selection never extends beyond it.</summary>
    public RectI Bounds { get; }

    public RectI? Selection { get; private set; }

    public DragKind Drag { get; private set; }

    public bool HasSelection => Selection is not null;

    /// <summary>
    /// Width divided by height that the selection keeps while it is drawn or resized (spec 01
    /// §1.4, fixed aspect ratio); null when it is free. Setting the selection directly, or moving
    /// it, is not affected. Non-finite or non-positive values are ignored (treated as free).
    /// </summary>
    public double? Ratio
    {
        get => _ratio;
        set => _ratio = value is { } q && double.IsFinite(q) && q > 0 ? q : null;
    }

    /// <summary>Sets the selection directly (preset region, full screen, etc.); anything outside Bounds is clipped off.</summary>
    public void Select(RectI rect)
    {
        Drag = DragKind.None;
        var clipped = rect.Intersect(Bounds);
        Selection = clipped.IsEmpty ? null : clipped;
    }

    public void Clear()
    {
        Drag = DragKind.None;
        Selection = null;
    }

    /// <summary>
    /// Determines which part of the selection a point falls on. tolerance is the grab radius for edges
    /// and corners (in pixels), supplied by the caller according to the screen's scale factor.
    /// </summary>
    public HitZone HitTest(PointI p, int tolerance)
    {
        if (Selection is not { } s) return HitZone.None;
        tolerance = Math.Max(1, tolerance);

        // For a very small selection, shrink the inward grab range so the middle always keeps a draggable area.
        int inward = Math.Min(tolerance, Math.Min(s.Width, s.Height) / 4);

        if (p.X < s.Left - tolerance || p.X >= s.Right + tolerance ||
            p.Y < s.Top - tolerance || p.Y >= s.Bottom + tolerance)
            return HitZone.None;

        bool left = p.X < s.Left + inward;
        bool right = p.X >= s.Right - inward;
        bool top = p.Y < s.Top + inward;
        bool bottom = p.Y >= s.Bottom - inward;

        if (top && left) return HitZone.TopLeft;
        if (top && right) return HitZone.TopRight;
        if (bottom && left) return HitZone.BottomLeft;
        if (bottom && right) return HitZone.BottomRight;
        if (left) return HitZone.Left;
        if (right) return HitZone.Right;
        if (top) return HitZone.Top;
        if (bottom) return HitZone.Bottom;
        return HitZone.Inside;
    }

    /// <summary>
    /// Left button pressed. With no selection, starts dragging out a new one; with a selection, starts
    /// a move or resize depending on the part that was hit.
    /// With a selection and the point outside it, does nothing and returns false.
    /// </summary>
    public bool BeginDrag(PointI p, int tolerance)
    {
        p = ClampPoint(p);
        var zone = HitTest(p, tolerance);
        if (Selection is not null && zone == HitZone.None) return false;

        _anchor = _last = p;
        _zone = zone;
        _before = Selection;
        _origin = Selection ?? default;
        _moved = false;
        Drag = zone switch { HitZone.None => DragKind.Create, HitZone.Inside => DragKind.Move, _ => DragKind.Resize };
        return true;
    }

    private static int RoundSide(double value, int max) =>
        double.IsFinite(value) ? (int)Math.Clamp(Math.Round(value), 1, max) : max;

    /// <param name="p">Where the pointer is now.</param>
    /// <param name="moveWhole">
    /// Space is held (spec 01 §1.4): while a selection is being drawn or resized, the pointer
    /// carries the whole selection along instead of changing its size. Without it the drag goes
    /// on from where the selection now is.
    /// </param>
    /// <param name="constrain">Shift is held: a selection being drawn is a square, one being moved keeps to a row or a column (spec 01 §1.4).</param>
    public void DragTo(PointI p, bool moveWhole = false, bool constrain = false)
    {
        // A press that has not moved changes nothing: an edge would jump to the pointer that took it.
        _moved |= ClampPoint(p) != _anchor;
        if (!_moved) return;
        double? ratio = constrain && Drag == DragKind.Create ? 1 : Ratio;
        if (moveWhole && Drag is DragKind.Create or DragKind.Resize && Selection is { } current)
        {
            var to = ClampPoint(p);
            int mx = Math.Clamp(to.X - _last.X, Bounds.Left - current.Left, Bounds.Right - current.Right);
            int my = Math.Clamp(to.Y - _last.Y, Bounds.Top - current.Top, Bounds.Bottom - current.Bottom);
            _anchor = new PointI(_anchor.X + mx, _anchor.Y + my);
            _origin = _origin.Offset(mx, my);
            _last = to;
            Selection = current.Offset(mx, my);
            return;
        }
        if (Drag != DragKind.Move) _last = ClampPoint(p);

        switch (Drag)
        {
            case DragKind.Create:
                p = ClampPoint(p);
                Selection = ratio is { } q ? Constrained(_anchor, p, q) : Span(_anchor, p);
                break;

            case DragKind.Move:
                int dx = Math.Clamp(p.X - _anchor.X, Bounds.Left - _origin.Left, Bounds.Right - _origin.Right);
                int dy = Math.Clamp(p.Y - _anchor.Y, Bounds.Top - _origin.Top, Bounds.Bottom - _origin.Bottom);
                bool across = Math.Abs((long)p.X - _anchor.X) >= Math.Abs((long)p.Y - _anchor.Y);
                Selection = _origin.Offset(constrain && !across ? 0 : dx, constrain && across ? 0 : dy);
                break;

            case DragKind.Resize:
                Selection = Resize(ClampPoint(p), ratio);
                break;
        }
    }

    public void EndDrag() => Drag = DragKind.None;

    /// <summary>Gives the drag up: the selection is what it was before.</summary>
    public void CancelDrag()
    {
        if (Drag != DragKind.None) Selection = _before;
        Drag = DragKind.None;
    }

    /// <summary>
    /// The detected window or element under the pointer, offered as a tentative selection
    /// while there is no real one (spec 01 §1.5). Shown highlighted; adopted by a click or Space.
    /// </summary>
    public RectI? Hover { get; private set; }

    /// <summary>What the UI should present as the selection: the real one, else the tentative one.</summary>
    public RectI? Shown => Selection ?? Hover;

    public void SetHover(RectI? rect)
    {
        if (Selection is not null || Drag != DragKind.None || rect is not { } r)
        {
            Hover = null;
            return;
        }
        var clipped = r.Intersect(Bounds);
        Hover = clipped.IsEmpty ? null : clipped;
    }

    /// <summary>Turns the tentative selection into the real one. Returns false if there is nothing to adopt.</summary>
    public bool AdoptHover()
    {
        if (Selection is not null || Drag != DragKind.None || Hover is not { } h) return false;
        Selection = h;
        Hover = null;
        return true;
    }

    /// <summary>Moves the whole selection, stopping at the edge of the screens (spec 01 §1.4, arrow keys).</summary>
    public void Nudge(int dx, int dy)
    {
        if (Selection is not { } s || Drag != DragKind.None) return;
        dx = Math.Clamp(dx, Bounds.Left - s.Left, Bounds.Right - s.Right);
        dy = Math.Clamp(dy, Bounds.Top - s.Top, Bounds.Bottom - s.Bottom);
        Selection = s.Offset(dx, dy);
    }

    /// <summary>
    /// Moves one edge: a positive delta grows the selection outwards, a negative one shrinks it.
    /// The selection never gets smaller than one pixel and never leaves the screens.
    /// </summary>
    public void MoveEdge(HitZone edge, int delta)
    {
        if (Selection is not { } s || Drag != DragKind.None) return;
        long l = s.Left, t = s.Top, r = s.Right, b = s.Bottom;
        switch (edge)
        {
            case HitZone.Left: l = Math.Clamp(l - delta, Bounds.Left, r - 1); break;
            case HitZone.Right: r = Math.Clamp(r + delta, l + 1, Bounds.Right); break;
            case HitZone.Top: t = Math.Clamp(t - delta, Bounds.Top, b - 1); break;
            case HitZone.Bottom: b = Math.Clamp(b + delta, t + 1, Bounds.Bottom); break;
            default: return;
        }
        if (Ratio is { } q)
        {
            // The other side follows from the top-left corner; a step that would leave the screens is not taken.
            if (edge is HitZone.Left or HitZone.Right)
            {
                double nextH = (r - l) / q;
                if (!double.IsFinite(nextH) || t + Math.Max(1, Math.Round(nextH)) > Bounds.Bottom) return;
                b = t + Math.Max(1, (long)Math.Round(nextH));
            }
            else
            {
                double nextW = (b - t) * q;
                if (!double.IsFinite(nextW) || l + Math.Max(1, Math.Round(nextW)) > Bounds.Right) return;
                r = l + Math.Max(1, (long)Math.Round(nextW));
            }
        }
        Selection = RectI.FromEdges((int)l, (int)t, (int)r, (int)b);
    }

    /// <summary>
    /// The rectangle with the given proportions that has one corner on the pixel
    /// <paramref name="corner"/> and reaches at least as far as <paramref name="p"/>, as far as
    /// the screens allow.
    /// </summary>
    private RectI Constrained(PointI corner, PointI p, double ratio)
    {
        int dirX = p.X >= corner.X ? 1 : -1, dirY = p.Y >= corner.Y ? 1 : -1;
        int roomX = dirX > 0 ? Bounds.Right - corner.X : corner.X - Bounds.Left + 1;
        int roomY = dirY > 0 ? Bounds.Bottom - corner.Y : corner.Y - Bounds.Top + 1;
        double fromY = (Math.Abs((long)p.Y - corner.Y) + 1) * ratio;
        int w = (int)Math.Min(roomX, Math.Max(Math.Abs((long)p.X - corner.X) + 1, double.IsFinite(fromY) ? Math.Round(fromY) : roomX));
        w = Math.Max(1, w);
        int h = RoundSide(w / ratio, roomY);
        if (h >= roomY && w / ratio > roomY)
        {
            h = roomY;
            w = RoundSide(h * ratio, roomX);
        }
        var (l, r) = Along(corner.X, dirX, w);
        var (t, b) = Along(corner.Y, dirY, h);
        return RectI.FromEdges(l, t, r, b);
    }

    /// <summary>The half-open interval of the given length that starts on a pixel and runs in a direction.</summary>
    private static (int Start, int End) Along(int from, int direction, int length) =>
        direction > 0 ? (from, from + length) : (from - length + 1, from + 1);

    private RectI Resize(PointI p, double? ratio)
    {
        int l = _origin.Left, t = _origin.Top, r = _origin.Right, b = _origin.Bottom;

        if (ratio is { } q)
        {
            switch (_zone)
            {
                // A corner: the opposite corner stays where it is.
                case HitZone.TopLeft: return Constrained(new PointI(r - 1, b - 1), p, q);
                case HitZone.TopRight: return Constrained(new PointI(l, b - 1), p, q);
                case HitZone.BottomLeft: return Constrained(new PointI(r - 1, t), p, q);
                case HitZone.BottomRight: return Constrained(new PointI(l, t), p, q);
                // An edge: the other side follows, growing from the top or the left.
                case HitZone.Left or HitZone.Right:
                {
                    int fixedX = _zone == HitZone.Left ? r - 1 : l, dir = p.X >= fixedX ? 1 : -1;
                    int room = dir > 0 ? Bounds.Right - fixedX : fixedX - Bounds.Left + 1;
                    int maxH = Bounds.Bottom - t;
                    int w = Math.Min(Math.Abs(p.X - fixedX) + 1, room);
                    int h = RoundSide(w / q, maxH);
                    if (w / q > maxH)
                    {
                        h = maxH;
                        w = RoundSide(h * q, room);
                    }
                    var (left, right) = Along(fixedX, dir, w);
                    return RectI.FromEdges(left, t, right, t + h);
                }
                case HitZone.Top or HitZone.Bottom:
                {
                    int fixedY = _zone == HitZone.Top ? b - 1 : t, dir = p.Y >= fixedY ? 1 : -1;
                    int room = dir > 0 ? Bounds.Bottom - fixedY : fixedY - Bounds.Top + 1;
                    int maxW = Bounds.Right - l;
                    int h = Math.Min(Math.Abs(p.Y - fixedY) + 1, room);
                    int w = RoundSide(h * q, maxW);
                    if (h * q > maxW)
                    {
                        w = maxW;
                        h = RoundSide(w / q, room);
                    }
                    var (top, bottom) = Along(fixedY, dir, h);
                    return RectI.FromEdges(l, top, l + w, bottom);
                }
            }
        }

        // The dragged edge follows the pixel under the pointer; when the pointer crosses the opposite edge
        // the selection flips instead of getting a negative size.
        switch (_zone)
        {
            case HitZone.Left or HitZone.TopLeft or HitZone.BottomLeft:
                (l, r) = SpanAxis(_origin.Right - 1, p.X);
                break;
            case HitZone.Right or HitZone.TopRight or HitZone.BottomRight:
                (l, r) = SpanAxis(_origin.Left, p.X);
                break;
        }

        switch (_zone)
        {
            case HitZone.Top or HitZone.TopLeft or HitZone.TopRight:
                (t, b) = SpanAxis(_origin.Bottom - 1, p.Y);
                break;
            case HitZone.Bottom or HitZone.BottomLeft or HitZone.BottomRight:
                (t, b) = SpanAxis(_origin.Top, p.Y);
                break;
        }

        return RectI.FromEdges(l, t, r, b);
    }

    /// <summary>Converts the closed interval between two pixels into half-open (inclusive start, exclusive end) edges.</summary>
    private static (int Start, int End) SpanAxis(int a, int b) => (Math.Min(a, b), Math.Max(a, b) + 1);

    private static RectI Span(PointI a, PointI b)
    {
        var (l, r) = SpanAxis(a.X, b.X);
        var (t, bt) = SpanAxis(a.Y, b.Y);
        return RectI.FromEdges(l, t, r, bt);
    }

    private PointI ClampPoint(PointI p) => new(
        Math.Clamp(p.X, Bounds.Left, Bounds.Right - 1),
        Math.Clamp(p.Y, Bounds.Top, Bounds.Bottom - 1));
}
