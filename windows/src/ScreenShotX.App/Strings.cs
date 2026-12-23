namespace ScreenShotX.App;

/// <summary>
/// User-visible text, in English and Simplified Chinese side by side (spec 05 §5.7). Each text
/// is a property that asks <see cref="Lang.T"/> every time, so a language change applies at once;
/// nothing outside these files should contain UI wording. English is the source language.
/// </summary>
internal static partial class Strings
{
    // A name, also part of folder paths: never translated.
    public const string AppName = "ScreenShotX";
    public static string MenuSnip => Lang.T("Capture", "截图");
    public static string MenuExit => Lang.T("Exit", "退出");
    public static string MenuPaste => Lang.T("Pin", "贴图");
    public static string MenuTogglePins => Lang.T("Hide / show all pins", "隐藏 / 显示所有贴图");
    public static string MenuDisableHotkeys => Lang.T("Disable hotkeys", "禁用快捷键");
    public static string MenuPreferences => Lang.T("Preferences…", "首选项…");
    public static string CommandSnipAndCopy => Lang.T("Capture and copy", "截图并复制");
    public static string TipNoHotkey => Lang.T("not set", "未设置快捷键");
    public static string TipPinCount => Lang.T("Pins: {0}", "贴图：{0} 张");
    public static string HotkeyFailedTitle => Lang.T("Hotkeys could not be registered", "快捷键注册失败");
    // {0} command name, {1} key
    public static string HotkeyInUse => Lang.T("{0}: {1} is taken by another program", "{0}：{1} 已被其他程序占用");
    public static string HotkeyTwice => Lang.T("{0}: {1} is already the shortcut of “{2}”", "{0}：{1} 已是“{2}”的快捷键");
    public static string HotkeyFailedOther => Lang.T("{0}: {1} could not be registered", "{0}：{1} 注册失败");
    public static string HotkeyInvalid => Lang.T("{0}: “{1}” is not a valid hotkey", "{0}：“{1}”不是有效的快捷键");
    public static string HotkeyTooSimple => Lang.T("{0}: {1} is an ordinary key; allow simple keys in the preferences first", "{0}：{1} 是常用按键，需先在设置中允许简单按键");
    public static string HotkeyFailedHint => Lang.T("Choose another hotkey in the preferences, or use the tray icon for now.", "可以在首选项里换一个快捷键，或先从托盘图标操作。");
    public static string PinCopy => Lang.T("Copy image", "复制图像");
    public static string PinCopyText => Lang.T("Copy text", "复制文字");
    public static string PinReplace => Lang.T("Replace with clipboard content", "用剪贴板内容替换");
    public static string PinSave => Lang.T("Save as…", "保存为…");
    public static string PinQuickSave => Lang.T("Quick save", "快速保存");
    public static string PinZoom => Lang.T("Zoom", "缩放");
    public static string PinImage => Lang.T("Image processing", "图像处理");
    public static string PinRotateRight => Lang.T("Rotate 90° clockwise", "顺时针旋转 90°");
    public static string PinRotateLeft => Lang.T("Rotate 90° counterclockwise", "逆时针旋转 90°");
    public static string PinFlipHorizontal => Lang.T("Flip horizontally", "水平翻转");
    public static string PinFlipVertical => Lang.T("Flip vertically", "垂直翻转");
    public static string PinGrayscale => Lang.T("Grayscale", "灰度");
    public static string PinInvert => Lang.T("Invert colors", "反色");
    public static string PinThumbnail => Lang.T("Thumbnail", "缩略图");
    public static string PinAnnotate => Lang.T("Annotate", "标注");
    public static string PinClickThrough => Lang.T("Click-through", "鼠标穿透");
    public static string PinClose => Lang.T("Close", "关闭");
    public static string PinDestroy => Lang.T("Destroy", "销毁");
    public static string CommandClickThrough => Lang.T("Toggle click-through", "鼠标穿透开关");
    public static string SettingsOk => Lang.T("OK", "确定");
    public static string SettingsCancel => Lang.T("Cancel", "取消");
    public static string ActionCopy => Lang.T("Copy", "复制");
    public static string ActionPin => Lang.T("Pin to screen", "贴到屏幕");
    public static string ActionSave => Lang.T("Save as file", "保存为文件");
    public static string ActionQuickSave => Lang.T("Quick save", "快速保存");
    public static string ActionNone => Lang.T("Nothing", "不做任何事");
    public static string SettingsNotWritableTitle => Lang.T("Settings could not be saved", "设置无法保存");
    public static string SettingsUnreadableTitle => Lang.T("The config file could not be read", "无法读取配置文件");

}
