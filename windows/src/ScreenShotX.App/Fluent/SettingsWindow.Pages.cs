namespace ScreenShotX.App;

// What the preferences window shows: its pages, their groups, and one line per setting.
internal sealed partial class SettingsWindow
{
    /// <summary>
    /// Every page and what is on it (spec 05 §5.6). Only settings a person would look for are here;
    /// the seldom needed ones are in a folded group. To show a setting, add one line with its key.
    /// </summary>
    private Page[] MakePages() =>
    [
        new(Strings.PageGeneral, "\uE713", () =>
        [
            Section(Strings.SectionStartup,
                Choice("language", Strings.SettingsLanguage, null,
                    // "System" names the language it resolves to; each language is named in its own language (spec 05 §5.7).
                    (InterfaceLanguages.SystemSetting, string.Format(Strings.LanguageSystem, InterfaceLanguages.NativeName(Lang.SystemLanguage))),
                    ("en", InterfaceLanguages.NativeName(InterfaceLanguage.English)),
                    ("zh-Hans", InterfaceLanguages.NativeName(InterfaceLanguage.SimplifiedChinese))),
                StartWithWindows()),
            Section(Strings.SectionUpdates,
                Check("checkForUpdates", Strings.SettingsCheckUpdates, Strings.SettingsUpdatePrivacy),
                Buttons(string.Format(Strings.SettingsVersion, Updater.Version), () => null, (Strings.SettingsCheckNow, _host.CheckUpdates))),
            Section(Strings.SectionFiles,
                Buttons(Strings.SettingsConfigFile, () => AppSettings.FilePath,
                    (Strings.SettingsOpenFile, OpenFile), (Strings.SettingsOpenFolder, () => Dialogs.Open(Path.GetDirectoryName(AppSettings.FilePath)!))),
                Buttons(Strings.SettingsLog, () => Strings.SettingsLogHint,
                    (Strings.SettingsOpenFile, () => { if (Log.FilePath is { } log) Dialogs.Open(log); }))),
        ]),
        new(Strings.PageCapture, "\uE722", () =>
        [
            Section(Strings.SectionSelecting,
                Combined(["detectWindows", "detectElements"], Strings.SettingsHighlight,
                    (["true", "false"], Strings.HighlightWindows), (["true", "true"], Strings.HighlightElements), (["false", "false"], Strings.HighlightNothing)),
                Check("captureCursor", Strings.SettingsCaptureCursor),
                Check("showKeyTips", Strings.SettingsShowKeyTips)),
            Section(Strings.SectionActions,
                Choice("enterAction", Strings.SettingsEnterAction, null, CaptureActions()),
                Choice("doubleClickAction", Strings.SettingsDoubleClickAction, null, CaptureActions()),
                Choice("middleClickAction", Strings.SettingsMiddleClickAction, null, CaptureActions())),
            Section(Strings.SectionLeaving,
                Check("cancelOnDeactivate", Strings.SettingsCancelOnDeactivate),
                Check("confirmOnEscape", Strings.SettingsConfirmOnEscape)),
            Folded(Strings.SectionAdvanced,
                Combined(["uppercaseHex", "omitHexHash"], Strings.SettingsHexStyle,
                    (["false", "false"], "#3a7bd5"), (["true", "false"], "#3A7BD5"), (["false", "true"], "3a7bd5"), (["true", "true"], "3A7BD5")),
                Text("colorFormats", Strings.SettingsColorFormats, Strings.SettingsColorFormatsHint, emptyMeansDefault: true),
                Check("crossLinesOnStart", Strings.SettingsCrossLinesOnStart, Strings.SettingsCrossLinesHint),
                Check("showAnchors", Strings.SettingsShowAnchors),
                Number("selectionBorderWidth", Strings.SettingsBorderWidth),
                Text("detectExcludeProcesses", Strings.SettingsExcludeProcesses, Strings.SettingsExcludeHint),
                Number("maxHistoryRecords", Strings.SettingsMaxHistoryRecords, Strings.SettingsMaxHistoryRecordsHint),
                Number("maxHistoryAreas", Strings.SettingsMaxHistoryAreas, Strings.SettingsMaxHistoryAreasHint)),
        ]),
        new(Strings.PagePins, "\uE718", () =>
        [
            Section(Strings.SectionNewPins,
                Check("pinShadow", Strings.SettingsPinShadow),
                Number("pinDefaultOpacity", Strings.SettingsPinOpacity),
                Combined(["textToImage", "pinIgnoreHtml"], Strings.SettingsCopiedText,
                    (["true", "false"], Strings.CopiedTextFormatted), (["true", "true"], Strings.CopiedTextPlain), (["false", "false"], Strings.CopiedTextIgnored))),
            Section(Strings.SectionKeeping,
                Check("autoBackup", Strings.SettingsAutoBackup, Strings.SettingsAutoBackupHint),
                Number("maxRecoverableClosedPins", Strings.SettingsRestorable, Strings.SettingsRestorableHint)),
            Section(Strings.SectionZoom,
                Check("pinZoomAtPointer", Strings.SettingsPinZoomAtPointer),
                Check("pinSmoothScaling", Strings.SettingsPinSmoothScaling, Strings.SettingsPinSmoothScalingHint)),
            Folded(Strings.SectionAdvanced,
                Check("pinActivateOnCreate", Strings.SettingsPinActivate),
                Check("pinUseCapturePosition", Strings.SettingsPinCapturePosition),
                Check("pinOnAllSpaces", Strings.SettingsPinAllDesktops),
                Check("pinFlashOnGroupSwitch", Strings.SettingsPinFlash),
                Check("pinKeepOriginalOnDrop", Strings.SettingsPinKeepOnDrop),
                Check("neverPinFilePaths", Strings.SettingsNeverPinFilePaths),
                Choice("pinBackgroundMode", Strings.SettingsPinBackground, null, ("transparent", Strings.PinBackgroundTransparent), ("pseudoTransparent", Strings.PinBackgroundPseudo),
                    ("darkCheckerboard", Strings.PinBackgroundDark), ("lightCheckerboard", Strings.PinBackgroundLight)),
                Number("pinSnapDistance", Strings.SettingsPinSnapDistance, Strings.SettingsPinSnapHint),
                Number("thumbnailSize", Strings.SettingsThumbnailSize),
                Number("textPinFontSize", Strings.SettingsTextPinFontSize),
                Number("textPinMargin", Strings.SettingsTextPinMargin),
                Number("textPinMaxWidth", Strings.SettingsTextPinMaxWidth)),
        ]),
        new(Strings.PageOutput, "\uE74E", () =>
        [
            Section(Strings.SectionQuickSave,
                Folder("quickSaveFolder", Strings.SectionQuickSave),
                Check("quickSaveNotification", Strings.SettingsQuickNotification)),
            Section(Strings.SectionAutoSave,
                Check("autoSave", Strings.SettingsAutoSave),
                Folder("autoSaveFolder", Strings.SectionAutoSave)),
            Section(Strings.SectionPictures,
                FileName(),
                Choice("imageQuality", Strings.SettingsImageQuality, Strings.SettingsImageQualityHint,
                    ("-1", Strings.QualityAutomatic), ("95", Strings.QualityBest), ("85", Strings.QualityBalanced), ("70", Strings.QualitySmall)),
                Check("rememberLastExtension", Strings.SettingsRememberExtension)),
            Section(Strings.SectionSound,
                Check("playSoundOnCopy", Strings.SettingsSoundOnCopy),
                Check("playSoundOnQuickSave", Strings.SettingsSoundOnQuickSave)),
        ]),
        new(Strings.PageHotkeys, "\uE765", () =>
        [
            Section(Strings.SectionHotkeys,
                Check("hotkeysEnabled", Strings.SettingsHotkeysEnabled),
                Shortcut("capture", Strings.MenuSnip),
                Shortcut("captureAndCopy", Strings.CommandSnipAndCopy),
                Shortcut("scrollCapture", Strings.MenuScrollCapture),
                Shortcut("customCapture", Strings.MenuCustomCapture),
                Shortcut("pin", Strings.MenuPaste),
                Shortcut("togglePins", Strings.MenuTogglePins),
                Shortcut("switchGroup", Strings.CommandSwitchGroup),
                Shortcut("toggleClickThrough", Strings.CommandClickThrough),
                Check("allowSimpleHotkeys", Strings.SettingsAllowSimple, Strings.SettingsAllowSimpleHint)),
            Section(Strings.SectionCorners,
                Check("hotCornersEnabled", Strings.SettingsCornersEnabled, Strings.SettingsCornerHint),
                Choice("hotCorners.topLeft", Strings.CornerTopLeft, null, CornerCommands()),
                Choice("hotCorners.topRight", Strings.CornerTopRight, null, CornerCommands()),
                Choice("hotCorners.bottomLeft", Strings.CornerBottomLeft, null, CornerCommands()),
                Choice("hotCorners.bottomRight", Strings.CornerBottomRight, null, CornerCommands())),
        ]),
    ];

    private static (string, string)[] CaptureActions() =>
    [
        ("copy", Strings.ActionCopy), ("pin", Strings.ActionPin), ("save", Strings.ActionSave),
        ("quickSave", Strings.ActionQuickSave), ("none", Strings.ActionNone),
    ];

    private static (string, string)[] CornerCommands() =>
    [
        ("", Strings.ActionNone), ("capture", Strings.MenuSnip), ("capture -o clipboard", Strings.CommandSnipAndCopy),
        ("pin", Strings.MenuPaste), ("toggle-pins", Strings.MenuTogglePins), ("group next", Strings.CommandSwitchGroup),
    ];

    /// <summary>The file name template, with the name a file saved now would get below it.</summary>
    private Row FileName()
    {
        var row = Text("fileNameTemplate", Strings.SettingsTemplate, emptyMeansDefault: true);
        row.Describe = () => (string.Format(Strings.SettingsTemplateHint, FileNameTemplate.Render(AppSettings.Current.FileNameTemplate, DateTime.Now, Strings.AppName)), false);
        return row;
    }

    /// <summary>Not a setting of the file: it is registered with the system, for this copy of the program (spec 05 §5.6).</summary>
    private Row StartWithWindows()
    {
        var combo = new Microsoft.UI.Xaml.Controls.ComboBox { MinWidth = 180, MaxWidth = 280 };
        var row = new Row(Strings.SettingsAutostart, combo)
        {
            Name = "@autostart",
            Read = _ => _autostart?.ToString() ?? "",
            Apply = text => ApplyAutostart(Enum.Parse<AutostartMode>(text)),
            Describe = () => _autostartState == AutostartState.Unknown ? (Strings.AutostartUnknown, true) : (Strings.SettingsAutostartHint, false),
        };
        Choosing(combo, row, [(nameof(AutostartMode.Off), Strings.AutostartOff), (nameof(AutostartMode.Plain), Strings.AutostartPlain), (nameof(AutostartMode.Elevated), Strings.AutostartElevated)]);
        var set = row.Set;
        row.Set = text =>
        {
            combo.IsEnabled = _autostartState == AutostartState.Known;
            set(text);
        };
        return row;
    }
}
