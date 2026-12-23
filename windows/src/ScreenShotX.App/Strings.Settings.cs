namespace ScreenShotX.App;

/// <summary>The preferences window, page by page. Names of commands and keys are with the menus.</summary>
internal static partial class Strings
{
    public static string SettingsTitle => Lang.T("ScreenShotX Preferences", "ScreenShotX 首选项");
    public static string SettingsDefaultsPage => Lang.T("Restore this page's defaults", "恢复本页默认设置");
    public static string SettingsDefaultsDone => Lang.T("This page is back to its defaults.", "本页已恢复默认设置。");
    public static string SettingsUndo => Lang.T("Undo", "撤销");
    public static string SectionAdvanced => Lang.T("More options", "更多选项");
    public static string SettingsFailed => Lang.T("The preferences window could not be opened; the log has the details. The config file settings.json can be edited directly.", "首选项窗口无法打开，详情见日志。可以直接编辑配置文件 settings.json。");
    // {0} path
    public static string SettingsNotWritable => Lang.T("Changes work until ScreenShotX exits, but cannot be saved: {0} is write-protected.", "修改在退出 ScreenShotX 之前有效，但无法保存：{0} 不可写。");
    /// <summary>Why the config file could not be read, and what that means (spec 05 §5.5).</summary>
    public static string SettingsProblem(Exception error) => error is System.Text.Json.JsonException
        ? Lang.T("settings.json is not valid and was left as it is. Changes to the settings are not saved until you fix or delete it.", "settings.json 内容有误，已保持原样未作改动。在你修正或删除它之前，设置的修改不会被保存。")
        : Lang.T("Another program is using settings.json, or it may not be read. ScreenShotX keeps trying; until then changes to the settings are not saved.", "settings.json 正被其他程序占用，或没有读取权限。ScreenShotX 会继续重试，在此之前设置的修改不会被保存。");

    // General
    public static string PageGeneral => Lang.T("General", "常规");
    public static string SectionStartup => Lang.T("Language and startup", "语言与启动");
    public static string SettingsLanguage => Lang.T("Language", "语言");
    // {0} the name of the language "system" resolves to
    public static string LanguageSystem => Lang.T("System ({0})", "跟随系统（{0}）");
    public static string SettingsAutostart => Lang.T("Start with Windows", "开机时自动启动");
    public static string SettingsAutostartHint => Lang.T("As administrator, shortcuts also work while an elevated program is in front. Windows asks for permission once.", "以管理员身份启动后，在提升权限的程序前面也能使用快捷键。Windows 会请求一次授权。");
    public static string AutostartOff => Lang.T("Off", "关闭");
    public static string AutostartPlain => Lang.T("On", "开启");
    public static string AutostartElevated => Lang.T("On, as administrator", "开启（管理员身份）");
    public static string AutostartUnknown => Lang.T("Windows did not say whether ScreenShotX starts with it; the log has the details.", "无法从系统得知是否开机启动，详情见日志。");
    public static string AutostartDeclined => Lang.T("Administrator rights were not granted; the way ScreenShotX starts with Windows has not changed.", "没有获得管理员权限，开机启动方式未改变。");
    public static string AutostartNotAdministrator => Lang.T("This account is not an administrator and cannot start ScreenShotX as administrator.", "当前帐户不是管理员，无法设置以管理员身份启动。");
    public static string AutostartFailed => Lang.T("Starting with Windows could not be set up; see the log for details.", "开机启动设置没有成功，详情见日志。");
    public static string SectionUpdates => Lang.T("Updates", "更新");
    public static string SettingsCheckUpdates => Lang.T("Check for updates daily", "每天检查更新");
    public static string SettingsUpdatePrivacy => Lang.T("Asks the project's GitHub release page and sends no personal information. Nothing is installed without asking.", "只访问本项目的 GitHub 发布页，不发送个人信息；安装前会先询问。");
    // {0} version
    public static string SettingsVersion => Lang.T("Version {0}", "当前版本 {0}");
    public static string SettingsCheckNow => Lang.T("Check now", "立即检查");
    public static string SectionFiles => Lang.T("Files", "文件");
    public static string SettingsConfigFile => Lang.T("Config file", "配置文件");
    public static string SettingsLog => Lang.T("Log", "日志");
    public static string SettingsLogHint => Lang.T("What to look at, or attach to a report, when something goes wrong.", "出现问题时可以查看，或附在反馈中。");
    public static string SettingsOpenFile => Lang.T("Open", "打开");
    public static string SettingsOpenFolder => Lang.T("Show folder", "打开所在文件夹");

    // Capture
    public static string PageCapture => Lang.T("Capture", "截图");
    public static string SectionSelecting => Lang.T("Choosing a region", "选择区域");
    public static string SettingsHighlight => Lang.T("Highlight under the pointer", "鼠标下自动高亮");
    public static string HighlightWindows => Lang.T("Windows", "窗口");
    public static string HighlightElements => Lang.T("Buttons, lists and other parts", "按钮、列表等界面元素");
    public static string HighlightNothing => Lang.T("Nothing", "不高亮");
    public static string SettingsCaptureCursor => Lang.T("Include the mouse pointer", "截图中包含鼠标指针");
    public static string SettingsShowKeyTips => Lang.T("Show key hints", "显示按键提示");
    public static string SectionActions => Lang.T("When the region is chosen", "选好区域之后");
    public static string SettingsEnterAction => Lang.T("Enter", "按 Enter");
    public static string SettingsDoubleClickAction => Lang.T("Double-click", "双击");
    public static string SettingsMiddleClickAction => Lang.T("Middle click", "单击中键");
    public static string SectionLeaving => Lang.T("Leaving a capture", "退出截图");
    public static string SettingsCancelOnDeactivate => Lang.T("Cancel when another program comes to the front", "切换到其他程序时取消截图");
    public static string SettingsConfirmOnEscape => Lang.T("Esc twice to discard annotations", "有标注时按两次 Esc 才放弃");
    public static string SettingsHexStyle => Lang.T("Hex colors", "十六进制颜色");
    public static string SettingsColorFormats => Lang.T("Color formats", "颜色格式");
    public static string SettingsColorFormatsHint => Lang.T("Shift steps through them: rgb, hex, hsv, hsl, hsi", "按 Shift 依次切换：rgb、hex、hsv、hsl、hsi");
    public static string SettingsCrossLinesOnStart => Lang.T("Start with cross lines", "开始时显示十字辅助线");
    public static string SettingsCrossLinesHint => Lang.T("A tap on Alt shows or hides them.", "轻按 Alt 可随时显示或隐藏。");
    public static string SettingsShowAnchors => Lang.T("Show handles on the selection", "显示选区控制点");
    public static string SettingsBorderWidth => Lang.T("Selection border width", "选区边框宽度");
    public static string SettingsExcludeProcesses => Lang.T("Programs never highlighted", "不参与高亮的程序");
    public static string SettingsExcludeHint => Lang.T("File names with commas between them, such as game.exe, overlay.exe", "填写文件名，用逗号分隔，例如 game.exe, overlay.exe");
    public static string SettingsMaxHistoryRecords => Lang.T("Captures kept in the history", "保留的截图历史条数");
    public static string SettingsMaxHistoryRecordsHint => Lang.T("Comma and period step through them during a capture.", "截图时用逗号和句号键前后翻看。");
    public static string SettingsMaxHistoryAreas => Lang.T("Regions remembered", "记住的区域个数");
    public static string SettingsMaxHistoryAreasHint => Lang.T("R brings them back during a capture.", "截图时按 R 依次取回。");

    // Pins
    public static string PagePins => Lang.T("Pins", "贴图");
    public static string SectionNewPins => Lang.T("New pins", "新贴图");
    public static string SettingsPinShadow => Lang.T("Shadow", "显示阴影");
    public static string SettingsPinOpacity => Lang.T("Opacity (%)", "不透明度（%）");
    public static string SettingsCopiedText => Lang.T("Copied text", "复制的文字");
    public static string CopiedTextFormatted => Lang.T("Pin with its formatting", "保留格式贴出");
    public static string CopiedTextPlain => Lang.T("Pin as plain text", "按纯文本贴出");
    public static string CopiedTextIgnored => Lang.T("Do not pin", "不贴出");
    public static string SectionKeeping => Lang.T("Keeping pins", "保留贴图");
    public static string SettingsAutoBackup => Lang.T("Bring pins back after a restart", "重新启动后恢复贴图");
    public static string SettingsAutoBackupHint => Lang.T("A change takes effect the next time ScreenShotX starts.", "更改在下次启动 ScreenShotX 时生效。");
    public static string SettingsRestorable => Lang.T("Closed pins that can be brought back", "可以找回的已关闭贴图数");
    public static string SettingsRestorableHint => Lang.T("Older ones are deleted for good.", "更早关闭的会被彻底删除。");
    public static string SectionZoom => Lang.T("Zooming", "缩放");
    public static string SettingsPinZoomAtPointer => Lang.T("Zoom at the mouse pointer", "以鼠标指针为中心缩放");
    public static string SettingsPinSmoothScaling => Lang.T("Smooth scaling", "平滑缩放");
    public static string SettingsPinSmoothScalingHint => Lang.T("Off shows enlarged pixels as sharp squares.", "关闭后，放大时像素显示为清晰的方块。");
    public static string SettingsPinActivate => Lang.T("Give a new pin the keyboard", "贴图后立即激活");
    public static string SettingsPinCapturePosition => Lang.T("Pin a capture where it was taken", "截图贴在原来的位置");
    public static string SettingsPinAllDesktops => Lang.T("Show on all virtual desktops", "在所有虚拟桌面上显示");
    public static string SettingsPinFlash => Lang.T("Flash the pins when switching groups", "切换贴图分组时闪烁提示");
    public static string SettingsPinKeepOnDrop => Lang.T("Keep a pin when a picture is dropped on it", "拖入图片时保留原贴图");
    public static string SettingsNeverPinFilePaths => Lang.T("Never pin the paths of copied files", "不把复制的文件路径贴出来");
    public static string SettingsPinBackground => Lang.T("Behind transparent pictures", "透明图片的背景");
    public static string SettingsPinSnapDistance => Lang.T("Snap distance", "吸附距离");
    public static string SettingsPinSnapHint => Lang.T("0 turns snapping off.", "设为 0 则不吸附。");
    public static string SettingsThumbnailSize => Lang.T("Thumbnail size", "缩略图边长");
    public static string SettingsTextPinFontSize => Lang.T("Text pins: font size", "文字贴图：字号");
    public static string SettingsTextPinMargin => Lang.T("Text pins: margin", "文字贴图：页边距");
    public static string SettingsTextPinMaxWidth => Lang.T("Text pins: maximum width", "文字贴图：最大宽度");

    // Saving
    public static string PageOutput => Lang.T("Saving", "保存");
    public static string SectionQuickSave => Lang.T("Quick save", "快速保存");
    public static string SettingsFolder => Lang.T("Folder", "文件夹");
    public static string SettingsBrowse => Lang.T("Browse…", "浏览…");
    public static string SettingsQuickNotification => Lang.T("Show a notification", "显示通知");
    public static string SectionAutoSave => Lang.T("Automatic saving", "自动保存");
    public static string SettingsAutoSave => Lang.T("Also save every capture", "每次截图都另存一份");
    public static string SectionPictures => Lang.T("Picture files", "图片文件");
    public static string SettingsTemplate => Lang.T("File name", "文件名");
    // {0} an example
    public static string SettingsTemplateHint => Lang.T("Now: {0}\nThe date goes between two $, %title% is the window's title, and .png, .jpg or .bmp sets the format.", "当前结果：{0}\n两个 $ 之间是日期，%title% 是窗口标题，.png、.jpg 或 .bmp 决定格式。");
    public static string SettingsImageQuality => Lang.T("JPEG quality", "JPEG 质量");
    public static string SettingsImageQualityHint => Lang.T("PNG and BMP files lose nothing.", "PNG 和 BMP 文件不损失画质。");
    public static string QualityAutomatic => Lang.T("Automatic", "自动");
    public static string QualityBest => Lang.T("Best (95)", "最佳（95）");
    public static string QualityBalanced => Lang.T("Balanced (85)", "均衡（85）");
    public static string QualitySmall => Lang.T("Small files (70)", "小文件（70）");
    public static string SettingsRememberExtension => Lang.T("Save as… starts with the last format used", "“保存为”默认使用上次的格式");
    public static string SectionSound => Lang.T("Sounds", "提示音");
    public static string SettingsSoundOnCopy => Lang.T("When a capture is copied", "复制截图时");
    public static string SettingsSoundOnQuickSave => Lang.T("After a quick save", "快速保存后");

    // Shortcuts
    public static string PageHotkeys => Lang.T("Shortcuts", "快捷键");
    public static string SectionHotkeys => Lang.T("Global shortcuts", "全局快捷键");
    public static string SettingsHotkeysEnabled => Lang.T("Use global shortcuts", "启用全局快捷键");
    public static string SettingsAllowSimple => Lang.T("Allow single letters and digits", "允许使用单个字母或数字");
    public static string SettingsAllowSimpleHint => Lang.T("Such a key can no longer be typed in other programs.", "设为快捷键后，其他程序中将无法输入该按键。");
    public static string SectionCorners => Lang.T("Hot corners", "触发角");
    public static string SettingsCornersEnabled => Lang.T("Use hot corners", "启用触发角");
    public static string SettingsCornerHint => Lang.T("Rest the pointer in a corner of the screen for half a second.", "鼠标在屏幕角落停留半秒即可触发。");
    public static string HotkeyNone => Lang.T("Not set", "未设置");
    public static string HotkeyChange => Lang.T("Change shortcut", "更改快捷键");
    public static string HotkeyDialogPrompt => Lang.T("Press the new shortcut.", "按下新的快捷键。");
    public static string HotkeyDialogHint => Lang.T("One key, with any of Ctrl, Alt, Shift and the Windows key.", "一个按键，可以加上 Ctrl、Alt、Shift 和 Win 键。");
    public static string HotkeySave => Lang.T("Save", "保存");
    public static string HotkeyClear => Lang.T("Clear", "清除");
}
