using System.Buffers;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ScreenShotX.Core;

/// <summary>
/// Whole-image transforms on top-down 32-bit pixel buffers (4 bytes per pixel, any channel order).
/// Each returns a new buffer and leaves the input untouched.
/// </summary>
public static unsafe class ImageOps
{
    /// <summary>Rotates 90° clockwise. The result is height × width.</summary>
    public static byte[] RotateClockwise(ReadOnlySpan<byte> src, int width, int height) =>
        TransformD4(src, width, height, turns: 1, flipH: false);

    /// <summary>Rotates 90° counter-clockwise. The result is height × width.</summary>
    public static byte[] RotateCounterClockwise(ReadOnlySpan<byte> src, int width, int height) =>
        TransformD4(src, width, height, turns: 3, flipH: false);

    /// <summary>Mirrors left to right.</summary>
    public static byte[] FlipHorizontal(ReadOnlySpan<byte> src, int width, int height) =>
        TransformD4(src, width, height, turns: 0, flipH: true);

    /// <summary>Mirrors top to bottom.</summary>
    public static byte[] FlipVertical(ReadOnlySpan<byte> src, int width, int height) =>
        TransformD4(src, width, height, turns: 2, flipH: true);

    /// <summary>
    /// Applies a pin's stored orientation (spec 03 §3.10): turns the image clockwise by quarter
    /// turns first, then mirrors what results. Width and height are updated.
    /// </summary>
    public static byte[] Orient(byte[] src, ref int width, ref int height, int quarterTurns, bool flipHorizontally, bool flipVertically)
    {
        int turns = ((quarterTurns + (flipVertically ? 2 : 0)) % 4 + 4) % 4;
        bool flipH = flipHorizontally ^ flipVertically;
        if (turns == 0 && !flipH) return src;
        byte[] result = TransformD4(src, width, height, turns, flipH);
        if ((turns & 1) != 0) (width, height) = (height, width);
        return result;
    }

    // Single-pass cache-tiled D4 dihedral transform (8 symmetries, 0 intermediate allocations).
    // Applies clockwise `turns` (0..3) first, then horizontal mirror if `flipH` is true.
    private static byte[] TransformD4(ReadOnlySpan<byte> src, int width, int height, int turns, bool flipH)
    {
        if (width <= 0 || height <= 0 || (long)width * height * 4 > src.Length)
            return src.ToArray();
        var dst = new byte[src.Length];
        if (turns == 0 && !flipH)
        {
            src.CopyTo(dst);
            return dst;
        }

        // Fast row-copy path for vertical flip (turns == 2, flipH == true).
        if (turns == 2 && flipH)
        {
            int rowBytes = width * 4;
            for (int y = 0; y < height; y++)
                src.Slice(y * rowBytes, rowBytes).CopyTo(dst.AsSpan((height - 1 - y) * rowBytes, rowBytes));
            return dst;
        }

        fixed (byte* sBase = src)
        fixed (byte* dBase = dst)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            bool transpose = (turns & 1) != 0;
            const int Tile = 32;
            int tilesY = (height + Tile - 1) / Tile;

            void ProcessTileRow(int ty)
            {
                uint* s = (uint*)sp, d = (uint*)dp;
                int y0 = ty * Tile, y1 = Math.Min(y0 + Tile, height);
                if (!transpose)
                {
                    // turns == 0 && flipH: mirror X; turns == 2 && !flipH: 180° rotation.
                    bool flipY = turns == 2;
                    for (int y = y0; y < y1; y++)
                    {
                        uint* sr = s + (long)y * width;
                        uint* dr = d + (long)(flipY ? height - 1 - y : y) * width;
                        for (int x = 0; x < width; x++)
                            dr[width - 1 - x] = sr[x];
                    }
                    return;
                }

                // Transposed cases (turns 1 or 3, with optional post-mirror in X):
                // dst dimensions are (dstW = height, dstH = width).
                // turns=1, flipH=0 (CW 90):     dx = height - 1 - y, dy = x
                // turns=1, flipH=1 (CW + flH):  dx = y,              dy = x
                // turns=3, flipH=0 (CCW 90):    dx = y,              dy = width - 1 - x
                // turns=3, flipH=1 (CCW + flH): dx = height - 1 - y, dy = width - 1 - x
                bool invertDx = (turns == 1) ^ flipH;
                bool invertDy = turns == 3;
                for (int x0 = 0; x0 < width; x0 += Tile)
                {
                    int x1 = Math.Min(x0 + Tile, width);
                    for (int y = y0; y < y1; y++)
                    {
                        uint* sr = s + (long)y * width;
                        int dx = invertDx ? height - 1 - y : y;
                        for (int x = x0; x < x1; x++)
                        {
                            int dy = invertDy ? width - 1 - x : x;
                            d[(long)dy * height + dx] = sr[x];
                        }
                    }
                }
            }

            Rows.Run(tilesY, (long)width * Tile, (from, to) =>
            {
                for (int ty = from; ty < to; ty++) ProcessTileRow(ty);
            });
        }
        return dst;
    }

    /// <summary>The widest blur: beyond this the sums of a row no longer fit the 16-bit lanes, and the eye sees no difference.</summary>
    public const int MaxBlurRadius = 127;

    /// <summary>A whole picture blurred; see the other overload.</summary>
    public static byte[] Blur(ReadOnlySpan<byte> src, int width, int height, int radius) =>
        Blur(src, width, height, new RectI(0, 0, width, height), radius);

    /// <summary>
    /// Part of a BGRA picture, blurred: three box blurs in a row, which is close to a Gaussian blur
    /// and costs the same whatever the radius. Edges of the picture repeat the outermost pixel.
    /// The part is exactly what blurring the whole picture gives there, so a blurred area looks
    /// the same however it is cut out. Alpha comes out opaque.
    /// </summary>
    public static byte[] Blur(ReadOnlySpan<byte> src, int width, int height, RectI area, int radius)
    {
        area = area.Intersect(new RectI(0, 0, width, height));
        if (area.IsEmpty || (long)width * height * 4 > src.Length) return [];
        radius = Math.Clamp(radius, 0, MaxBlurRadius);

        // Three passes reach three radii far; nothing beyond that can change the result.
        int reach = radius * 3;
        var patch = RectI.FromEdges(Math.Max(0, area.Left - reach), Math.Max(0, area.Top - reach),
            Math.Min(width, area.Right + reach), Math.Min(height, area.Bottom + reach));
        // Rows are filled up to whole vectors, so the vertical pass has no odd pixels at the end.
        int stride = (patch.Width + 3 & ~3) * 4;
        int size = stride * patch.Height;
        byte[] a = ArrayPool<byte>.Shared.Rent(size), b = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            for (int y = 0; y < patch.Height; y++)
                src.Slice((int)(((long)(patch.Top + y) * width + patch.Left) * 4), patch.Width * 4).CopyTo(a.AsSpan(y * stride));
            if (radius > 0)
            {
                var mean = new Mean(radius);
                for (int pass = 0; pass < 3; pass++)
                {
                    BoxAcross(a, b, patch.Width, patch.Height, stride, radius, mean);
                    BoxDown(b, a, patch.Height, stride, radius, mean);
                }
            }
            var result = new byte[area.Width * area.Height * 4];
            for (int y = 0; y < area.Height; y++)
                a.AsSpan((area.Top - patch.Top + y) * stride + (area.Left - patch.Left) * 4, area.Width * 4).CopyTo(result.AsSpan(y * area.Width * 4));
            SetOpaque(result);
            return result;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(a);
            ArrayPool<byte>.Shared.Return(b);
        }
    }

    /// <summary>
    /// Divides eight sums at once by the odd width of the box, rounded. The product with a 17-bit
    /// reciprocal is exact for every width up to 255 and every sum such a box can have; the tests
    /// go through all of them.
    /// </summary>
    private readonly struct Mean
    {
        private readonly Vector128<ushort> _half, _reciprocal, _shift;

        public Mean(int radius)
        {
            int window = radius * 2 + 1, shift = BitOperations.Log2((uint)window);
            _half = Vector128.Create((ushort)(window / 2));
            _reciprocal = Vector128.Create((ushort)(((1L << (17 + shift)) + window - 1) / window - 65536));
            _shift = Vector128.CreateScalar((ushort)shift);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Vector128<ushort> Of(Vector128<ushort> sums)
        {
            var v = sums + _half;
            var t = Sse2.MultiplyHigh(v, _reciprocal);
            return Sse2.ShiftRightLogical(t + ((v - t) >>> 1), _shift);
        }
    }

    // Along the rows, two rows at a time: one pixel of each fills a vector.
    private static void BoxAcross(byte[] src, byte[] dst, int width, int height, int stride, int radius, Mean mean) =>
        Rows.Run((height + 1) / 2, width * 2L, (from, to) =>
        {
            fixed (byte* s = src)
            fixed (byte* d = dst)
            {
                for (int pair = from; pair < to; pair++)
                {
                    long first = (long)pair * 2 * stride, second = Math.Min(pair * 2 + 1, height - 1) * (long)stride;
                    byte* s0 = s + first, s1 = s + second, d0 = d + first, d1 = d + second;
                    var sums = Pixels(s0, s1, 0) * (ushort)(radius + 1);
                    for (int k = 1; k <= radius; k++) sums += Pixels(s0, s1, Math.Min(k, width - 1));
                    for (int x = 0; x < width; x++)
                    {
                        var packed = Sse2.PackUnsignedSaturate(mean.Of(sums).AsInt16(), default).AsUInt32();
                        ((uint*)d0)[x] = packed.ToScalar();
                        ((uint*)d1)[x] = packed.GetElement(1);
                        sums += Pixels(s0, s1, Math.Min(x + radius + 1, width - 1)) - Pixels(s0, s1, Math.Max(x - radius, 0));
                    }
                }
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static Vector128<ushort> Pixels(byte* row, byte* other, int x) =>
                Vector128.WidenLower(Vector128.Create(((uint*)row)[x], ((uint*)other)[x], 0, 0).AsByte());
        });

    // Down the columns, a strip of whole vectors at a time.
    private static void BoxDown(byte[] src, byte[] dst, int height, int stride, int radius, Mean mean) =>
        Rows.Run(stride / 16, height * 4L, (from, to) =>
        {
            int vectors = to - from;
            var rented = ArrayPool<ushort>.Shared.Rent(vectors * 16);
            fixed (byte* sBase = src)
            fixed (byte* dBase = dst)
            fixed (ushort* sums = rented)
            {
                byte* s = sBase + from * 16L, d = dBase + from * 16L;
                for (int i = 0; i < vectors * 16; i++) sums[i] = (ushort)(s[i] * (radius + 1));
                for (int k = 1; k <= radius; k++)
                {
                    byte* row = s + Math.Min(k, height - 1) * (long)stride;
                    for (int i = 0; i < vectors * 16; i += 16)
                    {
                        var (low, high) = Vector128.Widen(Vector128.Load(row + i));
                        (Vector128.Load(sums + i) + low).Store(sums + i);
                        (Vector128.Load(sums + i + 8) + high).Store(sums + i + 8);
                    }
                }
                for (int y = 0; y < height; y++)
                {
                    byte* to8 = d + (long)y * stride;
                    byte* entering = s + Math.Min(y + radius + 1, height - 1) * (long)stride;
                    byte* leaving = s + Math.Max(y - radius, 0) * (long)stride;
                    for (int i = 0; i < vectors * 16; i += 16)
                    {
                        var low = Vector128.Load(sums + i);
                        var high = Vector128.Load(sums + i + 8);
                        Sse2.PackUnsignedSaturate(mean.Of(low).AsInt16(), mean.Of(high).AsInt16()).Store(to8 + i);
                        var (enterLow, enterHigh) = Vector128.Widen(Vector128.Load(entering + i));
                        var (leaveLow, leaveHigh) = Vector128.Widen(Vector128.Load(leaving + i));
                        (low + enterLow - leaveLow).Store(sums + i);
                        (high + enterHigh - leaveHigh).Store(sums + i + 8);
                    }
                }
            }
            ArrayPool<ushort>.Shared.Return(rented);
        });

    /// <summary>A whole picture as a mosaic; see the other overload.</summary>
    public static byte[] Pixelate(ReadOnlySpan<byte> src, int width, int height, int block) =>
        Pixelate(src, width, height, new RectI(0, 0, width, height), block);

    /// <summary>
    /// Part of a BGRA picture as a mosaic: each block × block cell becomes its average colour.
    /// Cells are counted from the picture's corner, so the same pixel falls in the same cell
    /// whichever part is asked for. Alpha comes out opaque.
    /// </summary>
    public static byte[] Pixelate(ReadOnlySpan<byte> src, int width, int height, RectI area, int block)
    {
        area = area.Intersect(new RectI(0, 0, width, height));
        if (area.IsEmpty || (long)width * height * 4 > src.Length) return [];
        // A cell larger than the picture is the picture; this also keeps the sums below in range.
        block = Math.Clamp(block, 1, Math.Max(width, height));
        var result = new byte[area.Width * area.Height * 4];
        int firstRow = area.Top / block, rows = (area.Bottom - 1) / block - firstRow + 1;

        fixed (byte* sBase = src)
        fixed (byte* dBase = result)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            Rows.Run(rows, (long)area.Width * block, (from, to) =>
            {
                for (int row = firstRow + from; row < firstRow + to; row++)
                {
                    int top = row * block, bottom = (int)Math.Min((long)top + block, height);
                    for (int left = area.Left / block * block; left < area.Right; left += block)
                    {
                        int right = (int)Math.Min((long)left + block, width);
                        long blue = 0, green = 0, red = 0, count = (long)(right - left) * (bottom - top);
                        for (int y = top; y < bottom; y++)
                        {
                            byte* p = (byte*)sp + ((long)y * width + left) * 4, end = p + (right - left) * 4L;
                            for (; p < end; p += 4)
                            {
                                blue += p[0];
                                green += p[1];
                                red += p[2];
                            }
                        }
                        uint mean = 0xFF000000 | (uint)(red / count) << 16 | (uint)(green / count) << 8 | (uint)(blue / count);
                        int fromX = Math.Max(left, area.Left), toX = Math.Min(right, area.Right);
                        for (int y = Math.Max(top, area.Top); y < Math.Min(bottom, area.Bottom); y++)
                            new Span<uint>((uint*)dp + (long)(y - area.Top) * area.Width + fromX - area.Left, toX - fromX).Fill(mean);
                    }
                }
            });
        }
        return result;
    }

    /// <summary>Grey levels by perceived brightness. The first three bytes of a pixel are taken as blue, green, red; the fourth is kept.</summary>
    public static byte[] Grayscale(ReadOnlySpan<byte> bgra) => PerPixel(bgra, static (s, d, count) =>
    {
        int i = 0;
        var weights = Vector128.Create((short)114, 587, 299, 0, 114, 587, 299, 0);
        var alpha = Vector128.Create(0xFF000000u);
        // Each grey, a 16-bit value, to the three colour bytes of its pixel.
        var lowerFour = Vector128.Create(0, 0, 0, 0x80, 2, 2, 2, 0x80, 4, 4, 4, 0x80, 6, 6, 6, (byte)0x80);
        var upperFour = Vector128.Create(8, 8, 8, 0x80, 10, 10, 10, 0x80, 12, 12, 12, 0x80, 14, 14, 14, (byte)0x80);
        for (; i <= count - 8; i += 8)
        {
            var first = Vector128.Load(s + i);
            var second = Vector128.Load(s + i + 4);
            // The weighted sums, rounded and divided by 8, fit 16 bits; what is left is a division by 125.
            var sums = Sse41.PackUnsignedSaturate(Weigh(first, weights), Weigh(second, weights));
            var grey = Sse2.MultiplyHigh(sums, Vector128.Create((ushort)33555)) >>> 6;
            (Ssse3.Shuffle(grey.AsByte(), lowerFour).AsUInt32() | first & alpha).Store(d + i);
            (Ssse3.Shuffle(grey.AsByte(), upperFour).AsUInt32() | second & alpha).Store(d + i + 4);
        }
        for (; i < count; i++)
        {
            uint p = s[i];
            uint grey = ((p & 0xFF) * 114 + (p >> 8 & 0xFF) * 587 + (p >> 16 & 0xFF) * 299 + 500) / 1000;
            d[i] = p & 0xFF000000 | grey * 0x010101;
        }
    });

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> Weigh(Vector128<uint> pixels, Vector128<short> weights)
    {
        var (low, high) = Vector128.Widen(pixels.AsByte());
        var sums = Ssse3.HorizontalAdd(Sse2.MultiplyAddAdjacent(low.AsInt16(), weights), Sse2.MultiplyAddAdjacent(high.AsInt16(), weights));
        return sums + Vector128.Create(500) >>> 3;
    }

    /// <summary>Negative of the colours; the fourth byte is kept.</summary>
    public static byte[] Invert(ReadOnlySpan<byte> src) => PerPixel(src, static (s, d, count) =>
    {
        int i = 0;
        for (; i <= count - 4; i += 4) (Vector128.Load(s + i) ^ Vector128.Create(0x00FFFFFFu)).Store(d + i);
        for (; i < count; i++) d[i] = s[i] ^ 0x00FFFFFF;
    });

    /// <summary>A copy with every pixel opaque: what the screen gives has no alpha, and other programs would take that for transparent.</summary>
    public static byte[] Opaque(ReadOnlySpan<byte> src) => PerPixel(src, CopyOpaque);

    /// <summary>Copies pixels and makes them opaque. Source and target may be the same.</summary>
    public static void CopyOpaque(uint* source, uint* target, int count)
    {
        int i = 0;
        for (; i <= count - 4; i += 4) (Vector128.Load(source + i) | Vector128.Create(0xFF000000u)).Store(target + i);
        for (; i < count; i++) target[i] = source[i] | 0xFF000000;
    }

    private static void SetOpaque(byte[] bgra)
    {
        fixed (byte* p = bgra) CopyOpaque((uint*)p, (uint*)p, bgra.Length / 4);
    }

    internal delegate void PixelRun(uint* source, uint* target, int count);

    /// <summary>A new picture made from each pixel by itself. Bytes after the last whole pixel are copied.</summary>
    internal static byte[] PerPixel(ReadOnlySpan<byte> source, PixelRun run)
    {
        var result = GC.AllocateUninitializedArray<byte>(source.Length);
        int pixels = source.Length / 4;
        source[(pixels * 4)..].CopyTo(result.AsSpan(pixels * 4));
        fixed (byte* sBase = source)
        fixed (byte* dBase = result)
        {
            nint s = (nint)sBase, d = (nint)dBase;
            Rows.Run(pixels, 1, (from, to) => run((uint*)s + from, (uint*)d + from, to - from));
        }
        return result;
    }
}
