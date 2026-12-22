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

    /// <summary>The same for a picture that could not be printed.</summary>
    public static void NotPrinted(Action saveElsewhere) => Notifier?.Invoke(Strings.NotPrintedTitle, Strings.NotPrinted, true, saveElsewhere);

    private static void PlaySound()
    {
        SoundsPlayed++;
        string? file = ChosenSound(AppSettings.Current.SoundFile);
        LastSound = file;
        if (Mute) return;
        // SND_FILENAME | SND_ASYNC | SND_NODEFAULT: the file and nothing else, without waiting for it to end.
        if (file is not null && PInvoke.PlaySound(file, default, (Windows.Win32.Media.Audio.SND_FLAGS)(0x00020000 | 0x0001 | 0x0002))) return;
        PInvoke.MessageBeep((MESSAGEBOX_STYLE)SystemDefaultSound);
    }

    /// <summary>The file last chosen for a sound; null when it was the system's default sound.</summary>
    public static string? LastSound { get; private set; }

    /// <summary>
    /// The sound file of the settings (spec 05 §5.1), when it is one that can be played: a
    /// <c>.wav</c> file that exists. Otherwise null, and the system's default sound is used.
    /// </summary>
    public static string? ChosenSound(string setting)
    {
        if (string.IsNullOrWhiteSpace(setting)) return null;
        try
        {
            string file = AppSettings.Folder(setting);
            // A file on this computer only: a network path would be a connection the user did not ask for.
            if (!Path.IsPathFullyQualified(file) || file.StartsWith(@"\\", StringComparison.Ordinal) || file.StartsWith("//", StringComparison.Ordinal)) return null;
            return file.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? file : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
