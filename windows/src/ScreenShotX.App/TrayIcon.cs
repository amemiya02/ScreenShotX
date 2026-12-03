namespace ScreenShotX.App;

internal static unsafe class TrayIcon
{
    // Our own mark: a blue tile with a white viewfinder (the four corners of a selection) and a
    // small square in the middle for what is caught. A solid tile reads on light and dark
    // taskbars alike, and it is drawn at the exact size asked for, so it stays crisp at 16 px.
    private const uint TopRgb = 0x3D8BFF, BottomRgb = 0x1F66E0;
    private const int Samples = 4;

    /// <summary>Draws the app icon in memory, antialiased, at size × size pixels.</summary>
    public static HICON Create(int size)
    {
        var pixels = new uint[size * size];
        float radius = size * 0.24f;
        // The viewfinder: corners of a square inset from the tile, arms a third of its side.
        float inset = MathF.Max(3f, size * 0.22f);
        float thick = MathF.Max(1.5f, size * 0.095f);
        float arm = size * 0.2f;
        // The square in the middle.
        float dot = MathF.Max(2f, size * 0.16f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float tile = 0, mark = 0;
                for (int sy = 0; sy < Samples; sy++)
                for (int sx = 0; sx < Samples; sx++)
                {
                    float px = x + (sx + 0.5f) / Samples, py = y + (sy + 0.5f) / Samples;
                    if (!InRoundedRect(px, py, 0, 0, size, size, radius)) continue;
                    tile++;
                    if (IsCorner(px, py, size, inset, thick, arm) || InRoundedRect(px, py, (size - dot) / 2, (size - dot) / 2, (size + dot) / 2, (size + dot) / 2, dot * 0.3f))
                        mark++;
                }
                if (tile == 0) continue;

                float coverage = tile / (Samples * Samples), white = mark / tile;
                // A gentle vertical gradient on the tile.
                uint back = Mix(TopRgb, BottomRgb, (y + 0.5f) / size);
                uint rgb = Mix(back, 0xFFFFFF, white);
                // Icon bitmaps require premultiplied alpha.
                uint a = (uint)(coverage * 255 + 0.5f);
                uint r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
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

    private static bool InRoundedRect(float x, float y, float left, float top, float right, float bottom, float radius)
    {
        if (x < left || x >= right || y < top || y >= bottom) return false;
        float cx = Math.Clamp(x, left + radius, right - radius), cy = Math.Clamp(y, top + radius, bottom - radius);
        float dx = x - cx, dy = y - cy;
        return dx * dx + dy * dy <= radius * radius;
    }

    private static bool IsCorner(float x, float y, float size, float inset, float thick, float arm)
    {
        float lo = inset, hi = size - inset;
        bool onLeft = x >= lo && x < lo + thick, onRight = x >= hi - thick && x < hi;
        bool onTop = y >= lo && y < lo + thick, onBottom = y >= hi - thick && y < hi;
        bool nearLeft = x >= lo && x < lo + arm, nearRight = x >= hi - arm && x < hi;
        bool nearTop = y >= lo && y < lo + arm, nearBottom = y >= hi - arm && y < hi;

        return ((onLeft || onRight) && (nearTop || nearBottom)) ||
               ((onTop || onBottom) && (nearLeft || nearRight));
    }

    private static uint Mix(uint a, uint b, float t)
    {
        uint Channel(int shift)
        {
            float x = (a >> shift) & 0xFF, y = (b >> shift) & 0xFF;
            return (uint)Math.Clamp(MathF.Round(x + (y - x) * t), 0, 255) << shift;
        }
        return Channel(16) | Channel(8) | Channel(0);
    }
}
