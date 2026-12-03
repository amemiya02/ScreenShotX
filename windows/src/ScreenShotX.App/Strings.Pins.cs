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
}
