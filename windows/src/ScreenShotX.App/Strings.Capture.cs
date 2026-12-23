namespace ScreenShotX.App;

// User-visible text of the capture screen: key hints, notices, the region preset menu.
internal static partial class Strings
{
    public static string NoticeElements => Lang.T("Detecting interface elements", "检测界面元素");
    public static string NoticeWindows => Lang.T("Detecting windows", "检测窗口");
    public static string NoticeWhiteboardEscape => Lang.T("Press Esc again to leave the whiteboard", "再按一次 Esc 退出白板");
    // {0} preset name
    public static string NoticePresetSaved => Lang.T("Region preset “{0}” saved", "已保存区域预设“{0}”");
    public static string PresetNone => Lang.T("(No region presets yet)", "（还没有区域预设）");
    public static string PresetSave => Lang.T("Save current size as a preset…", "把当前尺寸存为预设…");
    public static string PresetRemove => Lang.T("Remove preset", "删除预设");
    public static string PresetTypeSize => Lang.T("Type a size…", "输入尺寸…");
    public static string RatioMenu => Lang.T("Fixed aspect ratio", "固定宽高比");
    public static string RatioFree => Lang.T("Free", "不固定");
    public static string RatioCurrent => Lang.T("Keep current ratio", "保持当前比例");
    public static string NoticeBadSize => Lang.T("Type “width × height”, for example 800 × 600", "请输入“宽 × 高”，例如 800 × 600");
    public static string NoticeConfirmEscape => Lang.T("There are unsaved annotations; press Esc again to leave", "有未保存的标注，再按一次 Esc 退出");

    public static string NoticeNotDelivered => Lang.T("The picture could not be finished. Everything is still here; try again.", "图片未能完成。内容都还在，请重试。");
    public static string NoticeNotRefreshed => Lang.T("The screen could not be frozen again", "未能重新冻结屏幕");
    public static string ScreensChangedTitle => Lang.T("Capture closed", "截图已关闭");
    public static string ScreensChanged => Lang.T("The screens have changed. Click here to save the annotated picture.", "屏幕配置已改变。点击此处保存带标注的图片。");

    // Text recognition (spec 01 §1.10).
    public static string OcrWorking => Lang.T("Recognizing text…", "正在识别文字…");
    // {0} how many characters
    public static string OcrCodeCopied => Lang.T("QR code content copied ({0} characters)", "已复制二维码内容（{0} 个字符）");
    public static string OcrNothing => Lang.T("No text or QR code found", "未识别到文字或二维码");
    // {0} number of characters
    public static string OcrCopied => Lang.T("Text copied ({0} characters)", "已复制文字（{0} 个字符）");
    public static string OcrIncomplete => Lang.T("Text copied ({0} characters), but part of the picture could not be read", "已复制文字（{0} 个字符），但图片有一部分无法识别");
    public static string OcrNoLanguage => Lang.T("No text recognition language is installed (Settings → Time & language → Language & region)", "系统没有安装文字识别语言包（设置 → 时间和语言 → 语言和区域）");
    public static string OcrFailed => Lang.T("Text recognition failed", "文字识别失败");

    // Scrolling capture (spec 01 §1.15): notices of the capture screen, then the panel's one line.
    public static string NoticeScrollAnnotations => Lang.T("Annotations cannot be carried into a scrolling capture; undo them first", "滚动截图不能带上标注，请先撤销");
    // {0} the shortest side allowed, in pixels
    public static string NoticeScrollTooSmall => Lang.T("A scrolling capture needs a region of at least {0} × {0}", "滚动截图的区域至少要 {0} × {0}");
    public static string ScrollStart => Lang.T("Scroll down inside the frame", "请在框内向下滚动");
    public static string ScrollGoOn => Lang.T("Keep scrolling. Enter finishes, Esc cancels", "可继续滚动，Enter 完成，Esc 取消");
    public static string ScrollLost => Lang.T("Scrolled too far. Go back up a little", "滚动得太远了，请往回滚一点");
    public static string ScrollFull => Lang.T("The picture has reached its largest size", "图片已达到最大尺寸");
    public static string ScrollAutoRunning => Lang.T("Scrolling by itself. Move the pointer out of the frame to stop", "正在自动滚动，把指针移出框外即可停止");
    public static string ScrollAutoEnd => Lang.T("End of the content reached", "已滚动到内容末尾");
    public static string ScrollAutoUnmoved => Lang.T("The wheel moves nothing here. If there is more, scroll it by hand", "滚轮在这里不起作用；如果还有内容，请手动滚动");
    public static string ScrollAutoLost => Lang.T("Its steps are too long to follow. Scroll by hand, slowly", "自动滚动的步子太大，请慢慢手动滚动");
    public static string ScrollEscapeAgain => Lang.T("Press Esc again to leave without a picture", "再按一次 Esc 放弃图片并退出");
    public static string ScrollAutoStart => Lang.T("Scroll by itself", "自动滚动");
    public static string ScrollAutoStop => Lang.T("Stop scrolling", "停止滚动");
    public static string ScrollCancel => Lang.T("Leave without a picture", "放弃图片并退出");
    public static string ScrollPin => Lang.T("Pin to screen", "贴到屏幕");
    public static string ScrollSave => Lang.T("Save · Shift+click: quick save", "保存 · Shift+单击：快速保存");
    public static string ScrollCopy => Lang.T("Copy", "复制");
    public static string ScrollDeliver => Lang.T("Finish", "完成");
    // {0} what the button does
    public static string ScrollWithEnter => Lang.T("{0} (Enter)", "{0}（Enter）");
    public static string ScrollFailed => Lang.T("The scrolling capture could not start", "滚动截图无法开始");
    public static string ScrollNotCopiedTitle => Lang.T("Not copied", "未能复制");
    public static string ScrollNotCopied => Lang.T("The clipboard is in use by another program, or memory is short. The scrolling capture is still open; try again.", "剪贴板正被其他程序占用，或内存不足。滚动截图仍然开着，请再试一次。");
    // {0} file
    public static string ScrollNotSaved => Lang.T("{0} cannot be written. The scrolling capture is still open; save it elsewhere.", "无法写入 {0}。滚动截图仍然开着，请存到别处。");
    public static string ScrollNotDelivered => Lang.T("The picture could not be shown on the screen. Click here to save it.", "图片无法贴到屏幕上。点击此处保存。");
    public static string ScrollNoMemoryTitle => Lang.T("Not enough memory", "内存不足");
    public static string ScrollNoMemory => Lang.T("The scrolling capture is too large to be put together. Close some programs and try again.", "滚动截图太大，无法拼合。请关闭一些程序后重试。");

    // Labels of the toolbar (spec 02 §2.7): the name, then the shortcut. {0} is the value.
    public static string TipLineWidth => Lang.T("Width {0} (wheel / [ ])", "粗细 {0}（滚轮 / [ ]）");
    public static string TipFontSize => Lang.T("Font size {0} (wheel / [ ])", "字号 {0}（滚轮 / [ ]）");
    public static string TipStrength => Lang.T("Strength {0} (wheel / [ ])", "强度 {0}（滚轮 / [ ]）");
    public static string TipOpacity => Lang.T("Opacity {0}%", "不透明度 {0}%");
    public static string TipModeBrush => Lang.T("Brush mode (click for rectangle)", "画笔模式（点击改为矩形）");
    public static string TipModeBox => Lang.T("Rectangle mode (click for brush)", "矩形模式（点击改为画笔）");

    /// <summary>The label of the check mark that puts the annotations into the pin being annotated.</summary>
    public static string TipIntoPin => Lang.T("Write into the pin (Enter / Ctrl+T)", "写回贴图（Enter / Ctrl+T）");

    public static string ToolbarTip(ToolbarButton button) => button switch
    {
        ToolbarButton.Rectangle => Lang.T("Rectangle (Tab: ellipse)", "矩形（Tab 切换椭圆）"),
        ToolbarButton.Ellipse => Lang.T("Ellipse (Tab: rectangle)", "椭圆（Tab 切换矩形）"),
        ToolbarButton.Line => Lang.T("Line (Tab: arrow)", "直线（Tab 切换箭头）"),
        ToolbarButton.Arrow => Lang.T("Arrow (Tab: line)", "箭头（Tab 切换直线）"),
        ToolbarButton.Pen => Lang.T("Pencil (B)", "画笔（B）"),
        ToolbarButton.Marker => Lang.T("Marker", "记号笔"),
        ToolbarButton.Mosaic => Lang.T("Mosaic", "马赛克"),
        ToolbarButton.Blur => Lang.T("Blur", "模糊"),
        ToolbarButton.Text => Lang.T("Text (T)", "文字（T）"),
        ToolbarButton.Number => Lang.T("Step number", "序号"),
        ToolbarButton.Eraser => Lang.T("Eraser (E)", "橡皮擦（E）"),
        ToolbarButton.Undo => Lang.T("Undo (Ctrl+Z)", "撤销（Ctrl+Z）"),
        ToolbarButton.Redo => Lang.T("Redo (Ctrl+Y)", "重做（Ctrl+Y）"),
        ToolbarButton.Cancel => Lang.T("Leave the capture (Esc)", "退出截图（Esc）"),
        ToolbarButton.Ocr => Lang.T("Copy recognized text and QR codes", "识别文字和二维码并复制"),
        ToolbarButton.Scroll => Lang.T("Scrolling capture (L)", "滚动截图（L）"),
        ToolbarButton.Pin => Lang.T("Pin to screen (Ctrl+T)", "贴到屏幕（Ctrl+T）"),
        ToolbarButton.Save => Lang.T("Save (Ctrl+S) · Shift+click: quick save", "保存（Ctrl+S）· Shift+单击：快速保存"),
        ToolbarButton.Copy => Lang.T("Copy (Ctrl+C)", "复制（Ctrl+C）"),
        _ => "",
    };

    public static string OptionTip(ToolOption option) => option switch
    {
        ToolOption.MoreColors => Lang.T("More colors… (Alt+C takes the color under the pointer)", "更多颜色…（Alt+C 取指针处的颜色）"),
        ToolOption.LineStyle => Lang.T("Line style: solid / dashed / dotted", "线型：实线 / 虚线 / 点线"),
        ToolOption.Filled => Lang.T("Filled", "填充"),
        ToolOption.Rounded => Lang.T("Rounded corners", "圆角"),
        ToolOption.Bold => Lang.T("Bold", "粗体"),
        ToolOption.Italic => Lang.T("Italic", "斜体"),
        ToolOption.Outline => Lang.T("Outline", "描边"),
        ToolOption.Font => Lang.T("Font…", "字体…"),
        _ => "",
    };

    // The key hints (spec 01 §1.13): keys on the left, what they do on the right. Key names
    // (Esc, Tab, Space, Ctrl+…) are not translated; words in the key column are. The short lists
    // hold what helps most at the moment; H shows the long ones.

    private static (string Keys, string Text) TipAll => ("H", Lang.T("All keys", "全部按键"));

    private static string EnterDoes(CaptureAction action) => action switch
    {
        CaptureAction.Pin => ActionPin,
        CaptureAction.Save => ActionSave,
        CaptureAction.QuickSave => ActionQuickSave,
        _ => ActionCopy,
    };

    // Enter first, then the other ways out that have a key.
    private static IEnumerable<(string Keys, string Text)> Outputs(CaptureAction enter)
    {
        if (enter != CaptureAction.None) yield return ("Enter", EnterDoes(enter));
        if (enter != CaptureAction.Copy) yield return ("Ctrl+C", ActionCopy);
        if (enter != CaptureAction.Pin) yield return ("Ctrl+T", ActionPin);
        if (enter != CaptureAction.Save) yield return ("Ctrl+S", ActionSave);
    }

    public static (string Keys, string Text)[] TipsNoRegion =>
    [
        (Lang.T("Click", "单击"), Lang.T("Take what is highlighted", "选取高亮的部分")),
        (Lang.T("Drag", "拖动"), Lang.T("Draw a region", "框选区域")),
        ("Tab", Lang.T("Windows / their parts", "窗口 / 界面元素")),
        ("R", Lang.T("The last region again", "上一次的区域")),
        ("Alt", Lang.T("Hold for the magnifier", "按住显示放大镜")),
        TipAll,
    ];

    public static (string Keys, string Text)[] TipsRegion(CaptureAction enter) =>
        [.. Outputs(enter), (Lang.T("Right-click", "右键"), Lang.T("Choose another region", "重新选择区域")), TipAll];

    public static (string Keys, string Text)[] TipsScroll =>
    [
        ("Enter / L", Lang.T("Start the scrolling capture", "开始滚动截图")),
        (Lang.T("Right-click", "右键"), Lang.T("Choose another region", "重新选择区域")),
        TipAll,
    ];

    public static (string Keys, string Text)[] TipsAnnotating =>
    [
        (Lang.T("Wheel", "滚轮"), Lang.T("Size", "粗细或字号")),
        ("Shift", Lang.T("Square, circle or 45° steps", "正方形、正圆或 45° 方向")),
        (Lang.T("Ctrl+click", "Ctrl+单击"), Lang.T("Pick up an annotation", "选中已有标注")),
        ("Ctrl+Z", Lang.T("Undo", "撤销")),
        (Lang.T("Right-click", "右键"), Lang.T("Leave the tool", "退出工具")),
        TipAll,
    ];

    public static (string Keys, string Text)[] KeysNoRegion =>
    [
        (Lang.T("Click, Space / drag", "单击、Space / 拖动"), Lang.T("Take what is highlighted / draw a region", "选取高亮的部分 / 框选区域")),
        ("W A S D", Lang.T("Move the pointer by 1 pixel", "把指针移动 1 像素")),
        ("Tab", Lang.T("Detect windows / interface elements", "切换检测窗口 / 界面元素")),
        ("Ctrl+A", Lang.T("Select this screen / all screens", "选取当前屏幕 / 全部屏幕")),
        ("R / Shift+R", Lang.T("Reuse a previous region", "使用之前的截图区域")),
        (", / .", Lang.T("Replay capture history", "回看截图历史")),
        ("` / !", Lang.T("Show / hide the mouse pointer", "显示 / 隐藏鼠标指针")),
        ("Alt", Lang.T("Hold for the magnifier, tap for the cross lines", "按住显示放大镜，轻按切换辅助线")),
        ("C / Shift", Lang.T("Copy the color value / switch format", "复制颜色值 / 切换颜色格式")),
        ("F5", Lang.T("Freeze the screen again", "重新冻结屏幕")),
        ("P", Lang.T("Region presets, type a size, aspect ratio", "区域预设、输入尺寸、固定宽高比")),
        (Lang.T("Wheel", "滚轮"), Lang.T("Parent / child interface element", "界面元素的上一级 / 下一级")),
        (Lang.T("Shift while dragging", "拖动时按住 Shift"), Lang.T("Square selection", "正方形选区")),
        ("Esc", Lang.T("Leave the capture", "退出截图")),
    ];

    public static (string Keys, string Text)[] KeysRegion(CaptureAction enter) =>
    [
        .. Outputs(enter),
        ("↑ ← ↓ →", Lang.T("Move the selection by 1 pixel", "把选区移动 1 像素")),
        (Lang.T("Ctrl / Shift + arrows", "Ctrl / Shift + 方向键"), Lang.T("Grow / shrink the selection", "扩大 / 缩小选区")),
        (Lang.T("Space while dragging", "拖动时按住 Space"), Lang.T("Move the whole selection", "移动整个选区")),
        ("Space", Lang.T("Show / hide the toolbar", "显示 / 隐藏工具栏")),
        ("Ctrl+A", Lang.T("Select this screen / all screens", "选取当前屏幕 / 全部屏幕")),
        ("R / Shift+R", Lang.T("Reuse a previous region", "使用之前的截图区域")),
        (", / .", Lang.T("Replay capture history", "回看截图历史")),
        ("` / !", Lang.T("Show / hide the mouse pointer", "显示 / 隐藏鼠标指针")),
        ("V", Lang.T("Copy the selection size", "复制选区尺寸")),
        ("Ctrl+P", Lang.T("Print", "打印")),
        ("P", Lang.T("Region presets (or click the size label)", "区域预设（也可点击尺寸标签）")),
        ("T / B / E", Lang.T("Text / pencil / eraser", "文字 / 画笔 / 橡皮擦")),
        ("L", Lang.T("Scrolling capture", "滚动截图")),
        ("Ctrl+Shift+S", ActionQuickSave),
        ("F5", Lang.T("Freeze the screen again", "重新冻结屏幕")),
        (Lang.T("Right-click", "右键"), Lang.T("Choose another region", "重新选择区域")),
        ("Esc", Lang.T("Leave the capture", "退出截图")),
    ];

    public static (string Keys, string Text)[] KeysAnnotating =>
    [
        (Lang.T("Wheel / [ ] / 1 2", "滚轮 / [ ] / 1 2"), Lang.T("Change the width or font size", "调整粗细或字号")),
        ("Tab", Lang.T("The other shape of the pair", "切换同组的另一种形状")),
        ("Shift", Lang.T("Square, circle or 45° steps", "正方形、正圆或 45° 方向")),
        (Lang.T("Click (line / arrow)", "单击（直线 / 箭头）"), Lang.T("Polyline; double-click or right-click ends it", "逐点画折线，双击或右键结束")),
        (Lang.T("Click an annotation", "单击已有标注"), Lang.T("Pick it up to drag or adjust it", "选中后可拖动、调整")),
        (Lang.T("Ctrl+click", "Ctrl+单击"), Lang.T("Pick up any annotation, strokes too", "选中任意标注，包括笔画和折线")),
        (Lang.T("Shift+wheel", "Shift+滚轮"), Lang.T("Enlarge / shrink the picked-up annotation", "放大 / 缩小选中的标注")),
        ("Alt+C", Lang.T("Take the color under the pointer", "取指针处的颜色")),
        (Lang.T("Arrows / Delete", "方向键 / Delete"), Lang.T("Move / delete the picked-up annotation", "移动 / 删除选中的标注")),
        ("Ctrl+Z / Ctrl+Y", Lang.T("Undo / redo", "撤销 / 重做")),
        ("Ctrl+Shift+Z", Lang.T("Clear all annotations", "清除全部标注")),
        (Lang.T("Right-click", "右键"), Lang.T("End the annotation; again leaves the tool", "结束当前标注，再按退出工具")),
        ("T / B / E", Lang.T("Text / pencil / eraser", "文字 / 画笔 / 橡皮擦")),
        ("Space", Lang.T("Show / hide the toolbar", "显示 / 隐藏工具栏")),
        ("Enter / Esc", Lang.T("Finish / discard", "完成 / 放弃")),
    ];

    public static (string Keys, string Text)[] TipsPin =>
    [
        ("T / B / E", Lang.T("Text / pencil / eraser", "文字 / 画笔 / 橡皮擦")),
        ("Space", Lang.T("Show / hide the toolbar", "显示 / 隐藏工具栏")),
        ("Enter", Lang.T("Write the annotations into the pin", "把标注写回贴图")),
        ("Esc", Lang.T("Discard the annotations", "放弃标注")),
    ];
}
