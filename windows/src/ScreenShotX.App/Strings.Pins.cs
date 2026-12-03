namespace ScreenShotX.App;

// User-visible text of the pin features: groups, selection, transparency, hints.
internal static partial class Strings
{
    public const string CommandSwitchGroup = "切换到下一个贴图组";
    public const string MenuNextGroup = "切换到下一个贴图组";
    public const string MenuRestorePins = "找回屏幕外的贴图";
    public const string MenuGroups = "贴图组";
    // {0} group name, {1} number of pins
    public const string MenuGroupEntry = "{0}（{1}）";
    public const string MenuNewGroup = "新建贴图组…";
    public const string MenuRenameGroup = "重命名当前组…";
    public const string MenuCloseGroup = "关闭当前组…";
    public const string MenuGroupRename = "重命名…";
    public const string MenuGroupClose = "关闭此组…";
    public const string MenuClearGroup = "清空当前组…";
    // {0} group name
    public const string TipGroup = " [{0}]";

    public const string GroupNewTitle = "新建贴图组";
    public const string GroupRenameTitle = "重命名贴图组";
    public const string GroupNameLabel = "贴图组名称：";
    // {0} group name
    public const string GroupExists = "已经有名为“{0}”的贴图组。";
    // {0} group name, {1} number of pins
    public const string ConfirmCloseGroup = "关闭贴图组“{0}”会销毁其中的 {1} 张贴图，且无法恢复。确定关闭吗？";
    // {0} number of pins
    public const string ConfirmClearGroup = "将销毁当前组的全部 {0} 张贴图，且无法恢复。确定吗？";
    public const string LastGroup = "至少要保留一个贴图组。";

    // {0} group name, {1} number of pins
    public const string HintGroup = "贴图组：{0}（{1} 张）";
    public const string HintOnlyOneGroup = "只有一个贴图组";
    public const string HintClickThroughOn = "鼠标穿透：开";
    public const string HintClickThroughOff = "鼠标穿透：关";
    public const string HintClickThroughAllOff = "已关闭所有贴图的鼠标穿透";
    public const string HintAlreadyPinned = "这份内容已经贴在屏幕上了";
    // {0} number of pins moved
    public const string HintRestored = "已找回 {0} 张贴图";
    public const string HintNothingOffScreen = "没有屏幕外的贴图";

    public const string PinMoveToGroup = "移到贴图组";
    public const string PinBackground = "透明区域";
    public const string PinBackgroundTransparent = "透明（可点穿）";
    public const string PinBackgroundPseudo = "透明（可拖动）";
    public const string PinBackgroundDark = "深色棋盘格";
    public const string PinBackgroundLight = "浅色棋盘格";
    public const string PinSmoothScaling = "平滑缩放";
    public const string PinSelectAll = "全选贴图";
    // {0} number of selected pins
    public const string PinCloseSelected = "关闭选中的 {0} 张";
    public const string PinDestroySelected = "销毁选中的 {0} 张";
    // {0} number of pins
    public const string ConfirmClose = "确定关闭选中的 {0} 张贴图吗？";
    // {0} number of pins, {1} how many can be brought back
    public const string ConfirmCloseSomeLost = "确定关闭选中的 {0} 张贴图吗？关闭后只能恢复最近的 {1} 张，其余将被销毁。";
    public const string ConfirmDestroy = "确定销毁选中的 {0} 张贴图吗？此操作无法恢复。";

    public const string PinShadow = "阴影";
    public const string PinSolo = "只显示这张贴图";
    // {0} number of selected pins
    public const string PinSoloSelected = "只显示选中的 {0} 张";
    public const string PinEndSolo = "显示全部贴图";
    public const string PinOneDesktop = "只在当前虚拟桌面显示";
    public const string PinPrint = "打印…";
    public const string PinReplaceByFile = "替换为文件…";
    public const string PinViewInFolder = "在文件夹中查看";
    public const string PinFileFilter = "图片文件";
    // {0} number of pins put aside
    public const string HintSolo = "只显示所选贴图，其余 {0} 张已暂时隐藏";
    public const string HintNotAnImage = "这个文件不是可以读取的图片";
    public const string HintNoTextToPaste = "剪贴板里没有可以转换的文字";
    public const string HintPasteKeysHeld = "已转换剪贴板内容，请松开按键后自行粘贴";
    public const string HintNoPreviousGroup = "没有上一个贴图组";

    public const string MenuEndSolo = "显示全部贴图（结束单独显示）";
    public const string MenuClickThroughOff = "关闭所有贴图的鼠标穿透";
    public const string MenuPreviousGroup = "切换到上一个贴图组";
    public const string MenuManageGroups = "管理贴图组…";
    public const string MenuGroupSwitch = "切换到此组";

    public const string GroupManagerTitle = "管理贴图组";
    public const string GroupManagerSwitch = "切换";
    public const string GroupManagerNew = "新建…";
    public const string GroupManagerRename = "重命名…";
    public const string GroupManagerClose = "关闭…";
    public const string GroupManagerUp = "上移";
    public const string GroupManagerDown = "下移";
    public const string GroupManagerDone = "完成";
    // {0} group name, {1} number of pins; the current group gets the mark in front
    public const string GroupManagerEntry = "{0}（{1} 张）";
    public const string GroupManagerCurrent = "● ";
    public const string GroupManagerOther = "    ";

    public const string CommandPasteAsImage = "将文字作为图片粘贴";
    public const string CommandPasteAsText = "粘贴为纯文本";
    public const string SettingsPinAllDesktops = "新贴图显示在所有虚拟桌面";
}
