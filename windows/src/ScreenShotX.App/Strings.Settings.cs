namespace ScreenShotX.App;

/// <summary>Labels of the preferences rows for the capture and pin settings.</summary>
internal static partial class Strings
{
    public static string SettingsDetectElements => Lang.T("Detect interface elements first (Tab switches)", "截图开始时检测界面元素（Tab 切换）");
    public static string SettingsCrossLinesOnStart => Lang.T("Show the cross lines when a capture starts", "截图开始时显示十字辅助线");
    public static string SettingsCrossLinesDisabled => Lang.T("Tapping Alt does not toggle the cross lines", "轻按 Alt 不切换十字辅助线");
    public static string SettingsPinBackground => Lang.T("Transparent background", "透明图片的背景");
    public static string SettingsPinSnapDistance => Lang.T("Snap distance (0–200, 0 is off)", "吸附距离（0–200，0 为关闭）");
    public static string SettingsPinEdgeResize => Lang.T("Resize a pin by dragging its edges", "拖动贴图边缘调整大小");
    public static string SettingsPinDuplicateCheck => Lang.T("Do not pin clipboard content that is already pinned", "剪贴板内容已贴出时不重复贴图");
    public static string SettingsPinKeepOnDrop => Lang.T("Keep the pin when an image is dropped on it", "拖入图片时保留原贴图");
    public static string SettingsPinFlash => Lang.T("Flash the pins when switching groups", "切换贴图分组时闪烁提示");
    public static string SettingsPinIgnoreHtml => Lang.T("Ignore HTML on the clipboard and pin plain text", "忽略剪贴板中的 HTML，按纯文本贴图");
    public static string SettingsPinSelectActive => Lang.T("Include the current pin in a multiple selection", "多选时包含当前贴图");
    public static string SettingsPinConfirmClose => Lang.T("Ask before closing several pins", "关闭多个贴图前确认");
    public static string SettingsPinConfirmDestroy => Lang.T("Ask before destroying several pins", "销毁多个贴图前确认");

    // The parts of the window around the rows.
    public static string SettingsBrowse => Lang.T("Browse…", "浏览…");
    public static string FluentFailed => Lang.T("The preferences window could not be opened; the log has the details. The config file settings.json can be edited directly.", "首选项窗口无法打开，详情见日志。可以直接编辑配置文件 settings.json。");

    // Section headings within the pages.
    public static string SectionLanguage => Lang.T("Language", "语言");
    public static string SectionStartup => Lang.T("Startup", "启动");
    public static string SectionData => Lang.T("Data", "数据");
    public static string SectionDetection => Lang.T("Window and element detection", "窗口与元素检测");
    public static string SectionCaptureScreen => Lang.T("Capture screen", "截图界面");
    public static string SectionActions => Lang.T("Selection actions", "选区操作");
    public static string SectionColors => Lang.T("Color picking", "取色");
    public static string SectionHistory => Lang.T("History", "历史记录");
    public static string SectionQuickSave => Lang.T("Quick save", "快速保存");
    public static string SectionAutoSave => Lang.T("Automatic saving", "自动保存");
    public static string SectionFiles => Lang.T("Files", "文件");
    public static string SectionSound => Lang.T("Sound", "提示音");
    public static string SectionNewPins => Lang.T("New pins", "新贴图");
    public static string SectionMoveZoom => Lang.T("Moving and zooming", "移动与缩放");
    public static string SectionClipboard => Lang.T("Clipboard content", "剪贴板内容");
    public static string SectionTextPins => Lang.T("Text pins", "文字贴图");
    public static string SectionSeveralPins => Lang.T("Several pins", "多个贴图");
    public static string SectionPasteConverted => Lang.T("Paste converted", "转换后粘贴");
    public static string SectionCornerCommands => Lang.T("Corner commands", "角落命令");

    // The shortcut field.
    public static string HotkeyNone => Lang.T("Not set", "未设置");
    public static string HotkeyChange => Lang.T("Change shortcut", "更改快捷键");
    public static string HotkeyDialogPrompt => Lang.T("Press the new key combination.", "按下新的组合键。");
    public static string HotkeyDialogHint => Lang.T("Use Ctrl, Alt, Shift and the Windows key with one key. Esc, Enter and Tab on their own work the dialog.", "可以使用 Ctrl、Alt、Shift 和 Win 键加一个按键。单独的 Esc、Enter 和 Tab 用于本对话框。");
    public static string HotkeySave => Lang.T("Save", "保存");
    public static string HotkeyClear => Lang.T("Clear", "清除");
}
