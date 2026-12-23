using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Capture;

/// <summary>Process-wide shared Direct2D and DirectWrite factories. Used only on the UI thread.</summary>
internal static unsafe class Graphics
{
    private static ID2D1Factory* _d2d;
    private static IDWriteFactory* _dwrite;

    public static ID2D1Factory* D2D
    {
        get
        {
            if (_d2d is null)
            {
                PInvoke.D2D1CreateFactory(D2D1_FACTORY_TYPE.D2D1_FACTORY_TYPE_SINGLE_THREADED,
                    in ID2D1Factory.IID_Guid, null, out void* factory).ThrowOnFailure();
                _d2d = (ID2D1Factory*)factory;
            }
            return _d2d;
        }
    }

    public static IDWriteFactory* DWrite
    {
        get
        {
            if (_dwrite is null)
            {
                Guid iid = IDWriteFactory.IID_Guid;
                void* factory;
                PInvoke.DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, &iid, &factory).ThrowOnFailure();
                _dwrite = (IDWriteFactory*)factory;
            }
            return _dwrite;
        }
    }

    public static D2D1_COLOR_F Color(uint rgb, float alpha = 1f) => new()
    {
        r = ((rgb >> 16) & 0xFF) / 255f,
        g = ((rgb >> 8) & 0xFF) / 255f,
        b = (rgb & 0xFF) / 255f,
        a = alpha,
    };

    public static D2D_RECT_F Rect(float left, float top, float right, float bottom) =>
        new() { left = left, top = top, right = right, bottom = bottom };

    public static D2D_MATRIX_3X2_F Translation(float dx, float dy) => Transform(1, dx, dy);

    public static D2D_MATRIX_3X2_F Identity => Transform(1, 0, 0);

    /// <summary>Makes everything larger by scale, then moves it.</summary>
    public static D2D_MATRIX_3X2_F Transform(float scale, float dx, float dy)
    {
        var m = new D2D_MATRIX_3X2_F();
        m.Anonymous.Anonymous1.m11 = scale;
        m.Anonymous.Anonymous1.m22 = scale;
        m.Anonymous.Anonymous1.dx = dx;
        m.Anonymous.Anonymous1.dy = dy;
        return m;
    }

    /// <summary>0xRRGGBB as Windows counts colours, 0x00BBGGRR, and the other way round.</summary>
    public static uint Swap(uint rgb) => ((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF);

    // Pixels grabbed from the screen have alpha 0; treat them as opaque.
    private static D2D1_PIXEL_FORMAT OpaqueBgra => new()
    {
        format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
        alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE,
    };

    public static D2D1_BITMAP_PROPERTIES OpaqueBitmap => new() { pixelFormat = OpaqueBgra, dpiX = 96, dpiY = 96 };

    /// <summary>One unit is one pixel.</summary>
    public static D2D1_RENDER_TARGET_PROPERTIES OpaqueTarget(D2D1_RENDER_TARGET_TYPE type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT) =>
        new() { type = type, pixelFormat = OpaqueBgra, dpiX = 96, dpiY = 96 };

    /// <summary>A brush that paints a bitmap at its place, its edges drawn out beyond it.</summary>
    public static ID2D1BitmapBrush* BitmapBrush(ID2D1RenderTarget* target, ID2D1Bitmap* bitmap, D2D_MATRIX_3X2_F transform, bool smooth)
    {
        var bitmapProps = new D2D1_BITMAP_BRUSH_PROPERTIES
        {
            extendModeX = D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            extendModeY = D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            interpolationMode = smooth ? D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR : D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR,
        };
        var brushProps = new D2D1_BRUSH_PROPERTIES { opacity = 1f, transform = transform };
        ID2D1BitmapBrush* brush;
        target->CreateBitmapBrush(bitmap, &bitmapProps, &brushProps, &brush);
        return brush;
    }

    /// <param name="dashes">Lengths of lines and gaps in multiples of the stroke width; none for a solid line.</param>
    public static ID2D1StrokeStyle* StrokeStyle(D2D1_CAP_STYLE cap, D2D1_LINE_JOIN join, params ReadOnlySpan<float> dashes)
    {
        var style = new D2D1_STROKE_STYLE_PROPERTIES
        {
            startCap = cap,
            endCap = cap,
            dashCap = cap,
            lineJoin = join,
            miterLimit = 10f,
            dashStyle = dashes.Length > 0 ? D2D1_DASH_STYLE.D2D1_DASH_STYLE_CUSTOM : D2D1_DASH_STYLE.D2D1_DASH_STYLE_SOLID,
        };
        ID2D1StrokeStyle* created;
        fixed (float* d = dashes)
            D2D->CreateStrokeStyle(&style, dashes.Length > 0 ? d : null, (uint)dashes.Length, &created);
        return created;
    }
}
