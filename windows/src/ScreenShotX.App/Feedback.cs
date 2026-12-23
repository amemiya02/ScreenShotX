namespace ScreenShotX.App;

/// <summary>
/// What the user hears and sees after an output (spec 05 §5.1): a sound when a capture is
/// copied, a sound and a notification after a quick save. The sound is the system's default
/// sound, whatever the user has chosen for it; the app ships no sound files.
/// </summary>
internal static partial class Feedback
{
    private const uint SystemDefaultSound = 0; // MB_OK

    /// <summary>
    /// Shows a tray notification; set by the resident part of the app and callable from any
    /// thread. The last argument runs when the notification is clicked.
    /// </summary>
    public static Action<string, string, bool, Action?>? Notifier { get; set; }

    /// <summary>A capture was put on the clipboard.</summary>
    public static void CaptureCopied()
    {
        if (AppSettings.Current.PlaySoundOnCopy) PlaySound();
    }

    /// <summary>A quick save finished. May be called from a worker thread.</summary>
    /// <param name="path">The file written, or null when writing failed.</param>
    /// <param name="saveElsewhere">Runs when the message about a failure is clicked.</param>
    public static void QuickSaved(string? path, Action? saveElsewhere = null)
    {
        var settings = AppSettings.Current;
        if (path is null)
        {
            // A failure is always reported, never only logged.
            Notifier?.Invoke(Strings.QuickSaveFailedTitle, Strings.QuickSaveFailed, true, saveElsewhere);
            return;
        }
        if (settings.PlaySoundOnQuickSave) PlaySound();
        if (settings.QuickSaveNotification)
            Notifier?.Invoke(Strings.QuickSavedTitle, path, false, () => Dialogs.Reveal(path));
    }

    /// <summary>A picture could not be written to a file. May be called from a worker thread.</summary>
    /// <param name="saveElsewhere">Runs when the message is clicked.</param>
    public static void NotSaved(Action saveElsewhere) => Notifier?.Invoke(Strings.NotSavedTitle, Strings.NotSaved, true, saveElsewhere);

    /// <summary>Nothing went to the clipboard: another program holds it. May be called from a worker thread.</summary>
    /// <param name="saveElsewhere">Runs when the message is clicked, for content that would otherwise be lost; null when the user can simply copy again.</param>
    public static void NotCopied(Action? saveElsewhere = null) =>
        Notifier?.Invoke(Strings.NotCopiedTitle, saveElsewhere is null ? Strings.NotCopied : Strings.NotCopiedSave, true, saveElsewhere);

    /// <summary>The same for recognized text, which took a while to get.</summary>
    /// <param name="again">Runs when the message is clicked.</param>
    public static void TextNotCopied(Action again) => Notifier?.Invoke(Strings.NotCopiedTitle, Strings.NotCopiedAgain, true, again);

    /// <summary>The same for a picture that could not be printed.</summary>
    public static void NotPrinted(Action saveElsewhere) => Notifier?.Invoke(Strings.NotPrintedTitle, Strings.NotPrinted, true, saveElsewhere);

    private static void PlaySound()
    {
        bool muted = false;
        Intercept(ref muted);
        if (!muted) PInvoke.MessageBeep((MESSAGEBOX_STYLE)SystemDefaultSound);
    }

    static partial void Intercept(ref bool muted);
}
