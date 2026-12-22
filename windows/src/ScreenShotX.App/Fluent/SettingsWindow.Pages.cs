namespace ScreenShotX.App;

/// <summary>The table the preferences window is built from: pages, their sections and one line per setting.</summary>
internal sealed partial class SettingsWindow
{
    private const string AutostartKey = "@autostart", AutostartAdminKey = "@autostartAdmin";

    private enum Kind { Check, Number, Text, Folder, Choice, Hotkey, ReadOnly, Warning, Button, Section }

    /// <summary>One row of a page. <see cref="Key"/> is the setting's name in the file, or empty for rows without a value.</summary>
    private sealed record Row(Kind Kind, string Key, string Label)
    {
        /// <summary>The smaller second line of text under the label.</summary>
        public string? Description { get; init; }
        public (string Value, string Label)[] Choices { get; init; } = [];
        /// <summary>An emptied field means the default value, not an empty one.</summary>
        public bool EmptyMeansDefault { get; init; }
        /// <summary>A text field that needs more room than usual.</summary>
        public bool Wide { get; init; }
        public string? Placeholder { get; init; }
        /// <summary>For buttons: the glyph at the right end of the card.</summary>
        public string Glyph { get; init; } = "";
        public Action<SettingsWindow>? Click { get; init; }
        public Func<string>? Content { get; init; }
        /// <summary>The row is only there when this holds as the window opens.</summary>
        public Func<bool>? When { get; init; }
    }

    private sealed record Page(string Title, string Glyph, Row[] Rows);

    private static Row Check(string key, string label, string? description = null) => new(Kind.Check, key, label) { Description = description };
    private static Row Number(string key, string label, string? description = null) => new(Kind.Number, key, label) { Description = description };
    private static Row Text(string key, string label, string? description = null, bool emptyMeansDefault = false, bool wide = false, string? placeholder = null) =>
        new(Kind.Text, key, label) { Description = description, EmptyMeansDefault = emptyMeansDefault, Wide = wide, Placeholder = placeholder };
    private static Row Folder(string key, string label) => new(Kind.Folder, key, label) { EmptyMeansDefault = true, Wide = true };
    private static Row Choice(string key, string label, params (string Value, string Label)[] choices) => new(Kind.Choice, key, label) { Choices = choices };
    private static Row HotkeyField(string key, string label) => new(Kind.Hotkey, key, label);
    private static Row ReadOnly(string label, Func<string> content) => new(Kind.ReadOnly, "", label) { Content = content };
    private static Row Warning(string text, Func<bool>? when = null) => new(Kind.Warning, "", text) { When = when };
    private static Row Button(string label, Action<SettingsWindow> click, string? description = null, string glyph = "") =>
        new(Kind.Button, "", label) { Click = click, Description = description, Glyph = glyph };
    private static Row Section(string title, string? description = null) => new(Kind.Section, "", title) { Description = description };

    /// <summary>"System" names the language it resolves to; each language is named in its own language (spec 05 §5.7).</summary>
    private static (string, string)[] LanguageChoices() =>
    [
        (InterfaceLanguages.SystemSetting, string.Format(Strings.LanguageSystem, InterfaceLanguages.NativeName(Lang.SystemLanguage))),
        ("en", InterfaceLanguages.NativeName(InterfaceLanguage.English)),
        ("zh-Hans", InterfaceLanguages.NativeName(InterfaceLanguage.SimplifiedChinese)),
    ];

    private static (string, string)[] CaptureActions() =>
    [
        ("copy", Strings.ActionCopy), ("pin", Strings.ActionPin), ("save", Strings.ActionSave),
        ("quickSave", Strings.ActionQuickSave), ("none", Strings.ActionNone),
    ];

    /// <summary>
    /// Every page and what is on it, made anew for each window and each change of language, since
    /// the texts are read when the table is made. Only settings the app honours are listed (spec 05 §5.6). To
    /// show a setting, add one line with the key as it is named in the settings file; the value is
    /// read and written through <see cref="Settings.Value"/> and <see cref="Settings.With"/>, so
    /// ranges and defaults are those of the file format.
    /// </summary>
    private static Page[] BuildPages() =>
    [
        new(Strings.PageGeneral, "",
        [
            Warning(Strings.SettingsReadOnlyNow, when: () => !AppSettings.CanWrite()),
            Section(Strings.SectionLanguage),
            Choice("language", Strings.SettingsLanguage, LanguageChoices()),
            Section(Strings.SectionStartup),
            Check(AutostartKey, Strings.SettingsAutostart),
            Check(AutostartAdminKey, Strings.SettingsAutostartAdmin, Strings.SettingsAutostartAdminHint),
            Section(Strings.SectionData),
            Check("autoBackup", Strings.SettingsAutoBackup, Strings.SettingsAutoBackupHint),
            ReadOnly(Strings.SettingsConfigFile, () => AppSettings.FilePath),
            Button(Strings.SettingsOpenFile, _ => OpenFile()),
            Button(Strings.SettingsOpenFolder, _ => Dialogs.Open(Path.GetDirectoryName(AppSettings.FilePath)!)),
            Button(Strings.SettingsOpenLog, _ => { if (Log.FilePath is { } log) Dialogs.Open(log); }),
        ]),
        new(Strings.PageCapture, "",
        [
            Section(Strings.SectionDetection),
            Check("detectWindows", Strings.SettingsDetectWindows),
            Check("detectElements", Strings.SettingsDetectElements),
            Text("detectExcludeProcesses", Strings.SettingsExcludeProcesses, Strings.SettingsProcessListHint, wide: true),
            Text("detectConservativeProcesses", Strings.SettingsConservativeProcesses, Strings.SettingsProcessListHint, wide: true),
            Section(Strings.SectionCaptureScreen),
            Check("captureCursor", Strings.SettingsCaptureCursor),
            Check("showAnchors", Strings.SettingsShowAnchors),
            Number("selectionBorderWidth", Strings.SettingsBorderWidth),
            Check("showKeyTips", Strings.SettingsShowKeyTips),
            Check("crossLinesOnStart", Strings.SettingsCrossLinesOnStart),
            Check("crossLinesDisabled", Strings.SettingsCrossLinesDisabled),
            Check("blockWinKey", Strings.SettingsBlockWinKey),
            Check("cancelOnDeactivate", Strings.SettingsCancelOnDeactivate),
            Check("confirmOnEscape", Strings.SettingsConfirmOnEscape),
            Check("wheelChangesStrokeWidth", Strings.SettingsWheelWidth),
            Section(Strings.SectionActions),
            Choice("enterAction", Strings.SettingsEnterAction, CaptureActions()),
            Choice("doubleClickAction", Strings.SettingsDoubleClickAction, CaptureActions()),
            Choice("middleClickAction", Strings.SettingsMiddleClickAction, CaptureActions()),
            Check("playSoundOnCopy", Strings.SettingsSoundOnCopy),
            Section(Strings.SectionColors),
            Check("uppercaseHex", Strings.SettingsHexUpper),
            Check("omitHexHash", Strings.SettingsOmitHexHash),
            Text("colorFormats", Strings.SettingsColorFormats, Strings.SettingsColorFormatsHint, emptyMeansDefault: true),
            Section(Strings.SectionHistory),
            Number("maxHistoryRecords", Strings.SettingsMaxHistoryRecords),
            Number("maxHistoryAreas", Strings.SettingsMaxHistoryAreas),
        ]),
        new(Strings.PageOutput, "",
        [
            Section(Strings.SectionQuickSave),
            Folder("quickSaveFolder", Strings.SettingsQuickDirectory),
            Check("quickSaveNotification", Strings.SettingsQuickNotification),
            Check("playSoundOnQuickSave", Strings.SettingsSoundOnQuickSave),
            Section(Strings.SectionAutoSave),
            Check("autoSave", Strings.SettingsAutoSave),
            Folder("autoSaveFolder", Strings.SettingsAutoDirectory),
            Section(Strings.SectionFiles),
            Text("fileNameTemplate", Strings.SettingsTemplate, Strings.SettingsTemplateHint, emptyMeansDefault: true, wide: true),
            Number("imageQuality", Strings.SettingsImageQuality),
            Check("rememberLastExtension", Strings.SettingsRememberExtension),
            Section(Strings.SectionSound),
            Text("soundFile", Strings.SettingsSoundFile, Strings.SettingsSoundFileHint, wide: true),
        ]),
        new(Strings.PagePins, "",
        [
            Section(Strings.SectionNewPins),
            Number("pinDefaultOpacity", Strings.SettingsOpacityRange),
            Check("pinActivateOnCreate", Strings.SettingsPinActivate),
            Check("pinUseCapturePosition", Strings.SettingsPinCapturePosition),
            Check("pinShadow", Strings.SettingsPinShadow),
            Check("pinOnAllSpaces", Strings.SettingsPinAllDesktops),
            Choice("pinBackgroundMode", Strings.SettingsPinBackground, ("transparent", Strings.PinBackgroundTransparent), ("pseudoTransparent", Strings.PinBackgroundPseudo),
                ("darkCheckerboard", Strings.PinBackgroundDark), ("lightCheckerboard", Strings.PinBackgroundLight)),
            Section(Strings.SectionMoveZoom),
            Check("pinZoomAtPointer", Strings.SettingsPinZoomAtPointer),
            Check("pinSmoothScaling", Strings.SettingsPinSmoothScaling),
            Check("pinEdgeResize", Strings.SettingsPinEdgeResize),
            Number("pinSnapDistance", Strings.SettingsPinSnapDistance),
            Number("thumbnailSize", Strings.SettingsThumbnailSize),
            Section(Strings.SectionClipboard),
            Check("textToImage", Strings.SettingsTextToImage),
            Check("neverPinFilePaths", Strings.SettingsNeverPinFilePaths),
            Check("pinIgnoreHtml", Strings.SettingsPinIgnoreHtml),
            Check("pinDuplicateCheck", Strings.SettingsPinDuplicateCheck),
            Check("pinKeepOriginalOnDrop", Strings.SettingsPinKeepOnDrop),
            Section(Strings.SectionTextPins),
            Number("textPinMargin", Strings.SettingsTextPinMargin),
            Number("textPinMaxWidth", Strings.SettingsTextPinMaxWidth),
            Number("textPinFontSize", Strings.SettingsTextPinFontSize),
            Section(Strings.SectionSeveralPins),
            Check("pinMultiSelectIncludesActive", Strings.SettingsPinSelectActive),
            Check("pinConfirmCloseMultiple", Strings.SettingsPinConfirmClose),
            Check("pinConfirmDestroyMultiple", Strings.SettingsPinConfirmDestroy),
            Check("pinFlashOnGroupSwitch", Strings.SettingsPinFlash),
            Number("maxRecoverableClosedPins", Strings.SettingsRestorableRange),
            Section(Strings.SectionPasteConverted),
            HotkeyField("hotkeys.pasteAsImage", Strings.CommandPasteAsImage),
            HotkeyField("hotkeys.pasteAsText", Strings.CommandPasteAsText),
        ]),
        new(Strings.PageHotkeys, "",
        [
            Check("hotkeysEnabled", Strings.SettingsHotkeysEnabled),
            Check("allowSimpleHotkeys", Strings.SettingsAllowSimple),
            Section(Strings.SettingsHotkeys, Strings.SettingsHotkeyHint),
            HotkeyField("hotkeys.capture", Strings.MenuSnip),
            HotkeyField("hotkeys.captureAndCopy", Strings.CommandSnipAndCopy),
            HotkeyField("hotkeys.scrollCapture", Strings.MenuScrollCapture),
            HotkeyField("hotkeys.customCapture", Strings.MenuCustomCapture),
            HotkeyField("hotkeys.pin", Strings.MenuPaste),
            HotkeyField("hotkeys.togglePins", Strings.MenuTogglePins),
            HotkeyField("hotkeys.toggleClickThrough", Strings.CommandClickThrough),
            HotkeyField("hotkeys.switchGroup", Strings.CommandSwitchGroup),
        ]),
        new(Strings.PageCorners, "",
        [
            Check("hotCornersEnabled", Strings.SettingsCornersEnabled),
            Section(Strings.SectionCornerCommands, Strings.SettingsCornerHint),
            Text("hotCorners.topLeft", Strings.CornerTopLeft, wide: true, placeholder: Strings.SettingsCornerPlaceholder),
            Text("hotCorners.topRight", Strings.CornerTopRight, wide: true, placeholder: Strings.SettingsCornerPlaceholder),
            Text("hotCorners.bottomLeft", Strings.CornerBottomLeft, wide: true, placeholder: Strings.SettingsCornerPlaceholder),
            Text("hotCorners.bottomRight", Strings.CornerBottomRight, wide: true, placeholder: Strings.SettingsCornerPlaceholder),
        ]),
        new(Strings.PageUpdates, "",
        [
            Check("checkForUpdates", Strings.SettingsCheckUpdates, Strings.SettingsUpdatePrivacy),
            Button(Strings.SettingsCheckNow, window => window._checkUpdates?.Invoke(), string.Format(Strings.SettingsVersion, Updater.Version), glyph: ""),
        ]),
    ];
}
