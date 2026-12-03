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
    public static string SettingsTitle => Lang.T("ScreenShotX Preferences", "ScreenShotX 首选项");
    public static string SettingsHotkeys => Lang.T("Global hotkeys", "全局快捷键");
    public static string SettingsHotkeysEnabled => Lang.T("Enable global hotkeys", "启用全局快捷键");
    public static string SettingsAllowSimple => Lang.T("Allow single keys (letters, digits) as global hotkeys", "允许把单个字母、数字等简单按键设为全局快捷键");
    public static string SettingsPins => Lang.T("Pins", "贴图");
    public static string SettingsGeneral => Lang.T("General", "常规");
    public static string SettingsAutostart => Lang.T("Start with Windows", "开机时自动启动");
    public static string SettingsRestorable => Lang.T("Closed pins that can be brought back", "可恢复的已关闭贴图数");
    public static string SettingsOpacity => Lang.T("Opacity of new pins (%)", "新贴图的不透明度（%）");
    public static string SettingsCapture => Lang.T("Capture", "截图");
    public static string SettingsDetectWindows => Lang.T("Detect windows", "自动检测窗口");
    public static string SettingsEnterAction => Lang.T("Enter key", "按 Enter 时");
    public static string SettingsDoubleClickAction => Lang.T("Double-click", "左键双击选区时");
    public static string SettingsMiddleClickAction => Lang.T("Middle click", "中键单击选区时");
    public static string SettingsWheelWidth => Lang.T("Mouse wheel changes the stroke width while annotating", "标注时用滚轮调整画笔粗细");
    public static string SettingsOutput => Lang.T("Output", "输出");
    public static string SettingsQuickDirectory => Lang.T("Quick save folder", "快速保存目录");
    public static string SettingsTemplate => Lang.T("File name template", "文件名模板");
    public static string SettingsAutoSave => Lang.T("Also save every successful capture automatically", "每次成功截图后自动保存一份");
    public static string SettingsAutoDirectory => Lang.T("Auto save folder", "自动保存目录");
    public static string SettingsHexUpper => Lang.T("HEX color values in uppercase", "HEX 颜色值用大写字母");
    public static string SettingsDefaults => Lang.T("Restore defaults", "恢复默认");
    public static string SettingsOpenFile => Lang.T("Open config file", "打开配置文件");
    public static string SettingsOk => Lang.T("OK", "确定");
    public static string SettingsCancel => Lang.T("Cancel", "取消");
    public static string ActionCopy => Lang.T("Copy", "复制");
    public static string ActionPin => Lang.T("Pin to screen", "贴到屏幕");
    public static string ActionSave => Lang.T("Save as file", "保存为文件");
    public static string ActionQuickSave => Lang.T("Quick save", "快速保存");
    public static string ActionNone => Lang.T("Nothing", "不做任何事");
    public static string SettingsNotWritableTitle => Lang.T("Settings could not be saved", "设置无法保存");
    public static string SettingsNotWritable => Lang.T("The config file cannot be written; this change will not be kept.", "配置文件不可写，本次修改不会保留。");
    public static string SettingsUnreadableTitle => Lang.T("The config file is not valid", "配置文件格式有误");
    public static string SettingsUnreadable => Lang.T("settings.json could not be parsed and was left as it is. Changes to the settings are not saved until it is fixed.", "settings.json 无法解析，已保持原样未作改动。修正之前，设置的修改不会被保存。");

    // The interface language (spec 05 §5.7). Each language is named in its own language.
    public static string SettingsLanguage => Lang.T("Language", "语言");
    // {0} the name of the language "system" resolves to
    public static string LanguageSystem => Lang.T("System ({0})", "跟随系统（{0}）");
}
