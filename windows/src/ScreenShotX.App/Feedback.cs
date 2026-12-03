namespace ScreenShotX.App;

/// <summary>
/// What the user hears and sees after an output (spec 05 §5.1): a sound when a capture is
/// copied, a sound and a notification after a quick save. The sound is the system's default
/// sound, whatever the user has chosen for it; the app ships no sound files.
/// </summary>
internal static class Feedback
{
    private const uint SystemDefaultSound = 0; // MB_OK

    /// <summary>
    /// Shows a tray notification; set by the resident part of the app and callable from any
    /// thread. The last argument runs when the notification is clicked.
    /// </summary>
    public static Action<string, string, bool, Action?>? Notifier { get; set; }

    /// <summary>Set by the self-test: sounds are counted, not played.</summary>
    public static bool Mute { get; set; }

    public static int SoundsPlayed { get; private set; }

    /// <summary>A capture was put on the clipboard.</summary>
    public static void CaptureCopied()
    {
        if (AppSettings.Current.PlaySoundOnCopy) PlaySound();
    }

    /// <summary>A quick save finished. May be called from a worker thread.</summary>
    /// <param name="path">The file written, or null when writing failed.</param>
    public static void QuickSaved(string? path)
    {
        var settings = AppSettings.Current;
        if (path is null)
        {
            // A failure is always reported, never only logged.
            Notifier?.Invoke(Strings.QuickSaveFailedTitle, Strings.QuickSaveFailed, true, null);
            return;
        }
        if (settings.PlaySoundOnQuickSave) PlaySound();
        if (settings.QuickSaveNotification)
            Notifier?.Invoke(Strings.QuickSavedTitle, path, false, () => Dialogs.Reveal(path));
    }

    private static void PlaySound()
    {
        SoundsPlayed++;
        if (!Mute) PInvoke.MessageBeep((MESSAGEBOX_STYLE)SystemDefaultSound);
    }
}
