using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ScreenShotX.App;

/// <summary>Self-test checks of the interface language (spec 05 §5.7). The self-test runs in English.</summary>
internal static unsafe partial class SelfTest
{
    private static bool HasChinese(string text) =>
        text.Any(c => c is >= '　' and <= '〿' or >= '一' and <= '鿿' or >= '＀' and <= '￯');

    // The language list names Simplified Chinese in Chinese whatever the interface language is.
    private static bool HasChineseBesidesItsName(string text) =>
        HasChinese(text.Replace(InterfaceLanguages.NativeName(InterfaceLanguage.SimplifiedChinese), ""));

    private static List<string> MenuTexts(HMENU menu)
    {
        var texts = new List<string>();
        char* buffer = stackalloc char[256];
        int count = PInvoke.GetMenuItemCount(menu);
        for (int i = 0; i < count; i++)
        {
            int length = PInvoke.GetMenuString(menu, (uint)i, buffer, 256, MENU_ITEM_FLAGS.MF_BYPOSITION);
            if (length > 0) texts.Add(new string(buffer, 0, length));
        }
        return texts;
    }

    private static List<string> TrayMenuTexts()
    {
        var menu = AppHost.BuildMenu(_ => null, hotkeysEnabled: true, availableUpdate: null, updateInstallable: false);
        var texts = MenuTexts(menu);
        PInvoke.DestroyMenu(menu);
        return texts;
    }

    private static void WriteLanguage(string settingsFile, string language)
    {
        var file = JsonNode.Parse(File.ReadAllText(settingsFile))!.AsObject();
        file["language"] = language;
        File.WriteAllText(settingsFile, file.ToJsonString());
    }

    private static void LanguageSwitch(string settingsFile, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

        var preferred = Lang.PreferredLanguages();
        Check("language: \"system\" resolves from the user's preferred UI languages", preferred.Count > 0
            && Lang.SystemLanguage == InterfaceLanguages.Resolve("system", preferred),
            $"{string.Join(", ", preferred)} -> {InterfaceLanguages.Code(Lang.SystemLanguage)}");

        int applied = 0;
        SettingsWindow.Open(new SettingsHost(() => applied++, () => { }, _ => null));
        Pump(50);
        var window = SettingsWindow.Current;
        if (window is null)
        {
            Check("language: the preferences window opens", false);
            return;
        }
        var english = window.Texts().ToList();
        var englishTray = TrayMenuTexts();
        var chineseSeen = english.Concat(englishTray).Where(HasChineseBesidesItsName).ToList();
        Check("language: in English no text of the preferences window or the tray menu has Chinese in it",
            Lang.Current == InterfaceLanguage.English && chineseSeen.Count == 0, string.Join(" | ", chineseSeen));

        // The file edited by hand while the window is open: the window and the menu follow at once.
        WriteLanguage(settingsFile, "zh-Hans");
        bool reloaded = AppSettings.ReloadIfChanged();
        Pump(50);
        var chinese = window.Texts().ToList();
        var chineseTray = TrayMenuTexts();
        int changed = english.Zip(chinese).Count(p => p.First != p.Second);
        Check("language: switching while the preferences window is open changes its texts",
            reloaded && Lang.Current == InterfaceLanguage.SimplifiedChinese && ReferenceEquals(SettingsWindow.Current, window)
            && chinese.Count == english.Count && chinese[^1] == "ScreenShotX 首选项" && changed > english.Count / 2,
            $"{changed} of {english.Count} changed, title {chinese.LastOrDefault()}");
        Check("language: the tray menu is in the new language",
            chineseTray.Count == englishTray.Count && chineseTray[0] == "截图" && chineseTray.Count(HasChinese) == chineseTray.Count,
            string.Join(" | ", chineseTray));

        // A value this build does not know behaves as "system" and survives a save from the window.
        WriteLanguage(settingsFile, "ko-future");
        AppSettings.ReloadIfChanged();
        window.Enter("captureCursor", AppSettings.Current.CaptureCursor ? "false" : "true");
        SettingsWindow.CloseIfOpen();
        Pump(30);
        string? kept = (string?)JsonNode.Parse(File.ReadAllText(settingsFile))!["language"];
        Check("language: an unknown value behaves as \"system\" and is kept when the settings are saved",
            Lang.Current == Lang.SystemLanguage && AppSettings.Current.Language == "ko-future" && kept == "ko-future" && applied == 1, kept ?? "missing");

        // Back to the self-test's language.
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["language"] = "en" }));
        AppSettings.Save();
        Check("language: back in English", Lang.Current == InterfaceLanguage.English && Strings.MenuSnip == "Capture");
    }

    /// <summary>Every text asked for during the run: both wordings there, the same placeholders, no Chinese in the English one.</summary>
    private static void CheckRecordedTexts(Action<string, bool, string> check)
    {
        var recorded = Lang.Recorded ?? [];
        static string Placeholders(string text) =>
            string.Join(",", Regex.Matches(text, @"\{\d+(:[^}]*)?\}").Select(m => m.Value).Order(StringComparer.Ordinal));
        var wrong = recorded.Where(p => p.English.Length == 0 || p.Chinese.Length == 0 || Placeholders(p.English) != Placeholders(p.Chinese) || HasChinese(p.English))
            .Select(p => $"{p.English} / {p.Chinese}").ToList();
        check("language: every text shown has an English and a Chinese wording with the same placeholders, and no Chinese in the English",
            recorded.Count > 150 && wrong.Count == 0, wrong.Count > 0 ? string.Join(" | ", wrong) : $"{recorded.Count} texts");
    }
}
