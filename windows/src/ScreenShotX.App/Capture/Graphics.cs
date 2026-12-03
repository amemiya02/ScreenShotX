using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;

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
}
