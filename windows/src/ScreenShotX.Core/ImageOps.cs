namespace ScreenShotX.Core;

/// <summary>
/// Whole-image transforms on top-down 32-bit pixel buffers (4 bytes per pixel, any channel order).
/// Each returns a new buffer and leaves the input untouched.
/// </summary>
public static class ImageOps
{
    /// <summary>Rotates 90° clockwise. The result is height × width.</summary>
    public static byte[] RotateClockwise(ReadOnlySpan<byte> src, int width, int height)
    {
        var dst = new byte[src.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            // (x, y) moves to column (height - 1 - y), row x of the rotated image.
            int from = (y * width + x) * 4;
            int to = (x * height + (height - 1 - y)) * 4;
            src.Slice(from, 4).CopyTo(dst.AsSpan(to, 4));
        }
        return dst;
    }

    /// <summary>Rotates 90° counter-clockwise. The result is height × width.</summary>
    public static byte[] RotateCounterClockwise(ReadOnlySpan<byte> src, int width, int height)
    {
        var dst = new byte[src.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int from = (y * width + x) * 4;
            int to = ((width - 1 - x) * height + y) * 4;
            src.Slice(from, 4).CopyTo(dst.AsSpan(to, 4));
        }
        return dst;
    }

    /// <summary>
    /// Applies a pin's stored orientation (spec 03 §3.10): turns the image clockwise by quarter
    /// turns first, then mirrors what results. Width and height are updated.
    /// </summary>
    public static byte[] Orient(byte[] src, ref int width, ref int height, int quarterTurns, bool flipHorizontally, bool flipVertically)
    {
        var pixels = src;
        for (int i = 0; i < (quarterTurns % 4 + 4) % 4; i++)
        {
            pixels = RotateClockwise(pixels, width, height);
            (width, height) = (height, width);
        }
        if (flipHorizontally) pixels = FlipHorizontal(pixels, width, height);
        if (flipVertically) pixels = FlipVertical(pixels, width, height);
        return pixels;
    }

    /// <summary>Mirrors left to right.</summary>
    public static byte[] FlipHorizontal(ReadOnlySpan<byte> src, int width, int height)
    {
        var dst = new byte[src.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            src.Slice((y * width + x) * 4, 4).CopyTo(dst.AsSpan((y * width + (width - 1 - x)) * 4, 4));
        return dst;
    }

    /// <summary>
    /// Mosaic: replaces each block × block cell with its average colour. Cells are aligned to the
    /// image origin, so the same pixel always falls in the same cell whatever part is shown later.
    /// The fourth byte of every pixel is set to 255.
    /// </summary>
    /// <summary>
    /// Blurs a BGRA image: three box blurs in a row, which is close to a Gaussian blur and costs
    /// the same whatever the radius. Edges repeat the outermost pixel. Alpha comes out opaque.
    /// </summary>
    public static byte[] Blur(ReadOnlySpan<byte> src, int width, int height, int radius)
    {
        var a = src.ToArray();
        if (radius <= 0 || width <= 0 || height <= 0)
        {
            for (int i = 3; i < a.Length; i += 4) a[i] = 255;
            return a;
        }
        var b = new byte[a.Length];
        for (int pass = 0; pass < 3; pass++)
        {
            BoxBlur(a, b, width, height, radius, horizontal: true);
            BoxBlur(b, a, width, height, radius, horizontal: false);
        }
        for (int i = 3; i < a.Length; i += 4) a[i] = 255;
        return a;
    }

    private static void BoxBlur(byte[] src, byte[] dst, int width, int height, int radius, bool horizontal)
    {
        int length = horizontal ? width : height, lines = horizontal ? height : width;
        int step = horizontal ? 4 : width * 4, window = radius * 2 + 1;
        for (int line = 0; line < lines; line++)
        {
            int start = horizontal ? line * width * 4 : line * 4;
            for (int c = 0; c < 3; c++)
            {
                // Running sum over the window, with the ends of the line repeated beyond them.
                int sum = 0;
                for (int k = -radius; k <= radius; k++) sum += src[start + Math.Clamp(k, 0, length - 1) * step + c];
                for (int i = 0; i < length; i++)
                {
                    dst[start + i * step + c] = (byte)((sum + window / 2) / window);
                    sum += src[start + Math.Min(i + radius + 1, length - 1) * step + c] - src[start + Math.Max(i - radius, 0) * step + c];
                }
            }
        }
    }

    public static byte[] Pixelate(ReadOnlySpan<byte> src, int width, int height, int block)
    {
        block = Math.Max(1, block);
        var dst = new byte[src.Length];
        for (int by = 0; by < height; by += block)
        for (int bx = 0; bx < width; bx += block)
        {
            int x1 = Math.Min(bx + block, width), y1 = Math.Min(by + block, height);
            int c0 = 0, c1 = 0, c2 = 0, count = (x1 - bx) * (y1 - by);
            for (int y = by; y < y1; y++)
            {
                var row = src.Slice((y * width + bx) * 4, (x1 - bx) * 4);
                for (int i = 0; i < row.Length; i += 4)
                {
                    c0 += row[i];
                    c1 += row[i + 1];
                    c2 += row[i + 2];
                }
            }
            byte a0 = (byte)(c0 / count), a1 = (byte)(c1 / count), a2 = (byte)(c2 / count);
            for (int y = by; y < y1; y++)
            {
                var row = dst.AsSpan((y * width + bx) * 4, (x1 - bx) * 4);
                for (int i = 0; i < row.Length; i += 4)
                {
                    row[i] = a0;
                    row[i + 1] = a1;
                    row[i + 2] = a2;
                    row[i + 3] = 255;
                }
            }
        }
        return dst;
    }

    /// <summary>Grey levels by perceived brightness. The first three bytes of a pixel are taken as blue, green, red.</summary>
    public static byte[] Grayscale(ReadOnlySpan<byte> bgra)
    {
        var dst = new byte[bgra.Length];
        for (int i = 0; i < bgra.Length; i += 4)
        {
            byte y = (byte)((bgra[i] * 114 + bgra[i + 1] * 587 + bgra[i + 2] * 299 + 500) / 1000);
            dst[i] = dst[i + 1] = dst[i + 2] = y;
            dst[i + 3] = bgra[i + 3];
        }
        return dst;
    }

    /// <summary>Negative of the colours; the fourth byte is kept.</summary>
    public static byte[] Invert(ReadOnlySpan<byte> src)
    {
        var dst = new byte[src.Length];
        for (int i = 0; i < src.Length; i += 4)
        {
            dst[i] = (byte)(255 - src[i]);
            dst[i + 1] = (byte)(255 - src[i + 1]);
            dst[i + 2] = (byte)(255 - src[i + 2]);
            dst[i + 3] = src[i + 3];
        }
        return dst;
    }

    /// <summary>Mirrors top to bottom.</summary>
    public static byte[] FlipVertical(ReadOnlySpan<byte> src, int width, int height)
    {
        var dst = new byte[src.Length];
        int row = width * 4;
        for (int y = 0; y < height; y++)
            src.Slice(y * row, row).CopyTo(dst.AsSpan((height - 1 - y) * row, row));
        return dst;
    }
}
