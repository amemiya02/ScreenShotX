using System.Runtime.InteropServices;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Grabs the current contents of the screen. For now this uses GDI to copy the whole virtual screen
/// out of the screen DC in one go: no warm-up needed, all monitors are frozen at the same instant,
/// and the result does not include the mouse pointer.
/// For the rationale behind this choice and its known limitation (HDR), see docs/platform/windows.md.
/// </summary>
internal static unsafe class ScreenGrabber
{
    public static Frame Grab(RectI bounds, bool includeLayeredWindows = true)
    {
        var frame = Frame.Create(bounds);
        var screen = PInvoke.GetDC(default);
        try
        {
            // CAPTUREBLT makes layered windows (including our own pins) show up in the frame too.
            if (!PInvoke.BitBlt(frame.DC, 0, 0, bounds.Width, bounds.Height, screen, bounds.Left, bounds.Top,
                    includeLayeredWindows ? ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT : ROP_CODE.SRCCOPY))
            {
                int error = Marshal.GetLastPInvokeError();
                frame.Dispose();
                throw new InvalidOperationException($"BitBlt screen grab failed, error code {error}");
            }
            PInvoke.GdiFlush();
            return frame;
        }
        finally
        {
            _ = PInvoke.ReleaseDC(default, screen);
        }
    }
}
