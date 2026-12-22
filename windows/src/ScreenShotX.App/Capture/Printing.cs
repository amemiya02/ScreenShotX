using System.Buffers;
using Windows.Win32.Storage.Xps;
using Windows.Win32.UI.Controls.Dialogs;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Sends a picture (capture or pin) to a printer (spec 03 §3.3, 04 §4.7): the system's print
/// dialog chooses the printer, then the picture goes on one page, at its natural size or
/// smaller, in the middle (<see cref="PrintLayout"/>).
/// </summary>
internal static unsafe class Printing
{
    /// <summary>
    /// Shows the system's print dialog and returns a device context for the printer chosen, or
    /// nothing when the user cancels. The caller hands it to <see cref="Print"/>.
    /// </summary>
    public static HDC AskPrinter(HWND owner)
    {
        // The self-test must never bring up a dialog, let alone print.
        if (Dialogs.Silent)
        {
            Dialogs.Shown.Add("print dialog");
            return default;
        }
        var dialog = new PRINTDLGW
        {
            lStructSize = (uint)sizeof(PRINTDLGW),
            hwndOwner = owner,
            Flags = PRINTDLGEX_FLAGS.PD_RETURNDC | PRINTDLGEX_FLAGS.PD_NOSELECTION | PRINTDLGEX_FLAGS.PD_NOPAGENUMS |
                    PRINTDLGEX_FLAGS.PD_USEDEVMODECOPIESANDCOLLATE | PRINTDLGEX_FLAGS.PD_HIDEPRINTTOFILE,
            nCopies = 1,
        };
        bool ok = PInvoke.PrintDlg(&dialog);
        if (!dialog.hDevMode.IsNull) PInvoke.GlobalFree(dialog.hDevMode);
        if (!dialog.hDevNames.IsNull) PInvoke.GlobalFree(dialog.hDevNames);
        return ok ? dialog.hDC : default;
    }

    /// <summary>Prints on a worker thread, so a slow printer does not hold the app up. The device context is released there.</summary>
    /// <param name="offerToSave">The picture exists nowhere else: a message about a failure offers to save it.</param>
    public static void PrintInBackground(HDC printer, byte[] bgra, int width, int height, float scale, string label = "Capture succeeded", bool offerToSave = true)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            bool ok = false;
            try
            {
                ok = Print(printer, bgra, width, height, scale, null);
                Log.Info(ok ? $"{label}: printed {width}×{height}" : "Printing failed");
            }
            catch (Exception ex)
            {
                Log.Error("Printing failed", ex);
            }
            // Also when the user cancels the dialog in which a printer that writes files asks for a name.
            if (!ok && offerToSave) Feedback.NotPrinted(() => ImageOutput.SaveElsewhere(bgra, width, height));
        });
    }

    /// <summary>One page with the picture on it. Releases the device context. <paramref name="outputFile"/> sends the job to a file instead of the printer's port.</summary>
    public static bool Print(HDC printer, byte[] bgra, int width, int height, float scale, string? outputFile)
    {
        if (printer.IsNull) return false;
        try
        {
            fixed (char* name = Strings.AppName)
            fixed (char* output = outputFile)
            {
                var document = new DOCINFOW { cbSize = sizeof(DOCINFOW), lpszDocName = name, lpszOutput = output };
                if (PInvoke.StartDoc(printer, &document) <= 0) return false;
            }
            if (PInvoke.StartPage(printer) <= 0)
            {
                PInvoke.AbortDoc(printer);
                return false;
            }
            Render(printer, bgra, width, height, scale,
                PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.HORZRES), PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.VERTRES),
                PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.LOGPIXELSX), PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.LOGPIXELSY));
            bool ok = PInvoke.EndPage(printer) > 0;
            return PInvoke.EndDoc(printer) > 0 && ok;
        }
        finally
        {
            PInvoke.DeleteDC(printer);
        }
    }

    /// <summary>
    /// Draws the picture onto a page: a device context whose origin is the top-left corner of
    /// the printable area. Returns where it went, in the page's own dots.
    /// Bottom-up rows are handed to StretchDIBits so every printer driver accepts them.
    /// </summary>
    /// <param name="scale">Scale factor of the screen the picture came from: 96 × scale of its pixels make an inch.</param>
    public static RectI Render(HDC page, byte[] bgra, int width, int height, float scale, int pageWidth, int pageHeight, int dpiX, int dpiY)
    {
        var place = PrintLayout.Fit(width, height, 96.0 * Math.Max(0.25f, scale), pageWidth, pageHeight, dpiX, dpiY);
        if (place.IsEmpty) return place;

        int rowBytes = checked(width * 4);
        int total = checked(rowBytes * height);
        byte[] rows = ArrayPool<byte>.Shared.Rent(total);
        try
        {
            for (int y = 0; y < height; y++)
                Buffer.BlockCopy(bgra, (height - 1 - y) * rowBytes, rows, y * rowBytes, rowBytes);
            var info = new BITMAPINFO
            {
                bmiHeader =
                {
                    biSize = (uint)sizeof(BITMAPINFOHEADER),
                    biWidth = width,
                    biHeight = height, // bottom-up: accepted by every printer driver
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0, // BI_RGB
                },
            };
            // Averages the pixels when the picture is made smaller, instead of dropping rows and columns.
            PInvoke.SetStretchBltMode(page, STRETCH_BLT_MODE.HALFTONE);
            PInvoke.SetBrushOrgEx(page, 0, 0, null);
            fixed (byte* pixels = rows)
                PInvoke.StretchDIBits(page, place.X, place.Y, place.Width, place.Height, 0, 0, width, height, pixels, &info, DIB_USAGE.DIB_RGB_COLORS, ROP_CODE.SRCCOPY);
            return place;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rows);
        }
    }

    /// <summary>A device context for a printer by its name, without any dialog; nothing when there is no such printer.</summary>
    public static HDC Open(string printerName)
    {
        fixed (char* driver = "WINSPOOL")
        fixed (char* device = printerName)
            return PInvoke.CreateDCW(driver, device, null, null);
    }
}
