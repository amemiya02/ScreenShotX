namespace ScreenShotX.App;

/// <summary>Labels of the preferences rows for the capture and pin settings.</summary>
internal static partial class Strings
{
    public const string SettingsDetectElements = "截屏开始时检测界面元素（Tab 切换）";
    public const string SettingsCrossLinesOnStart = "截屏开始时显示十字辅助线";
    public const string SettingsCrossLinesDisabled = "轻按 Alt 不切换十字辅助线";
    public const string SettingsPinBackground = "透明图片的背景";
    public const string SettingsPinSnapDistance = "吸附距离（0–200，0 为关闭）";
    public const string SettingsPinEdgeResize = "拖动贴图边缘调整大小";
    public const string SettingsPinDuplicateCheck = "剪贴板内容已贴出时不重复贴图";
    public const string SettingsPinKeepOnDrop = "拖入图片时保留原贴图";
    public const string SettingsPinFlash = "切换贴图组时闪烁提示";
    public const string SettingsPinIgnoreHtml = "忽略剪贴板中的 HTML，按纯文本贴图";
    public const string SettingsPinSelectActive = "多选时包含当前贴图";
    public const string SettingsPinConfirmClose = "关闭多个贴图前确认";
    public const string SettingsPinConfirmDestroy = "销毁多个贴图前确认";

    // The parts of the window around the rows.
    public const string SettingsOn = "开";
    public const string SettingsOff = "关";
    public const string SettingsBrowse = "浏览…";
    public const string FluentFailed = "首选项窗口无法打开，详情见日志。可以直接编辑配置文件 settings.json。";

    // Section headings within the pages.
    public const string SectionStartup = "启动";
    public const string SectionData = "数据";
    public const string SectionDetection = "窗口与元素检测";
    public const string SectionCaptureScreen = "截屏界面";
    public const string SectionActions = "选区操作";
    public const string SectionColors = "取色";
    public const string SectionHistory = "历史记录";
    public const string SectionQuickSave = "快捷保存";
    public const string SectionAutoSave = "自动保存";
    public const string SectionFiles = "文件";
    public const string SectionSound = "提示音";
    public const string SectionNewPins = "新贴图";
    public const string SectionMoveZoom = "移动与缩放";
    public const string SectionClipboard = "剪贴板内容";
    public const string SectionTextPins = "文字贴图";
    public const string SectionSeveralPins = "多个贴图";
    public const string SectionPasteConverted = "转换后粘贴";
    public const string SectionCornerCommands = "角落命令";

    // The shortcut field.
    public const string HotkeyNone = "未设置";
    public const string HotkeyChange = "更改快捷键";
    public const string HotkeyDialogPrompt = "按下新的组合键。";
    public const string HotkeyDialogHint = "可以使用 Ctrl、Alt、Shift 和 Win 键加一个按键。单独的 Esc、Enter 和 Tab 用于本对话框。";
    public const string HotkeySave = "保存";
    public const string HotkeyClear = "清除";
}
