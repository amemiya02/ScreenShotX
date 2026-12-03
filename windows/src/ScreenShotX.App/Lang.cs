using System.Runtime.InteropServices;

namespace ScreenShotX.App;

/// <summary>
/// The interface language (spec 05 §5.7). Every user-visible text is asked for through
/// <see cref="T"/> each time it is shown, so a change applies without a restart; whatever keeps a
/// text (window titles, controls, cached layouts) builds it again on <see cref="Changed"/>.
/// </summary>
internal static unsafe partial class Lang
{
    private static InterfaceLanguage? _current;

    /// <summary>The language texts are shown in.</summary>
    public static InterfaceLanguage Current => _current ??= SystemLanguage;

    /// <summary>Raised on the UI thread after <see cref="Current"/> has changed.</summary>
    public static event Action? Changed;

    /// <summary>What "system" resolves to: the user's preferred Windows display languages, in order.</summary>
    public static InterfaceLanguage SystemLanguage => InterfaceLanguages.Resolve(InterfaceLanguages.SystemSetting, PreferredLanguages());

    /// <summary>Puts a <c>language</c> setting into effect; an unknown value behaves as "system".</summary>
    public static void Apply(string? setting)
    {
        var language = InterfaceLanguages.Resolve(setting, PreferredLanguages());
        if (_current == language) return;
        bool first = _current is null;
        _current = language;
        Log.Info($"Interface language: {InterfaceLanguages.Code(language)}");
        if (!first) Changed?.Invoke();
    }

    /// <summary>The text in the current language. English is the source language.</summary>
    public static string T(string english, string simplifiedChinese)
    {
        if (Recorded is { } recorded) recorded.Add((english, simplifiedChinese));
        return Current == InterfaceLanguage.SimplifiedChinese ? simplifiedChinese : english;
    }

    /// <summary>Set by the self-test: every pair of wordings asked for is collected here.</summary>
    public static HashSet<(string English, string Chinese)>? Recorded { get; set; }

    /// <summary>The user's preferred UI languages as BCP 47 tags, most preferred first.</summary>
    public static List<string> PreferredLanguages()
    {
        const uint languageNames = 0x8; // MUI_LANGUAGE_NAME
        uint count = 0, length = 0;
        var result = new List<string>();
        if (!GetUserPreferredUILanguages(languageNames, &count, null, &length) || length == 0) return result;
        char[] buffer = new char[length];
        fixed (char* p = buffer)
            if (!GetUserPreferredUILanguages(languageNames, &count, p, &length)) return result;
        // A list of NUL-terminated names, ended by an empty one.
        result.AddRange(new string(buffer, 0, (int)length).Split('\0', StringSplitOptions.RemoveEmptyEntries));
        return result;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetUserPreferredUILanguages(uint flags, uint* count, char* buffer, uint* length);
}
