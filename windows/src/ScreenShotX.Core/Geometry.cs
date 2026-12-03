namespace ScreenShotX.Core;

/// <summary>A point in physical pixels. Coordinates are in virtual screen space: the origin is the primary monitor's top-left corner, so secondary monitors can have negative coordinates.</summary>
public readonly record struct PointI(int X, int Y);

/// <summary>A rectangle in physical pixels; the right and bottom edges are exclusive.</summary>
public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    public int Left => X;
    public int Top => Y;
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public static RectI FromEdges(int left, int top, int right, int bottom) =>
        new(left, top, right - left, bottom - top);

    public bool Contains(PointI p) => p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;

    public RectI Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);

    public RectI Intersect(RectI other)
    {
        int l = Math.Max(Left, other.Left), t = Math.Max(Top, other.Top);
        int r = Math.Min(Right, other.Right), b = Math.Min(Bottom, other.Bottom);
        return r > l && b > t ? FromEdges(l, t, r, b) : default;
    }

    public static RectI Union(RectI a, RectI b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        return FromEdges(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top),
            Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
    }
}
