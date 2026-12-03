namespace ScreenShotX.App;

// User-visible text of the capture screen: key hints, notices, the region preset menu.
internal static partial class Strings
{
    public const string NoticeElements = "检测界面元素";
    public const string NoticeWindows = "检测窗口";
    public const string NoticeWhiteboardEscape = "再按一次 Esc 退出白板";
    // {0} preset name
    public const string NoticePresetSaved = "已保存区域预设“{0}”";
    public const string PresetNone = "（还没有区域预设）";
    public const string PresetSave = "把当前尺寸存为预设…";
    public const string PresetRemove = "删除预设";

    // The key hints (spec 01 §1.4): keys on the left, what they do on the right.
    public static readonly (string Keys, string Text)[] TipsNoRegion =
    [
        ("W A S D", "把指针移动 1 像素"),
        ("Tab", "切换检测窗口 / 界面元素"),
        ("Ctrl+A", "选取当前屏幕 / 全部屏幕"),
        ("R / Shift+R", "使用之前的截图区域"),
        (", / .", "回看截图历史"),
        ("` / !", "显示 / 隐藏鼠标指针"),
        ("Alt", "按住显示放大镜，轻按切换辅助线"),
        ("C / Shift", "复制颜色值 / 切换颜色格式"),
        ("F5", "重新冻结屏幕"),
        ("P", "区域预设"),
    ];

    public static readonly (string Keys, string Text)[] TipsRegion =
    [
        ("↑ ← ↓ →", "把选区移动 1 像素"),
        ("Ctrl / Shift + 方向键", "扩大 / 缩小选区"),
        ("拖动时按住 Space", "移动整个选区"),
        ("Space", "显示 / 隐藏工具栏"),
        ("V", "复制选区尺寸"),
        ("P", "区域预设（也可点击尺寸标签）"),
        ("T / B / E", "文字 / 画笔 / 橡皮擦"),
        ("Enter / Ctrl+C", "复制"),
        ("Ctrl+T / Ctrl+S", "贴到屏幕 / 保存"),
        ("F5", "重新冻结屏幕"),
        ("Esc", "退出截屏"),
    ];

    public static readonly (string Keys, string Text)[] TipsAnnotating =
    [
        ("滚轮 / [ ] / 1 2", "调整粗细或字号"),
        ("Tab", "切换同组的另一种形状"),
        ("Shift", "正方形、正圆或 45° 方向"),
        ("单击（直线 / 箭头）", "逐点画折线，双击或右键结束"),
        ("单击已有标注", "选中后可拖动、调整"),
        ("方向键 / Delete", "移动 / 删除选中的标注"),
        ("Ctrl+Z / Ctrl+Y", "撤销 / 重做"),
        ("Ctrl+Shift+Z", "清除全部标注"),
        ("右键", "结束当前标注，再按退出工具"),
        ("Space", "显示 / 隐藏工具栏"),
    ];

    public static readonly (string Keys, string Text)[] TipsPin =
    [
        ("T / B / E", "文字 / 画笔 / 橡皮擦"),
        ("Space", "显示 / 隐藏工具栏"),
        ("Enter", "把标注写回贴图"),
        ("Esc", "放弃标注"),
    ];
}
