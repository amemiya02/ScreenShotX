using System.Runtime.InteropServices;

namespace ScreenShotX.App.Capture;

/// <summary>
/// A frozen frame of the screen: 32-bit BGRA, top-down, physical pixels. Bounds is the area of the
/// virtual screen it covers.
/// The pixels are owned by a GDI DIB section; Dispose when done.
/// </summary>
internal sealed unsafe class Frame : IDisposable
{
    private HDC _dc;
    private HBITMAP _bitmap;
    private HGDIOBJ _oldBitmap;

    private Frame(HDC dc, HBITMAP bitmap, HGDIOBJ oldBitmap, byte* pixels, RectI bounds)
    {
        _dc = dc;
        _bitmap = bitmap;
        _oldBitmap = oldBitmap;
        Pixels = pixels;
        Bounds = bounds;
    }

    public byte* Pixels { get; private set; }
    public RectI Bounds { get; }
    public int Width => Bounds.Width;
    public int Height => Bounds.Height;
    public int Stride => Bounds.Width * 4;

    /// <summary>Memory DC with this frame selected into it; usable directly as a BitBlt source or destination.</summary>
    public HDC DC => _dc;

    public static Frame Create(RectI bounds)
    {
        var dc = PInvoke.CreateCompatibleDC(default);
        var info = new BITMAPINFO
        {
            bmiHeader =
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = bounds.Width,
                biHeight = -bounds.Height, // negative means top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            },
        };
        var bitmap = PInvoke.CreateDIBSection(dc, &info, DIB_USAGE.DIB_RGB_COLORS, out void* bits, default, 0);
        if (bitmap.IsNull || bits is null)
        {
            int error = Marshal.GetLastPInvokeError();
            PInvoke.DeleteDC(dc);
            throw new InvalidOperationException($"CreateDIBSection {bounds.Width}×{bounds.Height} failed, error code {error}");
        }
        var old = PInvoke.SelectObject(dc, bitmap);
        return new Frame(dc, bitmap, old, (byte*)bits, bounds);
    }

    /// <summary>Pointer to the pixel at rect's top-left corner. rect is in virtual screen coordinates and must lie within the frame.</summary>
    public byte* PixelsAt(RectI rect) =>
        Pixels + (long)(rect.Top - Bounds.Top) * Stride + (long)(rect.Left - Bounds.Left) * 4;

    /// <summary>
    /// Copies the rect area into a standalone block of BGRA pixels, with alpha forced to opaque.
    /// Pixels grabbed from the screen have alpha 0; handed to other programs as-is they would be treated as fully transparent.
    /// </summary>
    public byte[] CopyOpaque(RectI rect)
    {
        rect = rect.Intersect(Bounds);
        var result = new byte[(long)rect.Width * rect.Height * 4];
        fixed (byte* dst = result)
        {
            int rowBytes = rect.Width * 4;
            byte* src = PixelsAt(rect);
            for (int y = 0; y < rect.Height; y++)
            {
                uint* s = (uint*)(src + (long)y * Stride);
                uint* d = (uint*)(dst + (long)y * rowBytes);
                for (int x = 0; x < rect.Width; x++) d[x] = s[x] | 0xFF000000;
            }
        }
        return result;
    }

    /// <summary>Draws a top-down BGRA image into the frame at area (same coordinates as Bounds). The part outside the frame is dropped.</summary>
    public void Draw(byte[] bgra, RectI area)
    {
        var visible = area.Intersect(Bounds);
        if (visible.IsEmpty) return;
        fixed (byte* src = bgra)
        {
            for (int y = visible.Top; y < visible.Bottom; y++)
            {
                byte* from = src + ((long)(y - area.Top) * area.Width + (visible.Left - area.Left)) * 4;
                byte* to = Pixels + (long)(y - Bounds.Top) * Stride + (long)(visible.Left - Bounds.Left) * 4;
                Buffer.MemoryCopy(from, to, visible.Width * 4L, visible.Width * 4L);
            }
        }
    }

    public void Dispose()
    {
        if (_dc.IsNull) return;
        PInvoke.SelectObject(_dc, _oldBitmap);
        PInvoke.DeleteObject(_bitmap);
        PInvoke.DeleteDC(_dc);
        _dc = default;
        _bitmap = default;
        Pixels = null;
    }
}
