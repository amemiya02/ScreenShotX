using System.Diagnostics;

namespace ScreenShotX.App;

/// <summary>Message boxes, and opening things in the user's own programs.</summary>
internal static class Dialogs
{
    /// <summary>Set by the self-test: nothing is shown or opened, it is only recorded in <see cref="Shown"/>.</summary>
    public static bool Silent { get; set; }

    public static List<string> Shown { get; } = new();

    public static void Info(HWND owner, string title, string text) => Show(owner, title, text, MESSAGEBOX_STYLE.MB_ICONINFORMATION);

    public static void Warn(HWND owner, string title, string text) => Show(owner, title, text, MESSAGEBOX_STYLE.MB_ICONWARNING);

    /// <summary>A yes / no question. False when nobody can be asked.</summary>
    public static bool Ask(HWND owner, string title, string text) =>
        Show(owner, title, text, MESSAGEBOX_STYLE.MB_ICONQUESTION | MESSAGEBOX_STYLE.MB_YESNO) == MESSAGEBOX_RESULT.IDYES;

    private static MESSAGEBOX_RESULT Show(HWND owner, string title, string text, MESSAGEBOX_STYLE style)
    {
        if (Silent)
        {
            Shown.Add(text);
            return MESSAGEBOX_RESULT.IDNO;
        }
        // Without a visible owner the box would open behind whatever the user is working in.
        if (owner.IsNull) style |= MESSAGEBOX_STYLE.MB_TOPMOST | MESSAGEBOX_STYLE.MB_SETFOREGROUND;
        return PInvoke.MessageBox(owner, text, title, style);
    }

    /// <summary>Opens a web page, a file or a folder with the program the user has chosen for it.</summary>
    public static void Open(string target)
    {
        if (Silent)
        {
            Shown.Add("open " + target);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            // The target can contain the user name; the log only says that it failed.
            Log.Warn($"Could not open a page, file or folder: {ex.GetType().Name}");
        }
    }

    /// <summary>Opens the folder a file is in, with the file selected.</summary>
    public static void Reveal(string file)
    {
        if (Silent)
        {
            Shown.Add("reveal " + file);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not open the folder: {ex.GetType().Name}");
        }
    }
}
