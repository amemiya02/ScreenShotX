namespace ScreenShotX.App;

internal static unsafe class TrayIcon
{
    /// <summary>
    /// Draws the app icon in memory: a blue rounded square with the four white corners of a selection in the middle.
    /// A placeholder for now; once the real icon is ready it will become a resource shipped with the program.
    /// </summary>
    public static HICON Create(int size)
    {
        var pixels = new uint[size * size];
        float radius = size * 0.22f;
        float inset = size * 0.26f;
        float thick = Math.Max(1f, size * 0.10f);
        float arm = size * 0.17f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f, py = y + 0.5f;
                float coverage = RoundedRectCoverage(px, py, size, radius);
                if (coverage <= 0) continue;

                uint r = 0x2D, g = 0x7F, b = 0xF9;
                if (IsBracket(px, py, size, inset, thick, arm)) r = g = b = 0xFF;

                // Icon bitmaps require premultiplied alpha.
                uint a = (uint)(coverage * 255 + 0.5f);
                pixels[y * size + x] = (a << 24) | ((r * a / 255) << 16) | ((g * a / 255) << 8) | (b * a / 255);
            }
        }

        var mask = new byte[((size + 15) / 16 * 2) * size];
        fixed (uint* color = pixels)
        fixed (byte* maskBits = mask)
        {
            var hbmColor = PInvoke.CreateBitmap(size, size, 1, 32, color);
            var hbmMask = PInvoke.CreateBitmap(size, size, 1, 1, maskBits);
            var info = new ICONINFO { fIcon = true, hbmColor = hbmColor, hbmMask = hbmMask };
            var icon = PInvoke.CreateIconIndirect(in info);
            PInvoke.DeleteObject(hbmColor);
            PInvoke.DeleteObject(hbmMask);
            return icon;
        }
    }

    private static float RoundedRectCoverage(float x, float y, float size, float radius)
    {
        // Signed distance to the rounded rectangle's boundary, with a linear ramp across one pixel at the edge.
        float half = size / 2f;
        float dx = MathF.Abs(x - half) - (half - radius);
        float dy = MathF.Abs(y - half) - (half - radius);
        float outside = MathF.Sqrt(MathF.Max(dx, 0) * MathF.Max(dx, 0) + MathF.Max(dy, 0) * MathF.Max(dy, 0));
        float distance = outside + MathF.Min(MathF.Max(dx, dy), 0) - radius;
        return Math.Clamp(0.5f - distance, 0f, 1f);
    }

    private static bool IsBracket(float x, float y, float size, float inset, float thick, float arm)
    {
        float lo = inset, hi = size - inset;
        bool onLeft = x >= lo && x < lo + thick, onRight = x >= hi - thick && x < hi;
        bool onTop = y >= lo && y < lo + thick, onBottom = y >= hi - thick && y < hi;
        bool nearLeft = x >= lo && x < lo + arm, nearRight = x >= hi - arm && x < hi;
        bool nearTop = y >= lo && y < lo + arm, nearBottom = y >= hi - arm && y < hi;

        return ((onLeft || onRight) && (nearTop || nearBottom)) ||
               ((onTop || onBottom) && (nearLeft || nearRight));
    }
}
