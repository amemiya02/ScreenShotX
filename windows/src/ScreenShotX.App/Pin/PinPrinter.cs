using Windows.Win32.Storage.Xps;
using Windows.Win32.UI.Controls.Dialogs;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Prints a pin (spec 03 §3.3, §3.9): the system's print dialog, then the picture on one page,
/// placed by <see cref="PrintLayout.Fit"/>.
/// </summary>
internal static unsafe class PinPrinter
{
    /// <summary>
    /// Asks which printer to use and returns its device context, or none when the user cancels.
    /// The self-test answers for the user, so that it never prints.
    /// </summary>
    public static Func<HWND, HDC>? ChoosePrinter { get; set; }

    /// <summary>Returns true when the page went to the printer.</summary>
    public static bool Print(HWND owner, byte[] bgra, int width, int height, float scale)
    {
        HDC printer = ChoosePrinter is { } choose ? choose(owner) : Ask(owner);
        if (printer.IsNull) return false;
        try
        {
            fixed (char* name = Strings.AppName)
            {
                var document = new DOCINFOW { cbSize = sizeof(DOCINFOW), lpszDocName = name };
                if (PInvoke.StartDoc(printer, &document) <= 0)
                {
                    Log.Warn("Printing a pin failed: the print job could not be started");
                    return false;
                }
            }
            if (PInvoke.StartPage(printer) <= 0)
            {
                PInvoke.AbortDoc(printer);
                Log.Warn("Printing a pin failed: no page could be started");
                return false;
            }
            var area = Draw(printer,
                PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.HORZRES), PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.VERTRES),
                PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.LOGPIXELSX), PInvoke.GetDeviceCaps(printer, GET_DEVICE_CAPS_INDEX.LOGPIXELSY),
                bgra, width, height, scale);
            PInvoke.EndPage(printer);
            PInvoke.EndDoc(printer);
            Log.Info($"Pin printed {width}×{height} as {area.Width}×{area.Height} dots");
            return true;
        }
        finally
        {
            PInvoke.DeleteDC(printer);
        }
    }

    /// <summary>
    /// Draws the picture onto a page of the given size and resolution, scaled as the layout
    /// says. Returns where it went. Works on any device context, a printer's or one in memory.
    /// </summary>
    public static RectI Draw(HDC page, int pageWidth, int pageHeight, int dotsPerInchX, int dotsPerInchY, byte[] bgra, int width, int height, float scale)
    {
        var area = PrintLayout.Fit(width, height, 96.0 * scale, pageWidth, pageHeight, dotsPerInchX, dotsPerInchY);
        if (area.IsEmpty) return area;

        // Bottom-up rows: the form every printer driver takes.
        int rowBytes = width * 4;
        var rows = new byte[bgra.Length];
        for (int y = 0; y < height; y++)
            Buffer.BlockCopy(bgra, (height - 1 - y) * rowBytes, rows, y * rowBytes, rowBytes);
        var info = new BITMAPINFO
        {
            bmiHeader =
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = width,
                biHeight = height,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0, // BI_RGB
            },
        };
        PInvoke.SetStretchBltMode(page, STRETCH_BLT_MODE.HALFTONE);
        PInvoke.SetBrushOrgEx(page, 0, 0, null);
        fixed (byte* bits = rows)
            PInvoke.StretchDIBits(page, area.X, area.Y, area.Width, area.Height, 0, 0, width, height, bits, &info, DIB_USAGE.DIB_RGB_COLORS, ROP_CODE.SRCCOPY);
        return area;
    }

    private static HDC Ask(HWND owner)
    {
        var dialog = new PRINTDLGW
        {
            lStructSize = (uint)sizeof(PRINTDLGW),
            hwndOwner = owner,
            Flags = PRINTDLGEX_FLAGS.PD_RETURNDC | PRINTDLGEX_FLAGS.PD_NOPAGENUMS | PRINTDLGEX_FLAGS.PD_NOSELECTION | PRINTDLGEX_FLAGS.PD_USEDEVMODECOPIESANDCOLLATE,
        };
        if (!PInvoke.PrintDlg(&dialog)) return default;
        // The dialog hands over two blocks describing the printer; only the device context is used.
        if (!dialog.hDevMode.IsNull) PInvoke.GlobalFree(dialog.hDevMode);
        if (!dialog.hDevNames.IsNull) PInvoke.GlobalFree(dialog.hDevNames);
        return dialog.hDC;
    }
}

/// <summary>The file dialog of the pin's "Replace by file…".</summary>
internal static unsafe class PinFiles
{
    /// <summary>Asks for an image file. Returns null if the user cancels.</summary>
    public static string? AskImageFile(HWND owner)
    {
        const int capacity = 1024;
        char* buffer = stackalloc char[capacity];
        buffer[0] = '\0';
        fixed (char* filter = Strings.PinFileFilter + "\0*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.webp;*.tif;*.tiff;*.ico\0*.*\0*.*\0\0")
        fixed (char* directory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
        {
            var dialog = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = owner,
                lpstrFilter = filter,
                nFilterIndex = 1,
                lpstrFile = buffer,
                nMaxFile = capacity,
                lpstrInitialDir = directory,
                Flags = OPEN_FILENAME_FLAGS.OFN_FILEMUSTEXIST | OPEN_FILENAME_FLAGS.OFN_PATHMUSTEXIST |
                        OPEN_FILENAME_FLAGS.OFN_NOCHANGEDIR | OPEN_FILENAME_FLAGS.OFN_EXPLORER | OPEN_FILENAME_FLAGS.OFN_HIDEREADONLY,
            };
            return PInvoke.GetOpenFileName(ref dialog) ? new string(buffer) : null;
        }
    }
}
