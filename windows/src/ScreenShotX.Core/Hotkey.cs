using System.Globalization;

namespace ScreenShotX.Core;

[Flags]
public enum HotkeyModifiers
{
    None = 0,
    /// <summary>Ctrl. The file's "Mod" (the primary modifier) is the same key on Windows.</summary>
    Ctrl = 1,
    Alt = 2,
    Shift = 4,
    /// <summary>The Windows key.</summary>
    Meta = 8,
}

/// <summary>
/// A global hotkey in the notation the settings file uses (spec 05 §5.5): modifiers and one key
/// name joined with "+", for example "Mod+Shift+A", "F1", "Shift+F3", "PrintScreen".
/// Case-insensitive when read. On Windows "Mod" and "Ctrl" are the same key; the file form
/// (<see cref="ToString"/>) writes "Mod" so the file means the same on both platforms, while
/// <see cref="ToDisplayString"/> says "Ctrl", which is what Windows users see on their keyboard.
/// </summary>
public readonly record struct Hotkey(HotkeyModifiers Modifiers, string Key)
{
    private static readonly string[] NamedKeys =
    [
        "PrintScreen", "Space", "Tab", "Enter", "Esc", "Backspace", "Delete", "Insert",
        "Home", "End", "PageUp", "PageDown", "Left", "Right", "Up", "Down", "Pause", "Plus",
    ];

    private const string Punctuation = ",./;'[]\\-=`";

    private static readonly string[] CachedKeyNames = BuildKeyNames();
    private static readonly Dictionary<string, string> KeyLookup = CachedKeyNames.ToDictionary(k => k, k => k, StringComparer.OrdinalIgnoreCase);

    private static string[] BuildKeyNames()
    {
        var list = new List<string>(26 + 10 + 24 + NamedKeys.Length + Punctuation.Length);
        for (char c = 'A'; c <= 'Z'; c++) list.Add(c.ToString());
        for (char c = '0'; c <= '9'; c++) list.Add(c.ToString());
        for (int i = 1; i <= 24; i++) list.Add(string.Create(CultureInfo.InvariantCulture, $"F{i}"));
        list.AddRange(NamedKeys);
        foreach (char c in Punctuation) list.Add(c.ToString());
        return [.. list];
    }

    /// <summary>Canonical names of every key that can be part of a hotkey.</summary>
    public static IEnumerable<string> KeyNames => CachedKeyNames;

    /// <summary>Parses the notation. An empty string means "not set" and is not a valid hotkey.</summary>
    public static bool TryParse(string? text, out Hotkey hotkey)
    {
        hotkey = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var modifiers = HotkeyModifiers.None;
        string? key = null;
        foreach (string part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            if (part.Length == 0) return false;
            HotkeyModifiers modifier = part.ToLowerInvariant() switch
            {
                "mod" or "ctrl" or "control" => HotkeyModifiers.Ctrl,
                "alt" => HotkeyModifiers.Alt,
                "shift" => HotkeyModifiers.Shift,
                "meta" or "win" => HotkeyModifiers.Meta,
                _ => HotkeyModifiers.None,
            };
            if (modifier != HotkeyModifiers.None)
            {
                modifiers |= modifier;
                continue;
            }
            // Exactly one key, and it must be a known one.
            if (key is not null || !KeyLookup.TryGetValue(part, out key)) return false;
        }
        if (key is null) return false;
        hotkey = new Hotkey(modifiers, key);
        return true;
    }

    /// <summary>Whether two texts name the same combination. Of two commands with one, the system would run only the first.</summary>
    public static bool Same(string? one, string? other) => TryParse(one, out var a) && TryParse(other, out var b) && a == b;

    /// <summary>The settings file form, with "Mod" for Ctrl.</summary>
    public override string ToString() => Format("Mod");

    /// <summary>The form shown to the user, with "Ctrl".</summary>
    public string ToDisplayString() => Format("Ctrl");

    private string Format(string ctrl)
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add(ctrl);
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(HotkeyModifiers.Meta)) parts.Add("Meta");
        parts.Add(Key ?? "");
        return string.Join('+', parts);
    }

    /// <summary>
    /// "Simple" keys are too easy to hit while typing and are refused as global hotkeys unless
    /// the user allows them (spec 04 §4.2): letters, digits, punctuation, arrows, Esc, Enter and
    /// the like on their own, and Shift plus a letter, digit or punctuation.
    /// </summary>
    public bool IsSimple
    {
        get
        {
            if (string.IsNullOrEmpty(Key)) return false;
            bool typing = Key.Length == 1 || Key == "Plus";
            bool function = Key.Length > 1 && Key[0] == 'F' && int.TryParse(Key.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out _);
            return Modifiers switch
            {
                HotkeyModifiers.None => !function && Key is not ("PrintScreen" or "Pause"),
                HotkeyModifiers.Shift => typing,
                _ => false,
            };
        }
    }
}
