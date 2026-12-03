namespace ScreenShotX.App;

/// <summary>Labels of the preferences rows for the capture and pin settings.</summary>
internal static partial class Strings
{
    public static string SettingsDetectElements => Lang.T("Detect interface elements when a capture starts (Tab switches)", "截图开始时检测界面元素（Tab 切换）");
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
}
