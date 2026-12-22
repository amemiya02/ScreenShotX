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
        try
        {
            GrabInto(frame, includeLayeredWindows);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }

    /// <summary>Takes the screen under an existing frame again, for a region that is looked at many times (spec 01 §1.15).</summary>
    public static void GrabInto(Frame frame, bool includeLayeredWindows)
    {
        var bounds = frame.Bounds;
        var screen = PInvoke.GetDC(default);
        try
        {
            // CAPTUREBLT makes layered windows (including our own pins) show up in the frame too.
            if (!PInvoke.BitBlt(frame.DC, 0, 0, bounds.Width, bounds.Height, screen, bounds.Left, bounds.Top,
                    includeLayeredWindows ? ROP_CODE.SRCCOPY | ROP_CODE.CAPTUREBLT : ROP_CODE.SRCCOPY))
                throw new InvalidOperationException($"BitBlt screen grab failed, error code {Marshal.GetLastPInvokeError()}");
            PInvoke.GdiFlush();
        }
        finally
        {
            _ = PInvoke.ReleaseDC(default, screen);
        }
    }
}
