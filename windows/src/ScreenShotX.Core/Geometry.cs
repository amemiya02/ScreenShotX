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

    public static RectI FromEdges(int left, int top, int right, int bottom)
    {
        long w = (long)right - left, h = (long)bottom - top;
        return new(left, top, (int)Math.Clamp(w, int.MinValue, int.MaxValue), (int)Math.Clamp(h, int.MinValue, int.MaxValue));
    }

    public bool Contains(PointI p) =>
        !IsEmpty && p.X >= X && (long)p.X < (long)X + Width && p.Y >= Y && (long)p.Y < (long)Y + Height;

    public RectI Offset(int dx, int dy) => new(X + dx, Y + dy, Width, Height);

    public RectI Intersect(RectI other)
    {
        if (IsEmpty || other.IsEmpty) return default;
        long l = Math.Max((long)X, other.X), t = Math.Max((long)Y, other.Y);
        long r = Math.Min((long)X + Width, (long)other.X + other.Width);
        long b = Math.Min((long)Y + Height, (long)other.Y + other.Height);
        long w = r - l, h = b - t;
        return w > 0 && h > 0 && w <= int.MaxValue && h <= int.MaxValue ? new((int)l, (int)t, (int)w, (int)h) : default;
    }

    public static RectI Union(RectI a, RectI b)
    {
        if (a.IsEmpty) return b;
        if (b.IsEmpty) return a;
        long l = Math.Min((long)a.X, b.X), t = Math.Min((long)a.Y, b.Y);
        long r = Math.Max((long)a.X + a.Width, (long)b.X + b.Width);
        long bt = Math.Max((long)a.Y + a.Height, (long)b.Y + b.Height);
        return new((int)l, (int)t, (int)Math.Clamp(r - l, 0, int.MaxValue), (int)Math.Clamp(bt - t, 0, int.MaxValue));
    }
}
