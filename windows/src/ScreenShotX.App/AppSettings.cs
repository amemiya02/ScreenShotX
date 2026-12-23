using System.Text.Json;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App;

/// <summary>
/// The settings in effect and the file they come from (spec 05 §5.2, §5.5):
/// %APPDATA%\ScreenShotX\settings.json unless another path was given at startup.
/// </summary>
internal static class AppSettings
{
    private static FileSystemWatcher? _watcher;

    // What the file held when it was last read or written. With it, what this run changed and what
    // somebody changed in the file are told apart, so neither is lost.
    private const string NoSettings = "{}";
    private static string _known = NoSettings;

    public static Settings Current { get; private set; } = new();

    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Strings.AppName);

    public static string FilePath { get; private set; } = Path.Combine(DataDirectory, "settings.json");

    /// <summary>True when the settings file was named at startup (<c>--config</c>) instead of being the standard one.</summary>
    public static bool IsCustomPath { get; private set; }

    /// <summary>
    /// Why the file could not be read the last time, or null: a <see cref="JsonException"/> when it
    /// was not understood. It is then left as it is (spec 05 §5.5) until it can be read again.
    /// </summary>
    public static Exception? ReadError { get; private set; }

    /// <summary>A change somebody else made to the file was found while saving and is now in effect too.</summary>
    public static event Action? TakenOver;

    /// <summary>Reads the settings file at the start. No file means the defaults.</summary>
    /// <returns>False if there is a file but it could not be read; <see cref="ReadError"/> says why.</returns>
    public static bool Load(string? path = null)
    {
        if (path is not null)
        {
            FilePath = Path.GetFullPath(path);
            IsCustomPath = true;
        }
        (_known, Current) = (NoSettings, new Settings());
        ReloadIfChanged();
        return ReadError is null;
    }

    /// <summary>
    /// Takes over what changed in the file since it was last read or written; a change of this run
    /// that could not be saved stays. Returns true if new settings are now in effect.
    /// </summary>
    public static bool ReloadIfChanged()
    {
        if (Read() is not { } file || file.Text == _known) return false;
        Replace(Current.WithChanges(Settings.FromJson(_known), file.Settings));
        _known = file.Text;
        return true;
    }

    /// <summary>Writes the settings. Returns false if that is not possible; the caller must tell the user (spec 05 §5.1).</summary>
    public static bool Save()
    {
        if (Read() is not { } file) return false;
        bool foreign = file.Text != _known;
        if (foreign)
        {
            Replace(file.Settings.WithChanges(Settings.FromJson(_known), Current));
            _known = file.Text;
        }
        try
        {
            string text = Current.ToJson();
            Patiently(() =>
            {
                SafeFile.WriteText(FilePath, text);
                return true;
            });
            _known = text;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The settings file could not be written", ex);
            return false;
        }
        finally
        {
            if (foreign) TakenOver?.Invoke();
        }
    }

    private static (string Text, Settings Settings)? Read()
    {
        try
        {
            var file = Patiently(() =>
            {
                string text = ReadText();
                return (text, Settings.FromJson(text));
            });
            ReadError = null;
            return file;
        }
        catch (Exception ex)
        {
            // Tried again every few seconds: said once.
            if (ReadError?.GetType() != ex.GetType()) Log.Error("The settings file could not be read; it is left as it is", ex);
            ReadError = ex;
            return null;
        }
    }

    /// <summary>A file that is gone says nothing new: its drive may be away, or an editor is replacing it.</summary>
    private static string ReadText()
    {
        try
        {
            return File.ReadAllText(FilePath);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return _known;
        }
    }

    /// <summary>
    /// Another program may hold the file, or be half way through writing it: both pass in a
    /// moment. When they did not the last time, one try is enough.
    /// </summary>
    private static T Patiently<T>(Func<T> work)
    {
        int most = ReadError is null ? 5 : 1;
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return work();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException && attempt < most)
            {
                Thread.Sleep(40);
            }
        }
    }

    /// <summary>Puts new settings into effect; the caller saves them.</summary>
    public static void Replace(Settings settings)
    {
        Current = settings;
        Lang.Apply(settings.Language);
    }

    /// <summary>The user's home folder, the meaning of "~" in folder settings.</summary>
    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// A folder setting as a full path (spec 05 §5.5). "~/Desktop" and "~/Pictures" go to where
    /// Windows really keeps those folders, which may have been moved, to OneDrive for example.
    /// </summary>
    public static string Folder(string setting) => SettingsFolder.Resolve(setting, Home, name =>
        name.ToLowerInvariant() switch
        {
            "desktop" => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            "pictures" => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            "documents" => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            _ => null,
        } is { Length: > 0 } known ? known : null);

    /// <summary>
    /// Whether the settings file can be written right now, tried without changing it: the file
    /// may be read-only or sit in a folder that needs administrator rights (spec 06 §6.4).
    /// </summary>
    public static bool CanWrite()
    {
        if (ReadError is not null) return false;
        try
        {
            string directory = Path.GetDirectoryName(FilePath)!;
            Directory.CreateDirectory(directory);
            if (File.Exists(FilePath))
            {
                if (File.GetAttributes(FilePath).HasFlag(FileAttributes.ReadOnly)) return false;
                using var existing = new FileStream(FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            }
            // Saving writes a new file beside the old one, so the folder must take new files too.
            string probe = Path.Combine(directory, $"settings.{Environment.ProcessId}.probe");
            using (new FileStream(probe, FileMode.Create, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Calls onChanged (on a worker thread) whenever the settings file is touched.</summary>
    public static void Watch(Action onChanged)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            _watcher = new FileSystemWatcher(Path.GetDirectoryName(FilePath)!, Path.GetFileName(FilePath))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            _watcher.Changed += (_, _) => onChanged();
            _watcher.Created += (_, _) => onChanged();
            _watcher.Renamed += (_, _) => onChanged();
            _watcher.Deleted += (_, _) => onChanged();
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Log.Error("The settings file cannot be watched for changes", ex);
        }
    }

    /// <summary>Translates a hotkey into what RegisterHotKey takes. Returns false for a key Windows has no code for.</summary>
    public static bool ToNative(Hotkey hotkey, out HOT_KEY_MODIFIERS modifiers, out uint key)
    {
        modifiers = 0;
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Ctrl)) modifiers |= HOT_KEY_MODIFIERS.MOD_CONTROL;
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt)) modifiers |= HOT_KEY_MODIFIERS.MOD_ALT;
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift)) modifiers |= HOT_KEY_MODIFIERS.MOD_SHIFT;
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Meta)) modifiers |= HOT_KEY_MODIFIERS.MOD_WIN;

        string k = hotkey.Key;
        key = k switch
        {
            { Length: 1 } when char.IsAsciiLetterUpper(k[0]) || char.IsAsciiDigit(k[0]) => k[0],
            "PrintScreen" => 0x2C,
            "Space" => 0x20,
            "Tab" => 0x09,
            "Enter" => 0x0D,
            "Esc" => 0x1B,
            "Backspace" => 0x08,
            "Delete" => 0x2E,
            "Insert" => 0x2D,
            "Home" => 0x24,
            "End" => 0x23,
            "PageUp" => 0x21,
            "PageDown" => 0x22,
            "Left" => 0x25,
            "Up" => 0x26,
            "Right" => 0x27,
            "Down" => 0x28,
            "Pause" => 0x13,
            "Plus" => 0x6B, // the numeric keypad's plus; the main block's is "="
            "," => 0xBC,
            "." => 0xBE,
            "/" => 0xBF,
            ";" => 0xBA,
            "'" => 0xDE,
            "[" => 0xDB,
            "]" => 0xDD,
            "\\" => 0xDC,
            "-" => 0xBD,
            "=" => 0xBB,
            "`" => 0xC0,
            _ when k.Length > 1 && k[0] == 'F' && int.TryParse(k.AsSpan(1), out int n) && n is >= 1 and <= 24 => (uint)(0x70 + n - 1),
            _ => 0,
        };
        return key != 0;
    }
}
