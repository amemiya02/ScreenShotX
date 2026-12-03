namespace ScreenShotX.App;

// User-visible text of the pin features: groups, selection, transparency, hints.
internal static partial class Strings
{
    public static string CommandSwitchGroup => Lang.T("Switch to the next pin group", "切换到下一个贴图分组");
    public static string MenuNextGroup => Lang.T("Switch to the next pin group", "切换到下一个贴图分组");
    public static string MenuRestorePins => Lang.T("Restore off-screen pins", "找回屏幕外的贴图");
    public static string MenuGroups => Lang.T("Pin groups", "贴图分组");
    // {0} group name, {1} number of pins
    public static string MenuGroupEntry => Lang.T("{0} ({1})", "{0}（{1}）");
    public static string MenuNewGroup => Lang.T("New pin group…", "新建贴图分组…");
    public static string MenuRenameGroup => Lang.T("Rename current group…", "重命名当前分组…");
    public static string MenuCloseGroup => Lang.T("Close current group…", "关闭当前分组…");
    public static string MenuGroupRename => Lang.T("Rename…", "重命名…");
    public static string MenuGroupClose => Lang.T("Close this group…", "关闭此分组…");
    public static string MenuClearGroup => Lang.T("Clear current group…", "清空当前分组…");
    // {0} group name
    public static string TipGroup => Lang.T(" [{0}]", " [{0}]");

    public static string GroupNewTitle => Lang.T("New pin group", "新建贴图分组");
    public static string GroupRenameTitle => Lang.T("Rename pin group", "重命名贴图分组");
    public static string GroupNameLabel => Lang.T("Pin group name:", "贴图分组名称：");
    // {0} group name
    public static string GroupExists => Lang.T("A pin group named “{0}” already exists.", "已经有名为“{0}”的贴图分组。");
    // {0} group name, {1} number of pins
    public static string ConfirmCloseGroup => Lang.T("Closing the pin group “{0}” destroys its {1} pins, and they cannot be brought back. Close it?", "关闭贴图分组“{0}”会销毁其中的 {1} 张贴图，且无法恢复。确定关闭吗？");
    // {0} number of pins
    public static string ConfirmClearGroup => Lang.T("All {0} pins of the current group will be destroyed and cannot be brought back. Continue?", "将销毁当前分组的全部 {0} 张贴图，且无法恢复。确定吗？");
    public static string LastGroup => Lang.T("At least one pin group must remain.", "至少要保留一个贴图分组。");

    // {0} group name, {1} number of pins
    public static string HintGroup => Lang.T("Pin group: {0} ({1} pins)", "贴图分组：{0}（{1} 张）");
    public static string HintOnlyOneGroup => Lang.T("There is only one pin group", "只有一个贴图分组");
    public static string HintClickThroughOn => Lang.T("Click-through: on", "鼠标穿透：开");
    public static string HintClickThroughOff => Lang.T("Click-through: off", "鼠标穿透：关");
    public static string HintClickThroughAllOff => Lang.T("Click-through off for all pins", "已关闭所有贴图的鼠标穿透");
    public static string HintAlreadyPinned => Lang.T("This content is already pinned", "这份内容已经贴在屏幕上了");
    // {0} number of pins moved
    public static string HintRestored => Lang.T("{0} pins brought back", "已找回 {0} 张贴图");
    public static string HintNothingOffScreen => Lang.T("No pins are off-screen", "没有屏幕外的贴图");

    public static string PinMoveToGroup => Lang.T("Move to group", "移到贴图分组");
    public static string PinBackground => Lang.T("Transparent areas", "透明区域");
    public static string PinBackgroundTransparent => Lang.T("Transparent (click through)", "透明（可点穿）");
    public static string PinBackgroundPseudo => Lang.T("Transparent (draggable)", "透明（可拖动）");
    public static string PinBackgroundDark => Lang.T("Dark checkerboard", "深色棋盘格");
    public static string PinBackgroundLight => Lang.T("Light checkerboard", "浅色棋盘格");
    public static string PinSmoothScaling => Lang.T("Smooth scaling", "平滑缩放");
    public static string PinSelectAll => Lang.T("Select all pins", "全选贴图");
    // {0} number of selected pins
    public static string PinCloseSelected => Lang.T("Close {0} selected pins", "关闭选中的 {0} 张");
    public static string PinDestroySelected => Lang.T("Destroy {0} selected pins", "销毁选中的 {0} 张");
    // {0} number of pins
    public static string ConfirmClose => Lang.T("Close the {0} selected pins?", "确定关闭选中的 {0} 张贴图吗？");
    // {0} number of pins, {1} how many can be brought back
    public static string ConfirmCloseSomeLost => Lang.T("Close the {0} selected pins? Only the last {1} can be brought back; the rest are destroyed.", "确定关闭选中的 {0} 张贴图吗？关闭后只能恢复最近的 {1} 张，其余将被销毁。");
    public static string ConfirmDestroy => Lang.T("Destroy the {0} selected pins? This cannot be undone.", "确定销毁选中的 {0} 张贴图吗？此操作无法恢复。");

    public static string PinShadow => Lang.T("Shadow", "阴影");
    public static string PinSolo => Lang.T("Show only this pin", "只显示这张贴图");
    // {0} number of selected pins
    public static string PinSoloSelected => Lang.T("Show only the {0} selected", "只显示选中的 {0} 张");
    public static string PinEndSolo => Lang.T("Show all pins", "显示全部贴图");
    public static string PinOneDesktop => Lang.T("Show on this virtual desktop only", "只在当前虚拟桌面显示");
    public static string PinPrint => Lang.T("Print…", "打印…");
    public static string PinReplaceByFile => Lang.T("Replace by file…", "替换为文件…");
    public static string PinViewInFolder => Lang.T("View in folder", "在文件夹中查看");
    public static string PinFileFilter => Lang.T("Image files", "图片文件");
    // {0} number of pins put aside
    public static string HintSolo => Lang.T("Only the selected pins are shown; {0} others are hidden for now", "只显示所选贴图，其余 {0} 张已暂时隐藏");
    public static string HintNotAnImage => Lang.T("This file is not an image that can be read", "这个文件不是可以读取的图片");
    public static string HintNoTextToPaste => Lang.T("The clipboard has no text to convert", "剪贴板里没有可以转换的文字");
    public static string HintPasteKeysHeld => Lang.T("Clipboard converted; release the keys and paste yourself", "已转换剪贴板内容，请松开按键后自行粘贴");
    public static string HintNoPreviousGroup => Lang.T("There is no previous pin group", "没有上一个贴图分组");

    public static string MenuEndSolo => Lang.T("Show all pins (end solo view)", "显示全部贴图（结束单独显示）");
    public static string MenuClickThroughOff => Lang.T("Turn off click-through for all pins", "关闭所有贴图的鼠标穿透");
    public static string MenuPreviousGroup => Lang.T("Switch to the previous pin group", "切换到上一个贴图分组");
    public static string MenuManageGroups => Lang.T("Manage pin groups…", "管理贴图分组…");
    public static string MenuGroupSwitch => Lang.T("Switch to this group", "切换到此分组");

    public static string GroupManagerTitle => Lang.T("Manage pin groups", "管理贴图分组");
    public static string GroupManagerSwitch => Lang.T("Switch", "切换");
    public static string GroupManagerNew => Lang.T("New…", "新建…");
    public static string GroupManagerRename => Lang.T("Rename…", "重命名…");
    public static string GroupManagerClose => Lang.T("Close…", "关闭…");
    public static string GroupManagerUp => Lang.T("Move up", "上移");
    public static string GroupManagerDown => Lang.T("Move down", "下移");
    public static string GroupManagerDone => Lang.T("Done", "完成");
    // {0} group name, {1} number of pins; the current group gets the mark in front
    public static string GroupManagerEntry => Lang.T("{0} ({1} pins)", "{0}（{1} 张）");
    public static string GroupManagerCurrent => Lang.T("● ", "● ");
    public static string GroupManagerOther => Lang.T("    ", "    ");

    public static string CommandPasteAsImage => Lang.T("Paste text as an image", "将文字作为图片粘贴");
    public static string CommandPasteAsText => Lang.T("Paste as plain text", "粘贴为纯文本");
    public static string SettingsPinAllDesktops => Lang.T("Show new pins on all virtual desktops", "新贴图显示在所有虚拟桌面");
}
