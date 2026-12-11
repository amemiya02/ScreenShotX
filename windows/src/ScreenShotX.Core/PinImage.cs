using System.Buffers;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace ScreenShotX.Core;

/// <summary>How the transparent parts of a pin's image are shown (spec 03 §3.3 "Background mode").</summary>
public enum PinBackground
{
    /// <summary>Not drawn, and the mouse goes through them.</summary>
    Transparent,
    /// <summary>Looks transparent but takes the mouse, so the pin is easy to drag.</summary>
    PseudoTransparent,
    DarkCheckerboard,
    LightCheckerboard,
}

/// <summary>The names of the background modes in the settings file and the pin manifest.</summary>
public static class PinBackgrounds
{
    public static PinBackground? Parse(string? name) => name switch
    {
        "transparent" => PinBackground.Transparent,
        "pseudoTransparent" => PinBackground.PseudoTransparent,
        "darkCheckerboard" => PinBackground.DarkCheckerboard,
        "lightCheckerboard" => PinBackground.LightCheckerboard,
        _ => null,
    };

    public static string Name(PinBackground mode) => mode switch
    {
        PinBackground.Transparent => "transparent",
        PinBackground.DarkCheckerboard => "darkCheckerboard",
        PinBackground.LightCheckerboard => "lightCheckerboard",
        _ => "pseudoTransparent",
    };
}

/// <summary>
/// Images with an alpha channel: top-down BGRA, four bytes per pixel, colour not multiplied by
/// alpha ("straight") unless a method says otherwise.
/// </summary>
public static unsafe class AlphaImage
{
    private const int ParallelPixelThreshold = 32_768;

    /// <summary>True if any pixel is not fully opaque.</summary>
    public static bool HasTransparency(ReadOnlySpan<byte> bgra)
    {
        int usable = bgra.Length & ~3;
        int i = 0;
        if (Avx2.IsSupported && usable >= 32)
        {
            fixed (byte* p = bgra)
            {
                var alphaMask = Vector256.Create(0xFF000000u).AsByte();
                for (; i <= usable - 32; i += 32)
                    if (!Avx.TestC(Avx.LoadVector256(p + i), alphaMask)) return true;
            }
        }
        for (i += 3; i < bgra.Length; i += 4)
            if (bgra[i] != 255) return true;
        return false;
    }

    /// <summary>The image over a plain background, fully opaque.</summary>
    public static byte[] Flatten(ReadOnlySpan<byte> bgra, uint backgroundRgb = 0xFFFFFF)
    {
        int bb = (int)(backgroundRgb & 0xFF), bg = (int)((backgroundRgb >> 8) & 0xFF), br = (int)((backgroundRgb >> 16) & 0xFF);
        var result = new byte[bgra.Length];
        int usable = bgra.Length & ~3;

        fixed (byte* sBase = bgra)
        fixed (byte* dBase = result)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            void ProcessRange(int from, int to)
            {
                byte* s = (byte*)sp, d = (byte*)dp;
                int i = from;
                if (Avx2.IsSupported)
                {
                    var vBg = Vector256.Create(
                        (ushort)bb, (ushort)bg, (ushort)br, 0,
                        (ushort)bb, (ushort)bg, (ushort)br, 0,
                        (ushort)bb, (ushort)bg, (ushort)br, 0,
                        (ushort)bb, (ushort)bg, (ushort)br, 0);
                    var v255 = Vector256.Create((ushort)255);
                    var v128 = Vector256.Create((ushort)128);
                    var vAlphaOut = Vector128.Create(0xFF000000u).AsByte();
                    var alphaShuf = Vector128.Create(
                        (byte)3, 3, 3, 3, 7, 7, 7, 7, 11, 11, 11, 11, 15, 15, 15, 15);

                    for (; i <= to - 16; i += 16)
                    {
                        var px = Sse2.LoadVector128(s + i);
                        var aBytes = Ssse3.Shuffle(px, alphaShuf);
                        var c = Avx2.ConvertToVector256Int16(px).AsUInt16();
                        var a = Avx2.ConvertToVector256Int16(aBytes).AsUInt16();
                        var invA = Avx2.Subtract(v255, a);
                        // Exact: (c*a + bg*(255-a) + 127) / 255 == (t + (t >> 8)) >> 8 where t = c*a + bg*(255-a) + 128.
                        var t = Avx2.Add(Avx2.Add(Avx2.MultiplyLow(c, a), Avx2.MultiplyLow(vBg, invA)), v128);
                        var blended = Avx2.ShiftRightLogical(Avx2.Add(t, Avx2.ShiftRightLogical(t, 8)), 8);
                        var packed = Avx2.PackUnsignedSaturate(blended.AsInt16(), blended.AsInt16());
                        var perm = Avx2.Permute4x64(packed.AsUInt64(), 0b11_01_10_00).AsByte();
                        Sse2.Store(d + i, Sse2.Or(perm.GetLower(), vAlphaOut));
                    }
                }
                for (; i < to; i += 4)
                {
                    int a = s[i + 3];
                    int inv = 255 - a;
                    d[i] = Div255Round(s[i] * a + bb * inv);
                    d[i + 1] = Div255Round(s[i + 1] * a + bg * inv);
                    d[i + 2] = Div255Round(s[i + 2] * a + br * inv);
                    d[i + 3] = 255;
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
        return result;
    }

    /// <summary>
    /// A stable 64-bit fingerprint of an image, for the duplicate check (spec 03 §3.2). Not
    /// cryptographic.
    /// </summary>
    public static ulong Fingerprint(ReadOnlySpan<byte> bgra, int width, int height, string? text = null)
    {
        const ulong prime = 1099511628211;
        ulong hash = 14695981039346656037;
        hash = (hash ^ (uint)width) * prime;
        hash = (hash ^ (uint)height) * prime;
        var words = MemoryMarshal.Cast<byte, uint>(bgra);
        foreach (uint word in words) hash = (hash ^ word) * prime;
        if (text is not null)
            foreach (char c in text) hash = (hash ^ c) * prime;
        return hash;
    }

    /// <summary>
    /// Draws a part of a straight-alpha image, scaled, as the picture a layered window shows:
    /// premultiplied BGRA of destination size.
    /// </summary>
    /// <param name="sourceArea">The part of the source to show (the whole image, or a thumbnail's window onto it).</param>
    /// <param name="smooth">Interpolate between pixels; otherwise the nearest pixel is taken, which keeps enlarged text sharp.</param>
    /// <param name="mode">What transparent areas become: nothing, almost nothing (alpha 1, so the window still takes the mouse there), or a checkerboard.</param>
    /// <param name="cell">Side of a checkerboard square in destination pixels.</param>
    public static byte[] Render(ReadOnlySpan<byte> source, int sourceWidth, int sourceHeight, RectI sourceArea,
        int width, int height, bool smooth, PinBackground mode, int cell = 8)
    {
        if (width <= 0 || height <= 0) return [];
        long totalBytes = (long)width * height * 4;
        if (totalBytes > Array.MaxLength) throw new ArgumentOutOfRangeException(nameof(width));
        var result = new byte[(int)totalBytes];
        if (sourceWidth <= 0 || sourceHeight <= 0 || sourceArea.IsEmpty || (long)sourceWidth * sourceHeight * 4 > source.Length)
            return result;

        cell = Math.Max(1, cell);
        bool checker = mode is PinBackground.DarkCheckerboard or PinBackground.LightCheckerboard;
        int cEven = mode == PinBackground.DarkCheckerboard ? 0x26 : 0xFF;
        int cOdd = mode == PinBackground.DarkCheckerboard ? 0x3A : 0xCC;
        bool pseudo = mode == PinBackground.PseudoTransparent;

        // 1:1 fast path (most common pin state: 100% zoom, sourceArea fully inside source).
        // At 1:1, both smooth (samples=1, tx=ty=0) and nearest hit the exact same source pixel.
        if (sourceArea.Width == width && sourceArea.Height == height
            && sourceArea.Left >= 0 && sourceArea.Top >= 0
            && (long)sourceArea.Left + width <= sourceWidth && (long)sourceArea.Top + height <= sourceHeight)
        {
            RenderOneToOne(source, sourceWidth, sourceArea.Left, sourceArea.Top, result, width, height, checker, cEven, cOdd, pseudo, cell);
            return result;
        }

        if (!smooth)
        {
            RenderNearest(source, sourceWidth, sourceHeight, sourceArea, result, width, height, checker, cEven, cOdd, pseudo, cell);
            return result;
        }

        RenderSmooth(source, sourceWidth, sourceHeight, sourceArea, result, width, height, checker, cEven, cOdd, pseudo, cell);
        return result;
    }

    private static void RenderOneToOne(ReadOnlySpan<byte> source, int sourceWidth, int sx0, int sy0,
        byte[] result, int width, int height, bool checker, int cEven, int cOdd, bool pseudo, int cell)
    {
        fixed (byte* sBase = source)
        fixed (byte* dBase = result)
        {
            nint sp = (nint)sBase, dp = (nint)dBase;
            void ProcessRange(int y0, int y1)
            {
                byte* s = (byte*)sp, d = (byte*)dp;
                for (int y = y0; y < y1; y++)
                {
                    byte* sr = s + ((long)(sy0 + y) * sourceWidth + sx0) * 4;
                    byte* dr = d + (long)y * width * 4;
                    if (!checker)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            int o = x * 4;
                            int a = sr[o + 3];
                            if (a == 255)
                            {
                                *(uint*)(dr + o) = *(uint*)(sr + o);
                            }
                            else if (a == 0)
                            {
                                *(uint*)(dr + o) = pseudo ? 0x01000000u : 0u;
                            }
                            else
                            {
                                dr[o] = Div255Round(sr[o] * a);
                                dr[o + 1] = Div255Round(sr[o + 1] * a);
                                dr[o + 2] = Div255Round(sr[o + 2] * a);
                                dr[o + 3] = (byte)a;
                            }
                        }
                    }
                    else
                    {
                        int rowParity = (y / cell) & 1;
                        for (int x = 0; x < width; x++)
                        {
                            int o = x * 4;
                            int a = sr[o + 3];
                            if (a == 255)
                            {
                                *(uint*)(dr + o) = *(uint*)(sr + o);
                            }
                            else
                            {
                                int under = (((x / cell) & 1) ^ rowParity) != 0 ? cOdd : cEven;
                                int inv = 255 - a;
                                dr[o] = Div255Round(sr[o] * a + under * inv);
                                dr[o + 1] = Div255Round(sr[o + 1] * a + under * inv);
                                dr[o + 2] = Div255Round(sr[o + 2] * a + under * inv);
                                dr[o + 3] = 255;
                            }
                        }
                    }
                }
            }

            RunRows(width, height, ProcessRange);
        }
    }

    private static void RenderNearest(ReadOnlySpan<byte> source, int sourceWidth, int sourceHeight, RectI sourceArea,
        byte[] result, int width, int height, bool checker, int cEven, int cOdd, bool pseudo, int cell)
    {
        double stepX = (double)sourceArea.Width / width, stepY = (double)sourceArea.Height / height;
        int maxX = sourceWidth - 1, maxY = sourceHeight - 1;
        int[] sxLut = ArrayPool<int>.Shared.Rent(width);
        try
        {
            for (int x = 0; x < width; x++)
                sxLut[x] = Math.Clamp(sourceArea.X + (int)((x + 0.5) * stepX), 0, maxX) * 4;

            fixed (byte* sBase = source)
            fixed (byte* dBase = result)
            fixed (int* lxBase = sxLut)
            {
                nint sp = (nint)sBase, dp = (nint)dBase, lp = (nint)lxBase;
                void ProcessRange(int y0, int y1)
                {
                    byte* s = (byte*)sp, d = (byte*)dp;
                    int* lx = (int*)lp;
                    for (int y = y0; y < y1; y++)
                    {
                        int sy = Math.Clamp(sourceArea.Y + (int)((y + 0.5) * stepY), 0, maxY);
                        byte* sr = s + (long)sy * sourceWidth * 4;
                        byte* dr = d + (long)y * width * 4;
                        int rowParity = (y / cell) & 1;
                        for (int x = 0; x < width; x++)
                        {
                            byte* px = sr + lx[x];
                            int o = x * 4;
                            int a = px[3];
                            if (a == 255)
                            {
                                *(uint*)(dr + o) = *(uint*)px;
                            }
                            else if (!checker)
                            {
                                if (a == 0) *(uint*)(dr + o) = pseudo ? 0x01000000u : 0u;
                                else
                                {
                                    dr[o] = Div255Round(px[0] * a);
                                    dr[o + 1] = Div255Round(px[1] * a);
                                    dr[o + 2] = Div255Round(px[2] * a);
                                    dr[o + 3] = (byte)a;
                                }
                            }
                            else
                            {
                                int under = (((x / cell) & 1) ^ rowParity) != 0 ? cOdd : cEven;
                                int inv = 255 - a;
                                dr[o] = Div255Round(px[0] * a + under * inv);
                                dr[o + 1] = Div255Round(px[1] * a + under * inv);
                                dr[o + 2] = Div255Round(px[2] * a + under * inv);
                                dr[o + 3] = 255;
                            }
                        }
                    }
                }

                RunRows(width, height, ProcessRange);
            }
        }
        finally
        {
            ArrayPool<int>.Shared.Return(sxLut);
        }
    }

    private readonly struct SampleTap
    {
        public readonly int Offset0, Offset1;
        public readonly int W0, W1; // fixed-point 0..256, W0 + W1 == 256
        public SampleTap(int offset0, int offset1, int w0, int w1) => (Offset0, Offset1, W0, W1) = (offset0, offset1, w0, w1);
    }

    private static void RenderSmooth(ReadOnlySpan<byte> source, int sourceWidth, int sourceHeight, RectI sourceArea,
        byte[] result, int width, int height, bool checker, int cEven, int cOdd, bool pseudo, int cell)
    {
        double stepX = (double)sourceArea.Width / width, stepY = (double)sourceArea.Height / height;
        int maxX = sourceWidth - 1, maxY = sourceHeight - 1;
        int samplesX = Math.Clamp((int)Math.Ceiling(stepX), 1, 4);
        int samplesY = Math.Clamp((int)Math.Ceiling(stepY), 1, 4);
        int sampleCount = samplesX * samplesY;

        // Precompute horizontal and vertical bilinear taps once (O(width + height) instead of O(width * height)).
        var xTaps = ArrayPool<SampleTap>.Shared.Rent(width * samplesX);
        var yTaps = ArrayPool<SampleTap>.Shared.Rent(height * samplesY);
        try
        {
            for (int x = 0; x < width; x++)
            {
                int baseIdx = x * samplesX;
                for (int k = 0; k < samplesX; k++)
                {
                    double fx = sourceArea.X + (x + (k + 0.5) / samplesX) * stepX - 0.5;
                    int x0 = (int)Math.Floor(fx);
                    int w1 = (int)Math.Round((fx - x0) * 256.0);
                    xTaps[baseIdx + k] = new SampleTap(
                        Math.Clamp(x0, 0, maxX) * 4,
                        Math.Clamp(x0 + 1, 0, maxX) * 4,
                        256 - w1, w1);
                }
            }
            int rowStride = sourceWidth * 4;
            for (int y = 0; y < height; y++)
            {
                int baseIdx = y * samplesY;
                for (int j = 0; j < samplesY; j++)
                {
                    double fy = sourceArea.Y + (y + (j + 0.5) / samplesY) * stepY - 0.5;
                    int y0 = (int)Math.Floor(fy);
                    int w1 = (int)Math.Round((fy - y0) * 256.0);
                    yTaps[baseIdx + j] = new SampleTap(
                        Math.Clamp(y0, 0, maxY) * rowStride,
                        Math.Clamp(y0 + 1, 0, maxY) * rowStride,
                        256 - w1, w1);
                }
            }

            // Combined weight per sample is 256 * 256 = 65536; total weight across all samples is 65536 * sampleCount.
            // For Premultiplied channels: pixel_c * pixel_a * weight -> divide by (255 * 65536 * sampleCount).
            // For Alpha: pixel_a * weight -> divide by (65536 * sampleCount).
            long aDiv = 65536L * sampleCount;
            long cDiv = 255L * aDiv;
            long aHalf = aDiv >> 1;
            long cHalf = cDiv >> 1;

            fixed (byte* sBase = source)
            fixed (byte* dBase = result)
            fixed (SampleTap* xtBase = xTaps)
            fixed (SampleTap* ytBase = yTaps)
            {
                nint sp = (nint)sBase, dp = (nint)dBase, xtp = (nint)xtBase, ytp = (nint)ytBase;
                void ProcessRange(int y0, int y1)
                {
                    byte* s = (byte*)sp, d = (byte*)dp;
                    SampleTap* xt = (SampleTap*)xtp, yt = (SampleTap*)ytp;

                    for (int y = y0; y < y1; y++)
                    {
                        byte* dr = d + (long)y * width * 4;
                        SampleTap* yRow = yt + y * samplesY;
                        int rowParity = (y / cell) & 1;

                        for (int x = 0; x < width; x++)
                        {
                            SampleTap* xRow = xt + x * samplesX;
                            long sb = 0, sg = 0, sr = 0, sa = 0;

                            for (int j = 0; j < samplesY; j++)
                            {
                                byte* rowA = s + yRow[j].Offset0;
                                byte* rowB = s + yRow[j].Offset1;
                                int wy0 = yRow[j].W0, wy1 = yRow[j].W1;

                                for (int k = 0; k < samplesX; k++)
                                {
                                    int ox0 = xRow[k].Offset0, ox1 = xRow[k].Offset1;
                                    int wx0 = xRow[k].W0, wx1 = xRow[k].W1;

                                    Accum(rowA + ox0, wy0 * wx0, ref sb, ref sg, ref sr, ref sa);
                                    Accum(rowA + ox1, wy0 * wx1, ref sb, ref sg, ref sr, ref sa);
                                    Accum(rowB + ox0, wy1 * wx0, ref sb, ref sg, ref sr, ref sa);
                                    Accum(rowB + ox1, wy1 * wx1, ref sb, ref sg, ref sr, ref sa);
                                }
                            }

                            int o = x * 4;
                            if (checker)
                            {
                                int under = (((x / cell) & 1) ^ rowParity) != 0 ? cOdd : cEven;
                                // b_out = (sb + under * (255*aDiv - sa)) / cDiv
                                long rest = 255L * aDiv - sa;
                                dr[o] = (byte)Math.Clamp((sb + under * rest + cHalf) / cDiv, 0, 255);
                                dr[o + 1] = (byte)Math.Clamp((sg + under * rest + cHalf) / cDiv, 0, 255);
                                dr[o + 2] = (byte)Math.Clamp((sr + under * rest + cHalf) / cDiv, 0, 255);
                                dr[o + 3] = 255;
                            }
                            else
                            {
                                byte alpha = (byte)Math.Clamp((sa + aHalf) / aDiv, 0, 255);
                                if (pseudo && alpha == 0) alpha = 1;
                                dr[o] = Math.Min((byte)Math.Clamp((sb + cHalf) / cDiv, 0, 255), alpha);
                                dr[o + 1] = Math.Min((byte)Math.Clamp((sg + cHalf) / cDiv, 0, 255), alpha);
                                dr[o + 2] = Math.Min((byte)Math.Clamp((sr + cHalf) / cDiv, 0, 255), alpha);
                                dr[o + 3] = alpha;
                            }
                        }
                    }
                }

                RunRows(width, height, ProcessRange);
            }
        }
        finally
        {
            ArrayPool<SampleTap>.Shared.Return(xTaps);
            ArrayPool<SampleTap>.Shared.Return(yTaps);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Accum(byte* px, int weight, ref long b, ref long g, ref long r, ref long a)
    {
        long aw = (long)px[3] * weight;
        if (aw == 0) return;
        b += px[0] * aw;
        g += px[1] * aw;
        r += px[2] * aw;
        a += aw;
    }

    private static void RunRows(int width, int height, Action<int, int> range)
    {
        if ((long)width * height >= ParallelPixelThreshold && height >= 32)
        {
            int chunks = Math.Min(Environment.ProcessorCount * 2, height / 16);
            Parallel.For(0, chunks, c => range(c * height / chunks, (c + 1) * height / chunks));
        }
        else
        {
            range(0, height);
        }
    }

    // Exact (v + 127) / 255 for all 0 <= v <= 65025.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static byte Div255Round(int v)
    {
        int t = v + 128;
        return (byte)((t + (t >> 8)) >> 8);
    }
}
