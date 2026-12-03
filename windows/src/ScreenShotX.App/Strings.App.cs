namespace ScreenShotX.App;

/// <summary>Text for the app-level features: tray, preferences, updates, hot corners, custom capture.</summary>
internal static partial class Strings
{
    // Tray menu
    public const string MenuCustomCapture = "自定义截屏…";
    public const string MenuClearHistory = "清除截屏历史";
    public const string MenuHelp = "帮助";
    public const string MenuCheckUpdates = "检查更新…";
    // {0} version
    public const string MenuDownloadUpdate = "下载新版本 {0}…";

    // Updates. {0} new version, {1} running version
    public const string UpdateTitle = "ScreenShotX 更新";
    public const string UpdateAvailableTitle = "ScreenShotX {0} 已发布";
    public const string UpdateAvailableBalloon = "当前版本为 {1}。点击此处打开下载页面。";
    public const string UpdateAvailableBalloonInstall = "当前版本为 {1}。点击此处安装。";
    // {0} version
    public const string MenuInstallUpdate = "安装新版本 {0}…";
    // {0} running version, {1} why it cannot be installed here
    public const string UpdateOfferInstall = "当前版本为 {0}。ScreenShotX 将下载新版本，校验后替换当前程序并重新启动。贴图和设置都会保留。";
    public const string UpdateOfferPage = "当前版本为 {0}。无法在这里直接安装：{1}";
    public const string UpdateInstallButton = "安装并重启";
    public const string UpdateNotesButton = "查看发布说明";
    public const string UpdatePageButton = "打开下载页面";
    public const string UpdateLaterButton = "以后再说";
    // {0} version, {1} progress
    public const string UpdateDownloading = "正在下载 ScreenShotX {0}… {1}";
    public const string UpdateProgressOf = "{0:0.0} / {1:0.0} MB";
    public const string UpdateProgressSoFar = "{0:0.0} MB";
    public const string UpdateInstalling = "已校验 ScreenShotX {0}，正在安装…";
    public const string UpdateCaptureOpenTitle = "请先完成截屏";
    public const string UpdateFailedTitle = "更新未安装";
    // {0} why
    public const string UpdateFailed = "{0}\n\n当前运行的版本没有任何改动。";

    /// <summary>Why an update cannot be, or was not, installed in place (spec 06 §6.7).</summary>
    public static string UpdateProblemText(UpdateProblem problem) => problem switch
    {
        UpdateProblem.NoPackage => "该版本没有提供 Windows 安装包。",
        UpdateProblem.Unverifiable => "发布页没有给出安装包的校验值（SHA-256），无法校验。",
        UpdateProblem.ForeignAddress => "安装包的下载地址不在本项目的发布页上。",
        UpdateProblem.OddVersion => "该版本号不是纯数字形式，无法与程序文件核对。",
        UpdateProblem.TooLarge => "安装包超出了允许的大小。",
        UpdateProblem.Elevated => "ScreenShotX 正以管理员身份运行，不会自行替换程序文件。",
        UpdateProblem.Signed => "当前程序带有代码签名，此版本无法核对新程序是否出自同一签名者。",
        UpdateProblem.FolderNotWritable => "程序所在的文件夹不可写。",
        UpdateProblem.CaptureOpen => "截屏结束后即可安装更新。",
        UpdateProblem.Cancelled => "下载已取消。",
        UpdateProblem.NoConnection => "下载没有完成，请检查网络后重试。",
        UpdateProblem.ServerError => "发布服务器返回了错误，请稍后重试。",
        UpdateProblem.ForeignRedirect => "下载被转到了不属于发布页的地址，已中止。",
        UpdateProblem.DigestMismatch => "下载的文件与发布页列出的校验值不一致。",
        UpdateProblem.NotAPackage => "下载的文件不是可识别的安装包。",
        UpdateProblem.NoProgram => "安装包中没有（唯一的）ScreenShotX.exe。",
        UpdateProblem.UnsafeName => "安装包中有文件名不安全的文件（可能指向程序文件夹之外），已拒绝整个安装包。",
        UpdateProblem.Damaged => "安装包中的文件已损坏。",
        UpdateProblem.WrongProgram => "安装包中的文件不是 ScreenShotX。",
        UpdateProblem.WrongVersion => "安装包中的程序不是所发布的版本。",
        UpdateProblem.NotReplaced => "无法替换程序文件，原文件均已恢复。",
        UpdateProblem.NotStarted => "新版本未能启动，原文件均已恢复。",
        UpdateProblem.NotRestored => "更新失败，而且有些原来的文件没能放回原处：它们在程序文件夹下的 ScreenShotX.previous 文件夹中。请退出 ScreenShotX 后把其中的文件移回程序文件夹（保留其子文件夹结构）。",
        _ => "",
    };
    public const string UpdateUpToDate = "当前版本 {1} 已是最新版本。";
    public const string UpdateNoConnection = "无法连接到发布服务器，请检查网络后重试。";
    // {0} HTTP status
    public const string UpdateServerError = "发布服务器返回了错误（{0}），请稍后重试。";
    public const string UpdateUnreadable = "无法读取发布服务器的回应。";
    public const string UpdateChecking = "正在检查更新，请稍候…";

    // Sounds and notifications
    public const string QuickSavedTitle = "截图已保存";
    public const string QuickSaveFailedTitle = "快捷保存失败";
    public const string QuickSaveFailed = "无法写入快捷保存目录，请在首选项中检查该目录。";

    // Hot corners
    public const string CornerTopLeft = "左上角";
    public const string CornerTopRight = "右上角";
    public const string CornerBottomLeft = "左下角";
    public const string CornerBottomRight = "右下角";
    public const string CornerProblemTitle = "触发角命令无法识别";
    // {0} corner, {1} what is wrong (in English, from the command-line reader)
    public const string CornerProblem = "{0}：{1}";

    // Preferences: pages
    public const string PageGeneral = "常规";
    public const string PageCapture = "截屏";
    public const string PageOutput = "输出";
    public const string PagePins = "贴图";
    public const string PageHotkeys = "快捷键";
    public const string PageCorners = "触发角";
    public const string PageUpdates = "更新";

    // Preferences: general
    public const string SettingsAutostartAdmin = "以管理员身份启动";
    public const string SettingsAutostartAdminHint = "更改时 Windows 会请求管理员权限；以管理员身份运行的程序前台时，全局快捷键也能响应。";
    public const string SettingsAutoBackup = "自动备份贴图";
    public const string SettingsAutoBackupHint = "退出时保存贴图，下次启动时恢复。更改在重新启动后生效。";
    public const string SettingsConfigFile = "配置文件";
    public const string SettingsOpenFolder = "打开配置文件夹";
    public const string SettingsOpenLog = "打开日志文件";
    public const string SettingsReadOnlyNow = "配置文件当前不可写：修改只在本次运行中有效，不会被保存。";
    public const string SettingsDefaultsPage = "恢复本页默认值";

    // Preferences: capture
    public const string SettingsCaptureCursor = "默认显示截取到的鼠标指针";
    public const string SettingsCancelOnDeactivate = "切换到其他程序时取消截屏";
    public const string SettingsConfirmOnEscape = "按 Esc 放弃标注前先确认";
    public const string SettingsBorderWidth = "选区边框宽度（1–10）";
    public const string SettingsShowAnchors = "显示选区控制点";
    public const string SettingsShowKeyTips = "显示按键提示";
    public const string SettingsMaxHistoryRecords = "截屏历史条数（0–1000）";
    public const string SettingsMaxHistoryAreas = "记住的选区个数（1–100）";
    public const string SettingsSoundOnCopy = "复制截图时播放提示音";
    public const string SettingsOmitHexHash = "HEX 颜色值不带 #";

    // Preferences: output
    public const string SettingsQuickNotification = "快捷保存后显示通知";
    public const string SettingsSoundOnQuickSave = "快捷保存后播放提示音";
    public const string SettingsImageQuality = "JPEG 图像质量（-1 自动，0–100）";
    public const string SettingsSoundFile = "提示音文件";
    public const string SettingsSoundFileHint = "一个 .wav 文件的路径；留空则使用系统默认提示音。";
    public const string SettingsRememberExtension = "记住上次保存时选择的图像格式";
    public const string SettingsTemplateHint = "文件名模板：两个 $ 之间是日期格式（yyyy MM dd HH mm ss），%title% 是截屏时活动窗口的标题；扩展名决定图像格式（png、jpg、bmp）。";

    // Preferences: pins
    public const string SettingsPinShadow = "贴图显示阴影";
    public const string SettingsPinCapturePosition = "截图贴图出现在截取位置";
    public const string SettingsPinZoomAtPointer = "以鼠标指针为中心缩放";
    public const string SettingsPinSmoothScaling = "平滑缩放";
    public const string SettingsPinActivate = "贴图后激活贴图窗口";
    public const string SettingsThumbnailSize = "缩略图边长（1–500）";
    public const string SettingsTextToImage = "把复制的文字贴成图像";
    public const string SettingsNeverPinFilePaths = "不把复制的文件路径贴成图";
    public const string SettingsTextPinMargin = "文字贴图页边距（0–200）";
    public const string SettingsTextPinMaxWidth = "文字贴图最大宽度（50–10000）";
    public const string SettingsTextPinFontSize = "文字贴图字号（6–200）";
    public const string SettingsRestorableRange = "可恢复的已关闭贴图数（0–100）";
    public const string SettingsOpacityRange = "新贴图的不透明度（10–100 %）";

    // Preferences: hotkeys
    public const string SettingsHotkeyHint = "点击铅笔按钮后按下新的组合键，可以包含 Ctrl、Alt、Shift 和 Win 键。";

    // Preferences: hot corners
    public const string SettingsCornersEnabled = "鼠标停在屏幕角落时执行命令";
    public const string SettingsCornerHint = "每个角落填一条命令（与命令行相同，不含程序名），留空表示不使用。鼠标在角落停留约半秒且未按下按键时执行一次。";
    public const string SettingsCornerPlaceholder = "例如 toggle-pins 或 capture --screen";
    // {0} corner, {1} what is wrong
    public const string SettingsCornerInvalid = "{0}的命令无法识别：\n{1}";

    // Preferences: updates
    public const string SettingsCheckUpdates = "每天自动检查一次新版本";
    public const string SettingsCheckNow = "立即检查更新";
    // {0} version
    public const string SettingsVersion = "当前版本：{0}";
    public const string SettingsUpdatePrivacy = "检查更新只向项目的 GitHub 发布页发送一次请求，不包含任何个人信息；只有在你选择安装时才会从那里下载新版本。";

    // Preferences: messages
    public const string SettingsNotWritableDetail = "配置文件不可写，本次修改只在本次运行中有效，不会被保存。\n\n{0}";
    public const string AutostartDeclined = "没有获得管理员权限，开机启动方式未改变。";
    public const string AutostartNotAdministrator = "当前帐户不是管理员，无法设置以管理员身份启动。";
    public const string AutostartFailed = "开机启动设置没有成功，详情见日志。";

    // Custom capture
    public const string CustomTitle = "自定义截屏";
    public const string CustomRegion = "截取范围";
    public const string CustomRegionArea = "指定位置和大小";
    public const string CustomRegionSize = "以鼠标指针为中心的指定大小";
    public const string CustomRegionScreen = "鼠标所在的屏幕";
    public const string CustomRegionFull = "所有屏幕";
    public const string CustomRegionWindow = "当前活动窗口";
    public const string CustomRegionLast = "上一次截取的范围";
    public const string CustomRegionInteractive = "在屏幕上选择";
    public const string CustomX = "X";
    public const string CustomY = "Y";
    public const string CustomWidth = "宽度";
    public const string CustomHeight = "高度";
    public const string CustomDelay = "延时（秒）";
    public const string CustomCopy = "直接复制，不显示截屏界面";
    public const string CustomUnits = "位置和大小以物理像素为单位，原点在主屏幕左上角。";
    public const string CustomStart = "截屏";
    public const string CustomInvalid = "请填写有效的数值：{0}";
}
