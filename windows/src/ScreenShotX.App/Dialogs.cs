using System.Diagnostics;
using Windows.Win32.UI.Controls;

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

    /// <summary>Set by the self-test: which button a question shown while <see cref="Silent"/> gets, by its text; null means none.</summary>
    public static string? SilentChoice { get; set; }

    /// <summary>
    /// A question with buttons that say what they do. Returns the index of the button pressed, or
    /// -1 when the dialog was closed without choosing. The last button is what Esc means.
    /// </summary>
    public static unsafe int Choose(string title, string heading, string text, params string[] buttons)
    {
        if (Silent)
        {
            Shown.Add($"{heading}\n{text}\n[{string.Join("|", buttons)}]");
            return SilentChoice is null ? -1 : Array.IndexOf(buttons, SilentChoice);
        }

        const int firstId = 100;
        var native = stackalloc TASKDIALOG_BUTTON[buttons.Length];
        var pinned = new System.Runtime.InteropServices.GCHandle[buttons.Length];
        try
        {
            for (int i = 0; i < buttons.Length; i++)
            {
                pinned[i] = System.Runtime.InteropServices.GCHandle.Alloc(buttons[i], System.Runtime.InteropServices.GCHandleType.Pinned);
                native[i] = new TASKDIALOG_BUTTON { nButtonID = firstId + i, pszButtonText = (char*)pinned[i].AddrOfPinnedObject() };
            }
            fixed (char* windowTitle = title, instruction = heading, content = text)
            {
                var config = new TASKDIALOGCONFIG
                {
                    cbSize = (uint)sizeof(TASKDIALOGCONFIG),
                    dwFlags = TASKDIALOG_FLAGS.TDF_ALLOW_DIALOG_CANCELLATION | TASKDIALOG_FLAGS.TDF_SIZE_TO_CONTENT,
                    pszWindowTitle = windowTitle,
                    pszMainInstruction = instruction,
                    pszContent = content,
                    cButtons = (uint)buttons.Length,
                    pButtons = native,
                    nDefaultButton = firstId,
                    pfCallback = &BringForward,
                };
                int pressed = 0;
                if (PInvoke.TaskDialogIndirect(&config, &pressed, null, null).Failed) return -1;
                return pressed >= firstId && pressed < firstId + buttons.Length ? pressed - firstId : -1;
            }
        }
        finally
        {
            foreach (var handle in pinned)
                if (handle.IsAllocated) handle.Free();
        }
    }

    // Without a visible owner the dialog would open behind whatever the user is working in.
    [System.Runtime.InteropServices.UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    private static HRESULT BringForward(HWND dialog, uint notification, WPARAM wParam, LPARAM lParam, nint data)
    {
        const uint created = 0; // TDN_CREATED
        if (notification == created)
        {
            PInvoke.SetWindowPos(dialog, HWND.HWND_TOPMOST, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE);
            PInvoke.SetForegroundWindow(dialog);
        }
        return default;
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
