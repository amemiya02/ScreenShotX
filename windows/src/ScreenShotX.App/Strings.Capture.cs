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
    public const string PresetTypeSize = "输入尺寸…";
    public const string RatioMenu = "固定宽高比";
    public const string RatioFree = "不固定";
    public const string RatioCurrent = "保持当前比例";
    public const string NoticeBadSize = "请输入“宽 × 高”，例如 800 × 600";
    public const string NoticeConfirmEscape = "有未保存的标注，再按一次 Esc 退出";

    // Text recognition (spec 01 §1.10).
    public const string OcrWorking = "正在识别文字…";
    public const string OcrNothing = "未识别到文字";
    // {0} number of characters
    public const string OcrCopied = "已复制文字（{0} 个字符）";
    public const string OcrNoLanguage = "系统没有安装文字识别语言包（设置 → 时间和语言 → 语言和区域）";
    public const string OcrFailed = "文字识别失败";

    // Labels of the toolbar (spec 02 §2.7): the name, then the shortcut. {0} is the value.
    public const string TipLineWidth = "粗细 {0}（滚轮 / [ ]）";
    public const string TipFontSize = "字号 {0}（滚轮 / [ ]）";
    public const string TipStrength = "强度 {0}（滚轮 / [ ]）";
    public const string TipOpacity = "不透明度 {0}%";
    public const string TipModeBrush = "画笔模式（点击改为矩形）";
    public const string TipModeBox = "矩形模式（点击改为画笔）";

    public static string ToolbarTip(Capture.ToolbarButton button) => button switch
    {
        Capture.ToolbarButton.Rectangle => "矩形（Tab 切换椭圆）",
        Capture.ToolbarButton.Ellipse => "椭圆（Tab 切换矩形）",
        Capture.ToolbarButton.Line => "直线（Tab 切换箭头）",
        Capture.ToolbarButton.Arrow => "箭头（Tab 切换直线）",
        Capture.ToolbarButton.Pen => "画笔（B）",
        Capture.ToolbarButton.Marker => "记号笔",
        Capture.ToolbarButton.Mosaic => "马赛克",
        Capture.ToolbarButton.Blur => "模糊",
        Capture.ToolbarButton.Text => "文字（T）",
        Capture.ToolbarButton.Number => "序号",
        Capture.ToolbarButton.Eraser => "橡皮擦（E）",
        Capture.ToolbarButton.Undo => "撤销（Ctrl+Z）",
        Capture.ToolbarButton.Redo => "重做（Ctrl+Y）",
        Capture.ToolbarButton.Cancel => "退出截屏（Esc）",
        Capture.ToolbarButton.Ocr => "识别文字并复制",
        Capture.ToolbarButton.Pin => "贴到屏幕（Ctrl+T）",
        Capture.ToolbarButton.Save => "保存（Ctrl+S）· Shift+点击：快速保存",
        Capture.ToolbarButton.Copy => "复制（Ctrl+C）",
        _ => "",
    };

    public static string OptionTip(Capture.ToolOption option) => option switch
    {
        Capture.ToolOption.MoreColors => "更多颜色…（Alt+C 取指针处的颜色）",
        Capture.ToolOption.LineStyle => "线型：实线 / 虚线 / 点线",
        Capture.ToolOption.Filled => "填充",
        Capture.ToolOption.Rounded => "圆角",
        Capture.ToolOption.Bold => "粗体",
        Capture.ToolOption.Italic => "斜体",
        Capture.ToolOption.Outline => "描边",
        Capture.ToolOption.Font => "字体…",
        _ => "",
    };

    // Rows of the preferences window, Capture page.
    public const string SettingsColorFormats = "颜色格式";
    public const string SettingsBlockWinKey = "截屏时屏蔽单独按下的 Win 键";
    public const string SettingsExcludeProcesses = "不检测窗口的程序";
    public const string SettingsConservativeProcesses = "只检测子窗口的程序";
    public const string SettingsColorFormatsHint = "可填 rgb、hex、hsv、hsl、hsi，多项用逗号分隔。";
    public const string SettingsProcessListHint = "填程序的文件名，如 app.exe；多项用逗号分隔。";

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
        ("P", "区域预设、输入尺寸、固定宽高比"),
        ("滚轮", "界面元素的上一级 / 下一级"),
        ("拖动时按住 Shift", "正方形选区"),
    ];

    public static readonly (string Keys, string Text)[] TipsRegion =
    [
        ("↑ ← ↓ →", "把选区移动 1 像素"),
        ("Ctrl / Shift + 方向键", "扩大 / 缩小选区"),
        ("拖动时按住 Space", "移动整个选区"),
        ("Space", "显示 / 隐藏工具栏"),
        ("V", "复制选区尺寸"),
        ("Ctrl+P", "打印"),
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
        ("Ctrl+单击", "选中任意标注，包括笔画和折线"),
        ("Shift+滚轮", "放大 / 缩小选中的标注"),
        ("Alt+C", "取指针处的颜色"),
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
