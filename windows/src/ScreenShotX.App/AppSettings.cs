using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App;

/// <summary>
/// The settings in effect and the file they come from (spec 05 §5.2, §5.5):
/// %APPDATA%\ScreenShotX\settings.json unless another path was given at startup.
/// </summary>
internal static class AppSettings
{
    private static FileSystemWatcher? _watcher;
    private static string _lastText = "";

    public static Settings Current { get; private set; } = new();

    public static string DataDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Strings.AppName);

    public static string FilePath { get; private set; } = Path.Combine(DataDirectory, "settings.json");

    /// <summary>True when the settings file was named at startup (<c>--config</c>) instead of being the standard one.</summary>
    public static bool IsCustomPath { get; private set; }

    /// <summary>
    /// True while the file on disk cannot be parsed. It is then left alone, never replaced with
    /// defaults (spec 05 §5.5), so nothing is saved until it has been fixed.
    /// </summary>
    public static bool Unreadable { get; private set; }

    /// <summary>Reads the settings file. A missing file means defaults; a broken one is reported and ignored.</summary>
    /// <returns>False if the file exists but could not be understood.</returns>
    public static bool Load(string? path = null)
    {
        if (path is not null)
        {
            FilePath = Path.GetFullPath(path);
            IsCustomPath = true;
        }
        string text;
        try
        {
            text = File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
        }
        catch (Exception ex)
        {
            Log.Error("The settings file could not be read", ex);
            return false;
        }
        _lastText = text;
        try
        {
            Current = text.Length == 0 ? new Settings() : Settings.FromJson(text);
            Unreadable = false;
            Lang.Apply(Current.Language);
            return true;
        }
        catch (Exception ex)
        {
            // Keep whatever was in effect: a half-saved edit must not reset everything.
            Log.Error("The settings file could not be parsed; it is left as it is", ex);
            Unreadable = true;
            return false;
        }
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

    /// <summary>Puts new settings into effect; the caller saves them.</summary>
    public static void Replace(Settings settings)
    {
        Current = settings;
        Lang.Apply(settings.Language);
    }

    /// <summary>Re-reads the file if its content changed. Returns true if new settings are now in effect.</summary>
    public static bool ReloadIfChanged()
    {
        try
        {
            string text = File.Exists(FilePath) ? File.ReadAllText(FilePath) : "";
            if (text == _lastText) return false;
        }
        catch (IOException)
        {
            // Still being written; the next change notification will bring us back.
            return false;
        }
        return Load();
    }

    /// <summary>Writes the settings. Returns false if the file is not writable; the caller must tell the user (spec 05 §5.1).</summary>
    public static bool Save()
    {
        if (Unreadable)
        {
            Log.Warn("The settings file cannot be parsed; changes are not saved until it is fixed");
            return false;
        }
        try
        {
            string text = Current.ToJson();
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            // Write beside the file and swap, so a crash cannot leave half a file.
            string temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, text);
            File.Move(temporary, FilePath, overwrite: true);
            _lastText = text;
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The settings file could not be written", ex);
            try { File.Delete(FilePath + ".tmp"); } catch (Exception) { /* nothing more to do */ }
            return false;
        }
    }

    /// <summary>
    /// Whether the settings file can be written right now, tried without changing it: the file
    /// may be read-only or sit in a folder that needs administrator rights (spec 06 §6.4).
    /// </summary>
    public static bool CanWrite()
    {
        if (Unreadable) return false;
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
