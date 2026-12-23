using Windows.Win32.UI.Controls.Dialogs;

namespace ScreenShotX.App;

/// <summary>
/// Writing images to files (spec 05 §5.3, §5.5): the save dialog, quick save, automatic saving
/// and the file name. The template's extension chooses the format. Encoding and disk access
/// happen off the UI thread.
/// </summary>
internal static unsafe class ImageOutput
{
    public static string QuickSaveDirectory => AppSettings.Folder(AppSettings.Current.QuickSaveFolder);

    /// <summary>File name from the template in the settings, extension included.</summary>
    /// <param name="windowTitle">Title of the window that was active when the capture started.</param>
    public static string DefaultFileName(DateTime now, string? windowTitle) =>
        FileNameTemplate.Render(AppSettings.Current.FileNameTemplate, now, windowTitle);

    /// <summary>Saves a copy of a successful capture if the user turned automatic saving on.</summary>
    public static void AutoSave(byte[] bgra, int width, int height, string? windowTitle)
    {
        var settings = AppSettings.Current;
        if (!settings.AutoSave) return;
        SaveInBackground(Path.Combine(AppSettings.Folder(settings.AutoSaveFolder), DefaultFileName(DateTime.Now, windowTitle)),
            bgra, width, height, "Auto-saved", unique: true, done: Reported(bgra, width, height));
    }

    public static void QuickSave(byte[] bgra, int width, int height, string? windowTitle, bool keepAlpha = false) =>
        SaveInBackground(Path.Combine(QuickSaveDirectory, DefaultFileName(DateTime.Now, windowTitle)),
            bgra, width, height, "Capture succeeded: quick-saved", keepAlpha, unique: true,
            done: path => Feedback.QuickSaved(path, () => SaveElsewhere(bgra, width, height, keepAlpha)));

    /// <summary>Saves where the user or a command said. A failure is reported.</summary>
    public static void Save(string path, byte[] bgra, int width, int height, string what = "Capture succeeded: saved", bool keepAlpha = false) =>
        SaveInBackground(path, bgra, width, height, what, keepAlpha, done: Reported(bgra, width, height, keepAlpha));

    // The message holds on to the picture: a click on it asks for another place.
    private static Action<string?> Reported(byte[] bgra, int width, int height, bool keepAlpha = false) => written =>
    {
        if (written is null) Feedback.NotSaved(() => SaveElsewhere(bgra, width, height, keepAlpha));
    };

    public static void SaveElsewhere(byte[] bgra, int width, int height, bool keepAlpha = false)
    {
        if (AskSavePath(default, null) is { } path) Save(path, bgra, width, height, keepAlpha: keepAlpha);
    }

    /// <summary>Whether a file can be written there now. Leaves nothing behind but the folder.</summary>
    public static bool CanWrite(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var options = File.Exists(path) ? FileOptions.None : FileOptions.DeleteOnClose;
            new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read, 1, options).Dispose();
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("A file cannot be written", ex);
            return false;
        }
    }

    /// <param name="keepAlpha">The picture has transparency, to be kept where the format can.</param>
    /// <param name="unique">Add " (2)", " (3)" … instead of overwriting a file of the same name.</param>
    /// <param name="done">Called on the worker thread with the file written, or null when writing failed.</param>
    public static void SaveInBackground(string path, byte[] bgra, int width, int height, string what, bool keepAlpha = false, bool unique = false, Action<string?>? done = null)
    {
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                string target = ImageCodec.Save(path, bgra, width, height, keepAlpha, AppSettings.Current.ImageQuality, unique);
                // The path can contain the user name; the log only notes that a file was written.
                Log.Info($"{what} {width}×{height}");
                done?.Invoke(target);
            }
            catch (Exception ex)
            {
                Log.Error("Saving the image failed", ex);
                done?.Invoke(null);
            }
        });
    }

    /// <summary>Shows the system save dialog. Returns null if the user cancels.</summary>
    public static string? AskSavePath(HWND owner, string? windowTitle)
    {
        const int capacity = 1024;
        char* buffer = stackalloc char[capacity];
        string name = DefaultFileName(DateTime.Now, windowTitle);
        // The format chosen at the last manual save wins over the template's (spec 05 §5.3).
        var settings = AppSettings.Current;
        if (settings.RememberLastExtension && SaveFormat(settings.LastExtension) is { } last && SaveFormat(FileNameTemplate.ExtensionOf(name)) != last)
            name = Path.ChangeExtension(name, last);
        name.AsSpan(0, Math.Min(name.Length, capacity - 1)).CopyTo(new Span<char>(buffer, capacity - 1));
        buffer[Math.Min(name.Length, capacity - 1)] = '\0';

        // The filter shown first matches the template's extension.
        uint filterIndex = FileNameTemplate.ExtensionOf(name) switch
        {
            "jpg" or "jpeg" => 2u,
            "bmp" => 3u,
            _ => 1u,
        };
        fixed (char* filter = "PNG\0*.png\0JPEG\0*.jpg;*.jpeg\0BMP\0*.bmp\0\0")
        fixed (char* extension = "png")
        fixed (char* directory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures))
        {
            var dialog = new OPENFILENAMEW
            {
                lStructSize = (uint)sizeof(OPENFILENAMEW),
                hwndOwner = owner,
                lpstrFilter = filter,
                nFilterIndex = filterIndex,
                lpstrFile = buffer,
                nMaxFile = capacity,
                lpstrDefExt = extension,
                lpstrInitialDir = directory,
                Flags = OPEN_FILENAME_FLAGS.OFN_OVERWRITEPROMPT | OPEN_FILENAME_FLAGS.OFN_PATHMUSTEXIST |
                        OPEN_FILENAME_FLAGS.OFN_NOCHANGEDIR | OPEN_FILENAME_FLAGS.OFN_EXPLORER,
            };
            if (!PInvoke.GetSaveFileName(ref dialog)) return null;
            string chosen = new(buffer);
            RememberFormat(chosen);
            return chosen;
        }
    }

    /// <summary>The format a file extension stands for in the save dialog: "png", "jpg" or "bmp"; null for anything else.</summary>
    public static string? SaveFormat(string? extension) => extension?.TrimStart('.').ToLowerInvariant() switch
    {
        "png" => "png",
        "jpg" or "jpeg" => "jpg",
        "bmp" => "bmp",
        _ => null,
    };

    /// <summary>Keeps the format of a file the user just chose to save, for the next save dialog.</summary>
    public static void RememberFormat(string chosenPath)
    {
        var settings = AppSettings.Current;
        if (!settings.RememberLastExtension || SaveFormat(Path.GetExtension(chosenPath)) is not { } format || format == settings.LastExtension) return;
        settings.LastExtension = format;
        // A settings file that cannot be written is reported where the user changes settings; here the choice just lasts until exit.
        AppSettings.Save();
    }
}
