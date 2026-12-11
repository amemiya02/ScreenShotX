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
    private const int ParallelPixelThreshold = 65_536;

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

            if ((long)width * height >= ParallelPixelThreshold && tilesY > 1)
                Parallel.For(0, tilesY, ProcessTileRow);
            else
                for (int ty = 0; ty < tilesY; ty++) ProcessTileRow(ty);
        }
        return dst;
    }

    /// <summary>
    /// Blurs a BGRA image: three box blurs in a row, which is close to a Gaussian blur and costs
    /// the same whatever the radius. Edges repeat the outermost pixel. Alpha comes out opaque.
    /// </summary>
    public static byte[] Blur(ReadOnlySpan<byte> src, int width, int height, int radius)
    {
        var a = src.ToArray();
        if (radius <= 0 || width <= 0 || height <= 0 || (long)width * height * 4 > a.Length)
        {
            SetOpaqueAlpha(a);
            return a;
        }
        int needed = width * height * 4;
        byte[] b = ArrayPool<byte>.Shared.Rent(needed);
        try
        {
            for (int pass = 0; pass < 3; pass++)
            {
                BoxBlurHorizontal(a, b, width, height, radius);
                BoxBlurVertical(b, a, width, height, radius);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(b);
        }
        SetOpaqueAlpha(a);
        return a;
    }

    /// <summary>
    /// Blurs only <paramref name="area"/> of <paramref name="src"/>, producing pixels bit-identical
    /// to <see cref="Blur"/> restricted to <paramref name="area"/>. Returns a top-down BGRA buffer
    /// sized <c>area.Width × area.Height</c>.
    /// </summary>
    public static byte[] BlurRegion(ReadOnlySpan<byte> src, int width, int height, RectI area, int radius)
    {
        var clipped = area.Intersect(new RectI(0, 0, width, height));
        if (clipped.IsEmpty || (long)width * height * 4 > src.Length) return [];
        int r = Math.Max(0, radius);
        long pad = (long)r * 3;
        int px0 = (int)Math.Max(0, clipped.Left - pad);
        int py0 = (int)Math.Max(0, clipped.Top - pad);
        int px1 = (int)Math.Min(width, clipped.Right + pad);
        int py1 = (int)Math.Min(height, clipped.Bottom + pad);
        int pw = px1 - px0, ph = py1 - py0;

        byte[] patch = ArrayPool<byte>.Shared.Rent(pw * ph * 4);
        try
        {
            int rowBytes = pw * 4;
            for (int y = 0; y < ph; y++)
                src.Slice(((py0 + y) * width + px0) * 4, rowBytes).CopyTo(patch.AsSpan(y * rowBytes, rowBytes));

            byte[] blurred = Blur(patch.AsSpan(0, pw * ph * 4), pw, ph, r);
            if (pw == clipped.Width && ph == clipped.Height) return blurred;

            var output = new byte[clipped.Width * clipped.Height * 4];
            int ox = clipped.Left - px0, oy = clipped.Top - py0;
            int outRow = clipped.Width * 4;
            for (int y = 0; y < clipped.Height; y++)
                Buffer.BlockCopy(blurred, ((oy + y) * pw + ox) * 4, output, y * outRow, outRow);
            return output;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(patch);
        }
    }

    private static void BoxBlurHorizontal(byte[] src, byte[] dst, int width, int height, int radius)
    {
        long window = (long)radius * 2 + 1;
        long half = window / 2;
        bool use32 = window <= 32767;
        ulong recip32 = use32 ? ((1UL << 32) + (ulong)window - 1) / (ulong)window : 0;

        void ProcessRange(int y0, int y1)
        {
            fixed (byte* sBase = src)
            fixed (byte* dBase = dst)
            {
                int stride = width * 4;
                int midStart = Math.Min(radius + 1, width);
                int midEnd = Math.Max(midStart, width - 1 - radius);
                int lastOff = (width - 1) * 4;

                for (int y = y0; y < y1; y++)
                {
                    byte* sr = sBase + (long)y * stride;
                    byte* dr = dBase + (long)y * stride;

                    if (use32)
                    {
                        int r = radius;
                        int initEnd = Math.Min(r, width - 1);
                        int trailing = Math.Max(0, r - (width - 1));
                        int s0 = (r + 1) * sr[0] + trailing * sr[lastOff];
                        int s1 = (r + 1) * sr[1] + trailing * sr[lastOff + 1];
                        int s2 = (r + 1) * sr[2] + trailing * sr[lastOff + 2];
                        for (int k = 1; k <= initEnd; k++)
                        {
                            int o = k * 4;
                            s0 += sr[o]; s1 += sr[o + 1]; s2 += sr[o + 2];
                        }

                        int h = (int)half;
                        int x = 0;
                        for (; x < midStart; x++)
                        {
                            int o = x * 4;
                            dr[o] = (byte)(((ulong)(uint)(s0 + h) * recip32) >> 32);
                            dr[o + 1] = (byte)(((ulong)(uint)(s1 + h) * recip32) >> 32);
                            dr[o + 2] = (byte)(((ulong)(uint)(s2 + h) * recip32) >> 32);
                            int addO = Math.Min(x + r + 1, width - 1) * 4;
                            int subO = Math.Max(x - r, 0) * 4;
                            s0 += sr[addO] - sr[subO];
                            s1 += sr[addO + 1] - sr[subO + 1];
                            s2 += sr[addO + 2] - sr[subO + 2];
                        }
                        int addBase = (r + 1) * 4, subBase = r * 4;
                        for (; x < midEnd; x++)
                        {
                            int o = x * 4;
                            dr[o] = (byte)(((ulong)(uint)(s0 + h) * recip32) >> 32);
                            dr[o + 1] = (byte)(((ulong)(uint)(s1 + h) * recip32) >> 32);
                            dr[o + 2] = (byte)(((ulong)(uint)(s2 + h) * recip32) >> 32);
                            byte* a = sr + o + addBase;
                            byte* sb = sr + o - subBase;
                            s0 += a[0] - sb[0];
                            s1 += a[1] - sb[1];
                            s2 += a[2] - sb[2];
                        }
                        for (; x < width; x++)
                        {
                            int o = x * 4;
                            dr[o] = (byte)(((ulong)(uint)(s0 + h) * recip32) >> 32);
                            dr[o + 1] = (byte)(((ulong)(uint)(s1 + h) * recip32) >> 32);
                            dr[o + 2] = (byte)(((ulong)(uint)(s2 + h) * recip32) >> 32);
                            int addO = Math.Min(x + r + 1, width - 1) * 4;
                            int subO = Math.Max(x - r, 0) * 4;
                            s0 += sr[addO] - sr[subO];
                            s1 += sr[addO + 1] - sr[subO + 1];
                            s2 += sr[addO + 2] - sr[subO + 2];
                        }
                    }
                    else
                    {
                        int initEnd = Math.Min(radius, width - 1);
                        long trailing = Math.Max(0L, (long)radius - (width - 1));
                        long s0 = ((long)radius + 1) * sr[0] + trailing * sr[lastOff];
                        long s1 = ((long)radius + 1) * sr[1] + trailing * sr[lastOff + 1];
                        long s2 = ((long)radius + 1) * sr[2] + trailing * sr[lastOff + 2];
                        for (int k = 1; k <= initEnd; k++)
                        {
                            int o = k * 4;
                            s0 += sr[o]; s1 += sr[o + 1]; s2 += sr[o + 2];
                        }
                        for (int x = 0; x < width; x++)
                        {
                            int o = x * 4;
                            dr[o] = (byte)((s0 + half) / window);
                            dr[o + 1] = (byte)((s1 + half) / window);
                            dr[o + 2] = (byte)((s2 + half) / window);
                            int addO = (int)Math.Min((long)x + radius + 1, width - 1) * 4;
                            int subO = (int)Math.Max((long)x - radius, 0) * 4;
                            s0 += sr[addO] - sr[subO];
                            s1 += sr[addO + 1] - sr[subO + 1];
                            s2 += sr[addO + 2] - sr[subO + 2];
                        }
                    }
                }
            }
        }

        if ((long)width * height >= ParallelPixelThreshold && height >= 32)
        {
            int chunks = Math.Min(Environment.ProcessorCount * 2, height / 16);
            Parallel.For(0, chunks, c =>
            {
                int y0 = c * height / chunks, y1 = (c + 1) * height / chunks;
                ProcessRange(y0, y1);
            });
        }
        else
        {
            ProcessRange(0, height);
        }
    }

    private static void BoxBlurVertical(byte[] src, byte[] dst, int width, int height, int radius)
    {
        int stride = width * 4;
        long window = (long)radius * 2 + 1;
        long half = window / 2;

        // Exact 16-bit AVX2 Granlund-Montgomery division for all odd windows 3..255 (radius 1..127).
        if (Avx2.IsSupported && radius <= 127 && stride >= 16)
        {
            int w = (int)window;
            int shift = BitOperations.Log2((uint)w);
            // Proof: for every odd w in 3..255 and every 16-bit dividend v in 0..65535,
            // mult = ceil(2^(17+shift)/w) - 65536 fits in ushort and
            // (t + ((v - t) >> 1)) >> shift == v / w with t = MultiplyHigh(v, mult).
            ushort mult = (ushort)(((1UL << (17 + shift)) + (ulong)w - 1) / (ulong)w - 65536UL);
            Vector256<ushort> vHalf = Vector256.Create((ushort)(w / 2));
            Vector256<ushort> vMult = Vector256.Create(mult);
            Vector128<ushort> vShift = Vector128.Create((ushort)shift, 0, 0, 0, 0, 0, 0, 0);

            int strips = (long)width * height >= ParallelPixelThreshold
                ? Math.Min(Environment.ProcessorCount * 2, Math.Max(1, stride / 128))
                : 1;

            void ProcessStrip(int strip)
            {
                int c0 = ((strip * stride) / strips) & ~15;
                int c1 = strip == strips - 1 ? stride : (((strip + 1) * stride) / strips) & ~15;
                int len = c1 - c0;
                if (len <= 0) return;

                ushort[] sumsArr = ArrayPool<ushort>.Shared.Rent(len);
                try
                {
                    fixed (byte* sBase = src)
                    fixed (byte* dBase = dst)
                    fixed (ushort* sums = sumsArr)
                    {
                        byte* first = sBase + c0;
                        byte* last = sBase + (long)(height - 1) * stride + c0;
                        int initEnd = Math.Min(radius, height - 1);
                        ushort lead = (ushort)(radius + 1);
                        ushort trail = (ushort)Math.Max(0, radius - (height - 1));

                        for (int i = 0; i < len; i++)
                            sums[i] = (ushort)(first[i] * lead + last[i] * trail);
                        for (int k = 1; k <= initEnd; k++)
                        {
                            byte* row = sBase + (long)k * stride + c0;
                            int i = 0;
                            for (; i <= len - 16; i += 16)
                            {
                                var v = Avx2.ConvertToVector256Int16(Sse2.LoadVector128(row + i)).AsUInt16();
                                Avx.Store(sums + i, Avx2.Add(Avx.LoadVector256(sums + i), v));
                            }
                            for (; i < len; i++) sums[i] += row[i];
                        }

                        for (int y = 0; y < height; y++)
                        {
                            byte* dr = dBase + (long)y * stride + c0;
                            byte* addR = sBase + (long)Math.Min(y + radius + 1, height - 1) * stride + c0;
                            byte* subR = sBase + (long)Math.Max(y - radius, 0) * stride + c0;
                            int i = 0;
                            for (; i <= len - 16; i += 16)
                            {
                                var s = Avx.LoadVector256(sums + i);
                                var v = Avx2.Add(s, vHalf);
                                var t = Avx2.MultiplyHigh(v, vMult);
                                var q = Avx2.ShiftRightLogical(Avx2.Add(t, Avx2.ShiftRightLogical(Avx2.Subtract(v, t), 1)), vShift);
                                var packed = Avx2.PackUnsignedSaturate(q.AsInt16(), q.AsInt16());
                                var perm = Avx2.Permute4x64(packed.AsUInt64(), 0b11_01_10_00).AsByte();
                                Sse2.Store(dr + i, perm.GetLower());

                                var a = Avx2.ConvertToVector256Int16(Sse2.LoadVector128(addR + i)).AsUInt16();
                                var sb = Avx2.ConvertToVector256Int16(Sse2.LoadVector128(subR + i)).AsUInt16();
                                Avx.Store(sums + i, Avx2.Subtract(Avx2.Add(s, a), sb));
                            }
                            for (; i < len; i++)
                            {
                                int s = sums[i];
                                dr[i] = (byte)((s + (w / 2)) / w);
                                sums[i] = (ushort)(s + addR[i] - subR[i]);
                            }
                        }
                    }
                }
                finally
                {
                    ArrayPool<ushort>.Shared.Return(sumsArr);
                }
            }

            if (strips > 1) Parallel.For(0, strips, ProcessStrip);
            else ProcessStrip(0);
            return;
        }

        // Row-major cache-friendly scalar fallback (exact for arbitrary radius up to int.MaxValue).
        long[] lSums = ArrayPool<long>.Shared.Rent(stride);
        try
        {
            fixed (byte* sBase = src)
            fixed (byte* dBase = dst)
            fixed (long* sums = lSums)
            {
                byte* first = sBase;
                byte* last = sBase + (long)(height - 1) * stride;
                int initEnd = Math.Min(radius, height - 1);
                long lead = (long)radius + 1;
                long trail = Math.Max(0L, (long)radius - (height - 1));
                for (int i = 0; i < stride; i++)
                    sums[i] = first[i] * lead + last[i] * trail;
                for (int k = 1; k <= initEnd; k++)
                {
                    byte* row = sBase + (long)k * stride;
                    for (int i = 0; i < stride; i++) sums[i] += row[i];
                }
                for (int y = 0; y < height; y++)
                {
                    byte* dr = dBase + (long)y * stride;
                    byte* addR = sBase + (long)Math.Min((long)y + radius + 1, height - 1) * stride;
                    byte* subR = sBase + (long)Math.Max((long)y - radius, 0) * stride;
                    for (int i = 0; i < stride; i++)
                    {
                        dr[i] = (byte)((sums[i] + half) / window);
                        sums[i] += addR[i] - subR[i];
                    }
                }
            }
        }
        finally
        {
            ArrayPool<long>.Shared.Return(lSums);
        }
    }

    /// <summary>
    /// Mosaic: replaces each block × block cell with its average colour. Cells are aligned to the
    /// image origin, so the same pixel always falls in the same cell whatever part is shown later.
    /// The fourth byte of every pixel is set to 255.
    /// </summary>
    public static byte[] Pixelate(ReadOnlySpan<byte> src, int width, int height, int block)
    {
        if (width <= 0 || height <= 0 || (long)width * height * 4 > src.Length)
            return src.ToArray();
        block = Math.Max(1, block);
        var dst = new byte[src.Length];
        int rows = (int)(((long)height + block - 1) / block);

        fixed (byte* sBase = src)
        fixed (byte* dBase = dst)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            void ProcessBand(int band)
            {
                byte* s = (byte*)sp, d = (byte*)dp;
                int by = band * block;
                int y1 = (int)Math.Min((long)by + block, height);
                for (int bx = 0; bx < width; bx += block)
                {
                    int x1 = (int)Math.Min((long)bx + block, width);
                    long c0 = 0, c1 = 0, c2 = 0;
                    long count = (long)(x1 - bx) * (y1 - by);
                    for (int y = by; y < y1; y++)
                    {
                        byte* p = s + ((long)y * width + bx) * 4;
                        byte* end = p + (x1 - bx) * 4;
                        for (; p < end; p += 4)
                        {
                            c0 += p[0];
                            c1 += p[1];
                            c2 += p[2];
                        }
                    }
                    uint packed = (uint)((byte)(c0 / count))
                        | ((uint)((byte)(c1 / count)) << 8)
                        | ((uint)((byte)(c2 / count)) << 16)
                        | 0xFF000000u;
                    for (int y = by; y < y1; y++)
                    {
                        uint* p = (uint*)(d + ((long)y * width + bx) * 4);
                        new Span<uint>(p, x1 - bx).Fill(packed);
                    }
                }
            }

            if ((long)width * height >= ParallelPixelThreshold && rows > 1)
                Parallel.For(0, rows, ProcessBand);
            else
                for (int b = 0; b < rows; b++) ProcessBand(b);
        }
        return dst;
    }

    /// <summary>
    /// Pixelates only <paramref name="area"/> of <paramref name="src"/>, preserving exact origin-aligned
    /// mosaic cells identical to <see cref="Pixelate"/>. Returns a top-down BGRA buffer sized <c>area.Width × area.Height</c>.
    /// </summary>
    public static byte[] PixelateRegion(ReadOnlySpan<byte> src, int width, int height, RectI area, int block)
    {
        var clipped = area.Intersect(new RectI(0, 0, width, height));
        if (clipped.IsEmpty || (long)width * height * 4 > src.Length) return [];
        block = Math.Max(1, block);
        var dst = new byte[clipped.Width * clipped.Height * 4];
        int bxStart = (clipped.Left / block) * block;
        int byStart = (clipped.Top / block) * block;

        fixed (byte* sBase = src)
        fixed (byte* dBase = dst)
        {
            for (int by = byStart; by < clipped.Bottom; by += block)
            {
                int y1 = (int)Math.Min((long)by + block, height);
                int dy0 = Math.Max(by, clipped.Top), dy1 = Math.Min(y1, clipped.Bottom);
                for (int bx = bxStart; bx < clipped.Right; bx += block)
                {
                    int x1 = (int)Math.Min((long)bx + block, width);
                    long c0 = 0, c1 = 0, c2 = 0;
                    long count = (long)(x1 - bx) * (y1 - by);
                    for (int y = by; y < y1; y++)
                    {
                        byte* p = sBase + ((long)y * width + bx) * 4;
                        byte* end = p + (x1 - bx) * 4;
                        for (; p < end; p += 4)
                        {
                            c0 += p[0]; c1 += p[1]; c2 += p[2];
                        }
                    }
                    uint packed = (uint)((byte)(c0 / count))
                        | ((uint)((byte)(c1 / count)) << 8)
                        | ((uint)((byte)(c2 / count)) << 16)
                        | 0xFF000000u;
                    int dx0 = Math.Max(bx, clipped.Left), dx1 = Math.Min(x1, clipped.Right);
                    int fillW = dx1 - dx0;
                    for (int y = dy0; y < dy1; y++)
                    {
                        uint* p = (uint*)(dBase + ((long)(y - clipped.Top) * clipped.Width + (dx0 - clipped.Left)) * 4);
                        new Span<uint>(p, fillW).Fill(packed);
                    }
                }
            }
        }
        return dst;
    }

    /// <summary>Grey levels by perceived brightness. The first three bytes of a pixel are taken as blue, green, red.</summary>
    public static byte[] Grayscale(ReadOnlySpan<byte> bgra)
    {
        var dst = new byte[bgra.Length];
        int usable = bgra.Length & ~3;
        if (usable < bgra.Length) bgra[usable..].CopyTo(dst.AsSpan(usable));

        fixed (byte* sBase = bgra)
        fixed (byte* dBase = dst)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            void ProcessRange(int from, int to)
            {
                byte* s = (byte*)sp, d = (byte*)dp;
                int i = from;
                if (Avx2.IsSupported)
                {
                    var weights = Vector256.Create((short)114, 587, 299, 0, 114, 587, 299, 0, 114, 587, 299, 0, 114, 587, 299, 0);
                    var bias = Vector256.Create(500);
                    // Proof: for all 0 <= sum <= 255500, ((ulong)sum * 4294968UL) >> 32 == sum / 1000.
                    var recip = Vector256.Create(4294968u);
                    var alphaMask = Vector128.Create(0xFF000000u).AsByte();
                    var dupY = Vector128.Create(
                        (byte)0, 0, 0, 0x80, 4, 4, 4, 0x80, 8, 8, 8, 0x80, 12, 12, 12, 0x80);

                    for (; i <= to - 16; i += 16)
                    {
                        var px = Sse2.LoadVector128(s + i);
                        var wide = Avx2.ConvertToVector256Int16(px);
                        var prods = Avx2.MultiplyAddAdjacent(wide, weights);
                        // [B0*114+G0*587, R0*299, B1*114+G1*587, R1*299 | B2*114+G2*587, R2*299, B3*114+G3*587, R3*299]
                        var sums = Avx2.Add(Avx2.HorizontalAdd(prods, prods), bias).AsUInt32();
                        // Lane order in sums: [s0, s1, s0, s1 | s2, s3, s2, s3].
                        // Pack [s0, s1, s2, s3] into 128-bit vector for multiply.
                        var lo = sums.GetLower(); // [s0, s1, s0, s1]
                        var hi = sums.GetUpper(); // [s2, s3, s2, s3]
                        var s0123 = Vector256.Create(lo, hi); // even lanes: s0, s0, s2, s2; odd: s1, s1, s3, s3
                        // Use 256-bit vpmuludq on [s0, _, s1, _ | s2, _, s3, _]:
                        var spread = Vector256.Create(
                            lo.GetElement(0), 0u, lo.GetElement(1), 0u,
                            hi.GetElement(0), 0u, hi.GetElement(1), 0u);
                        var mul = Avx2.Multiply(spread, recip); // 4× ulong; high 32-bit of each is quotient y
                        var q = Avx2.Shuffle(mul.AsUInt32(), 0b11_01_11_01); // [y0, y1, _, _ | y2, y3, _, _]
                        var q128 = Sse2.UnpackLow(q.GetLower().AsUInt64(), q.GetUpper().AsUInt64()).AsByte(); // [y0,0,0,0, y1,0,0,0, y2,0,0,0, y3,0,0,0]
                        var gray = Ssse3.Shuffle(q128, dupY);
                        var outPx = Sse2.Or(gray, Sse2.And(px, alphaMask));
                        Sse2.Store(d + i, outPx);
                    }
                }
                for (; i < to; i += 4)
                {
                    byte y = (byte)((s[i] * 114 + s[i + 1] * 587 + s[i + 2] * 299 + 500) / 1000);
                    d[i] = d[i + 1] = d[i + 2] = y;
                    d[i + 3] = s[i + 3];
                }
            }

            if (usable >= ParallelPixelThreshold * 4)
            {
                int chunks = Math.Min(Environment.ProcessorCount, usable / 65536);
                Parallel.For(0, chunks, c =>
                {
                    int from = (int)(((long)c * usable / chunks) & ~15);
                    int to = c == chunks - 1 ? usable : (int)(((long)(c + 1) * usable / chunks) & ~15);
                    ProcessRange(from, to);
                });
            }
            else
            {
                ProcessRange(0, usable);
            }
        }
        return dst;
    }

    /// <summary>Negative of the colours; the fourth byte is kept.</summary>
    public static byte[] Invert(ReadOnlySpan<byte> src)
    {
        var dst = new byte[src.Length];
        int usable = src.Length & ~3;
        if (usable < src.Length) src[usable..].CopyTo(dst.AsSpan(usable));

        fixed (byte* sBase = src)
        fixed (byte* dBase = dst)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            void ProcessRange(int from, int to)
            {
                byte* s = (byte*)sp, d = (byte*)dp;
                int i = from;
                if (Avx2.IsSupported)
                {
                    var mask = Vector256.Create(0x00FFFFFFu).AsByte();
                    for (; i <= to - 32; i += 32)
                        Avx.Store(d + i, Avx2.Xor(Avx.LoadVector256(s + i), mask));
                }
                for (; i < to; i += 4)
                {
                    d[i] = (byte)(255 - s[i]);
                    d[i + 1] = (byte)(255 - s[i + 1]);
                    d[i + 2] = (byte)(255 - s[i + 2]);
                    d[i + 3] = s[i + 3];
                }
            }

            if (usable >= ParallelPixelThreshold * 4)
            {
                int chunks = Math.Min(Environment.ProcessorCount, usable / 65536);
                Parallel.For(0, chunks, c =>
                {
                    int from = (int)(((long)c * usable / chunks) & ~31);
                    int to = c == chunks - 1 ? usable : (int)(((long)(c + 1) * usable / chunks) & ~31);
                    ProcessRange(from, to);
                });
            }
            else
            {
                ProcessRange(0, usable);
            }
        }
        return dst;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void SetOpaqueAlpha(byte[] bgra)
    {
        int usable = bgra.Length & ~3;
        fixed (byte* p = bgra)
        {
            int i = 0;
            if (Avx2.IsSupported)
            {
                var mask = Vector256.Create(0xFF000000u).AsByte();
                for (; i <= usable - 32; i += 32)
                    Avx.Store(p + i, Avx2.Or(Avx.LoadVector256(p + i), mask));
            }
            for (; i < usable; i += 4) p[i + 3] = 255;
        }
    }
}
