using System.Runtime.InteropServices;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Grabs the current contents of the screen, without the mouse pointer, with GDI: all monitors at
/// the same instant and nothing to keep ready. Why not another way, and that it knows no HDR, is in
/// docs/platform/windows.md.
/// </summary>
internal static unsafe class ScreenGrabber
{
    public static Frame Grab(RectI bounds)
    {
        var frame = Frame.Create(bounds);
        try
        {
            GrabInto(frame, includeLayeredWindows: true);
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
