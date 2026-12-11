namespace ScreenShotX.Core;

/// <summary>The languages the interface is available in (spec 05 §5.7).</summary>
public enum InterfaceLanguage
{
    English,
    SimplifiedChinese,
}

/// <summary>Reads the <c>language</c> setting (spec 05 §5.5, §5.7).</summary>
public static class InterfaceLanguages
{
    /// <summary>The setting value that follows the operating system; also the default.</summary>
    public const string SystemSetting = "system";

    /// <summary>The value of the setting that chooses the language.</summary>
    public static string Code(InterfaceLanguage language) => language == InterfaceLanguage.SimplifiedChinese ? "zh-Hans" : "en";

    /// <summary>The language's name in that language, as the preferences list shows it.</summary>
    public static string NativeName(InterfaceLanguage language) => language == InterfaceLanguage.SimplifiedChinese ? "简体中文" : "English";

    /// <summary>
    /// The language a setting stands for, given the user's preferred languages in order (tags
    /// such as "zh-Hans-CN"). <c>system</c> and values this build does not know follow the preferences.
    /// </summary>
    public static InterfaceLanguage Resolve(string? setting, IEnumerable<string> preferred)
    {
        if (setting == "en") return InterfaceLanguage.English;
        if (setting == "zh-Hans") return InterfaceLanguage.SimplifiedChinese;
        foreach (string tag in preferred)
            if (Matching(tag) is { } language) return language;
        return InterfaceLanguage.English;
    }

    /// <summary>The interface language a preferred-language tag asks for, if this build has it.</summary>
    public static InterfaceLanguage? Matching(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        string[] parts = tag.Replace('_', '-').ToLowerInvariant().Split('-', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        switch (parts[0])
        {
            case "en":
                return InterfaceLanguage.English;
            case "zh":
                var rest = parts[1..];
                if (rest.Contains("hant")) return null;
                if (rest.Contains("hans")) return InterfaceLanguage.SimplifiedChinese;
                // Without a script the region decides: these use Traditional Chinese.
                if (rest.Any(r => r is "tw" or "hk" or "mo")) return null;
                return InterfaceLanguage.SimplifiedChinese;
            default:
                return null;
        }
    }
}
