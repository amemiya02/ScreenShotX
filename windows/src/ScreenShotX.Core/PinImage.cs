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
public static class AlphaImage
{
    /// <summary>True if any pixel is not fully opaque.</summary>
    public static bool HasTransparency(ReadOnlySpan<byte> bgra)
    {
        for (int i = 3; i < bgra.Length; i += 4)
            if (bgra[i] != 255) return true;
        return false;
    }

    /// <summary>The image over a plain background, fully opaque.</summary>
    public static byte[] Flatten(ReadOnlySpan<byte> bgra, uint backgroundRgb = 0xFFFFFF)
    {
        int bb = (int)(backgroundRgb & 0xFF), bg = (int)((backgroundRgb >> 8) & 0xFF), br = (int)((backgroundRgb >> 16) & 0xFF);
        var result = new byte[bgra.Length];
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            result[i] = (byte)((bgra[i] * a + bb * (255 - a) + 127) / 255);
            result[i + 1] = (byte)((bgra[i + 1] * a + bg * (255 - a) + 127) / 255);
            result[i + 2] = (byte)((bgra[i + 2] * a + br * (255 - a) + 127) / 255);
            result[i + 3] = 255;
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
        var words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(bgra);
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
        var result = new byte[width * height * 4];
        if (width <= 0 || height <= 0 || sourceArea.IsEmpty) return result;
        cell = Math.Max(1, cell);
        double stepX = (double)sourceArea.Width / width, stepY = (double)sourceArea.Height / height;
        int maxX = sourceWidth - 1, maxY = sourceHeight - 1;
        // Shrinking with plain interpolation skips pixels; averaging a small grid of samples per
        // destination pixel keeps thin lines from disappearing.
        int samplesX = smooth ? Math.Clamp((int)Math.Ceiling(stepX), 1, 4) : 1;
        int samplesY = smooth ? Math.Clamp((int)Math.Ceiling(stepY), 1, 4) : 1;

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                if (!smooth)
                {
                    int sx = Math.Clamp(sourceArea.X + (int)((x + 0.5) * stepX), 0, maxX);
                    int sy = Math.Clamp(sourceArea.Y + (int)((y + 0.5) * stepY), 0, maxY);
                    int i = (sy * sourceWidth + sx) * 4;
                    a = source[i + 3];
                    b = source[i] * a / 255;
                    g = source[i + 1] * a / 255;
                    r = source[i + 2] * a / 255;
                }
                else
                {
                    for (int j = 0; j < samplesY; j++)
                    for (int k = 0; k < samplesX; k++)
                    {
                        // Sample positions in source pixel centres.
                        double fx = sourceArea.X + (x + (k + 0.5) / samplesX) * stepX - 0.5;
                        double fy = sourceArea.Y + (y + (j + 0.5) / samplesY) * stepY - 0.5;
                        int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
                        double tx = fx - x0, ty = fy - y0;
                        int xa = Math.Clamp(x0, 0, maxX), xb = Math.Clamp(x0 + 1, 0, maxX);
                        int ya = Math.Clamp(y0, 0, maxY), yb = Math.Clamp(y0 + 1, 0, maxY);
                        Accumulate(source, (ya * sourceWidth + xa) * 4, (1 - tx) * (1 - ty), ref b, ref g, ref r, ref a);
                        Accumulate(source, (ya * sourceWidth + xb) * 4, tx * (1 - ty), ref b, ref g, ref r, ref a);
                        Accumulate(source, (yb * sourceWidth + xa) * 4, (1 - tx) * ty, ref b, ref g, ref r, ref a);
                        Accumulate(source, (yb * sourceWidth + xb) * 4, tx * ty, ref b, ref g, ref r, ref a);
                    }
                    double n = samplesX * samplesY;
                    b /= n; g /= n; r /= n; a /= n;
                }

                int o = (y * width + x) * 4;
                switch (mode)
                {
                    case PinBackground.DarkCheckerboard:
                    case PinBackground.LightCheckerboard:
                        bool odd = ((x / cell) + (y / cell)) % 2 == 1;
                        double under = mode == PinBackground.DarkCheckerboard ? (odd ? 0x3A : 0x26) : (odd ? 0xCC : 0xFF);
                        double rest = (255 - a) / 255;
                        result[o] = ToByte(b + under * rest);
                        result[o + 1] = ToByte(g + under * rest);
                        result[o + 2] = ToByte(r + under * rest);
                        result[o + 3] = 255;
                        break;
                    default:
                        byte alpha = ToByte(a);
                        // Alpha 1 is invisible in practice, but the window is "there" for the mouse.
                        if (mode == PinBackground.PseudoTransparent && alpha == 0) alpha = 1;
                        result[o] = Math.Min(ToByte(b), alpha);
                        result[o + 1] = Math.Min(ToByte(g), alpha);
                        result[o + 2] = Math.Min(ToByte(r), alpha);
                        result[o + 3] = alpha;
                        break;
                }
            }
        }
        return result;
    }

    // Adds one source pixel, premultiplied, with a weight.
    private static void Accumulate(ReadOnlySpan<byte> source, int i, double weight, ref double b, ref double g, ref double r, ref double a)
    {
        double alpha = source[i + 3] * weight;
        b += source[i] * alpha / 255;
        g += source[i + 1] * alpha / 255;
        r += source[i + 2] * alpha / 255;
        a += alpha;
    }

    private static byte ToByte(double value) => (byte)Math.Clamp((int)Math.Round(value), 0, 255);
}
