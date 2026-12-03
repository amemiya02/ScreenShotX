namespace ScreenShotX.App;

/// <summary>
/// User-visible text. Kept in one place so it can move to a proper localisation
/// mechanism later; nothing outside this file should contain UI wording.
/// </summary>
internal static partial class Strings
{
    public const string AppName = "ScreenShotX";
    public const string MenuSnip = "截屏";
    public const string MenuExit = "退出";
    public const string MenuPaste = "贴图";
    public const string MenuTogglePins = "隐藏 / 显示所有贴图";
    public const string MenuDisableHotkeys = "禁用快捷键";
    public const string MenuPreferences = "首选项…";
    public const string CommandSnipAndCopy = "截屏并复制";
    public const string TipNoHotkey = "未设置快捷键";
    public const string TipPinCount = "贴图：{0} 张";
    public const string HotkeyFailedTitle = "快捷键注册失败";
    // {0} command name, {1} key
    public const string HotkeyInUse = "{0}：{1} 已被其他程序占用";
    public const string HotkeyFailedOther = "{0}：{1} 注册失败";
    public const string HotkeyInvalid = "{0}：“{1}”不是有效的快捷键";
    public const string HotkeyTooSimple = "{0}：{1} 是常用按键，需先在设置中允许简单按键";
    public const string HotkeyFailedHint = "可以在首选项里换一个快捷键，或先从托盘图标操作。";
    public const string PinCopy = "复制图像";
    public const string PinCopyText = "复制文字";
    public const string PinReplace = "用剪贴板内容替换";
    public const string PinSave = "保存为…";
    public const string PinQuickSave = "快捷保存";
    public const string PinZoom = "缩放";
    public const string PinImage = "图像处理";
    public const string PinRotateRight = "顺时针旋转 90°";
    public const string PinRotateLeft = "逆时针旋转 90°";
    public const string PinFlipHorizontal = "水平翻转";
    public const string PinFlipVertical = "垂直翻转";
    public const string PinGrayscale = "灰度";
    public const string PinInvert = "反色";
    public const string PinThumbnail = "缩略图";
    public const string PinAnnotate = "标注";
    public const string PinClickThrough = "鼠标穿透";
    public const string PinClose = "关闭";
    public const string PinDestroy = "销毁";
    public const string CommandClickThrough = "鼠标穿透开关";
    public const string SettingsTitle = "ScreenShotX 首选项";
    public const string SettingsHotkeys = "全局快捷键";
    public const string SettingsHotkeysEnabled = "启用全局快捷键";
    public const string SettingsAllowSimple = "允许把单个字母、数字等简单按键设为全局快捷键";
    public const string SettingsPins = "贴图";
    public const string SettingsGeneral = "常规";
    public const string SettingsAutostart = "开机时自动启动";
    public const string SettingsRestorable = "可恢复的已关闭贴图数";
    public const string SettingsOpacity = "新贴图的不透明度（%）";
    public const string SettingsCapture = "截屏";
    public const string SettingsDetectWindows = "自动检测窗口";
    public const string SettingsEnterAction = "按 Enter 时";
    public const string SettingsDoubleClickAction = "左键双击选区时";
    public const string SettingsMiddleClickAction = "中键单击选区时";
    public const string SettingsWheelWidth = "标注时用滚轮调整画笔粗细";
    public const string SettingsOutput = "输出";
    public const string SettingsQuickDirectory = "快捷保存目录";
    public const string SettingsTemplate = "文件名模板";
    public const string SettingsAutoSave = "每次成功截图后自动保存一份";
    public const string SettingsAutoDirectory = "自动保存目录";
    public const string SettingsHexUpper = "HEX 颜色值用大写字母";
    public const string SettingsDefaults = "恢复默认";
    public const string SettingsOpenFile = "打开配置文件";
    public const string SettingsOk = "确定";
    public const string SettingsCancel = "取消";
    public const string ActionCopy = "复制";
    public const string ActionPin = "贴到屏幕";
    public const string ActionSave = "保存为文件";
    public const string ActionQuickSave = "快捷保存";
    public const string ActionNone = "不做任何事";
    public const string SettingsNotWritableTitle = "设置无法保存";
    public const string SettingsNotWritable = "配置文件不可写，本次修改不会保留。";
    public const string SettingsUnreadableTitle = "配置文件格式有误";
    public const string SettingsUnreadable = "settings.json 无法解析，已保持原样未作改动。修正之前，设置的修改不会被保存。";
}
