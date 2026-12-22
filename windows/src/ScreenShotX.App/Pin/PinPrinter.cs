using ScreenShotX.App.Capture;
using Windows.Win32.UI.Controls.Dialogs;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Prints a pin (spec 03 §3.3, §3.9) by delegating to <see cref="Printing"/>.
/// </summary>
internal static unsafe class PinPrinter
{
    /// <summary>
    /// Asks which printer to use and returns its device context, or none when the user cancels.
    /// The self-test answers for the user, so that it never prints.
    /// </summary>
    public static Func<HWND, HDC>? ChoosePrinter { get; set; }

    /// <summary>Returns true when the print job was queued or sent to the printer.</summary>
    public static bool Print(HWND owner, byte[] bgra, int width, int height, float scale)
    {
        HDC printer = ChoosePrinter is { } choose ? choose(owner) : Printing.AskPrinter(owner);
        if (printer.IsNull) return false;
        Printing.PrintInBackground(printer, bgra, width, height, scale, "Pin printed", offerToSave: false);
        return true;
    }

    public static RectI Draw(HDC page, int pageWidth, int pageHeight, int dotsPerInchX, int dotsPerInchY, byte[] bgra, int width, int height, float scale) =>
        Printing.Render(page, bgra, width, height, scale, pageWidth, pageHeight, dotsPerInchX, dotsPerInchY);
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
