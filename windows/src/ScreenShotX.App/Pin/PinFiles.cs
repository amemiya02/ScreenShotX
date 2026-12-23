using Windows.Win32.UI.Controls.Dialogs;

namespace ScreenShotX.App.Pin;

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
