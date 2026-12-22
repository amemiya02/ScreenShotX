namespace ScreenShotX.App;

/// <summary>Text for the app-level features: tray, preferences, updates, hot corners, custom capture.</summary>
internal static partial class Strings
{
    // Tray menu
    public static string MenuScrollCapture => Lang.T("Scrolling capture", "滚动截图");
    public static string MenuCustomCapture => Lang.T("Custom capture…", "自定义截图…");
    public static string MenuClearHistory => Lang.T("Clear capture history", "清除截图历史");
    public static string MenuHelp => Lang.T("Help", "帮助");
    public static string MenuCheckUpdates => Lang.T("Check for updates…", "检查更新…");
    // {0} version
    public static string MenuDownloadUpdate => Lang.T("Download version {0}…", "下载新版本 {0}…");

    // Updates. {0} new version, {1} running version
    public static string UpdateTitle => Lang.T("ScreenShotX update", "ScreenShotX 更新");
    public static string UpdateAvailableTitle => Lang.T("ScreenShotX {0} is available", "ScreenShotX {0} 已发布");
    public static string UpdateAvailableBalloon => Lang.T("You have {1}. Click here to open the download page.", "当前版本为 {1}。点击此处打开下载页面。");
    public static string UpdateAvailableBalloonInstall => Lang.T("You have {1}. Click here to install it.", "当前版本为 {1}。点击此处安装。");
    // {0} version
    public static string MenuInstallUpdate => Lang.T("Install version {0}…", "安装新版本 {0}…");
    // {0} running version, {1} why it cannot be installed here
    public static string UpdateOfferInstall => Lang.T("You have {0}. ScreenShotX will download the new version, check it, replace the running program and start again. Your pins and settings are kept.", "当前版本为 {0}。ScreenShotX 将下载新版本，校验后替换当前程序并重新启动。贴图和设置都会保留。");
    public static string UpdateOfferPage => Lang.T("You have {0}. It cannot be installed from here: {1}", "当前版本为 {0}。无法在这里直接安装：{1}");
    public static string UpdateInstallButton => Lang.T("Install and restart", "安装并重启");
    public static string UpdateNotesButton => Lang.T("Release notes", "查看发布说明");
    public static string UpdatePageButton => Lang.T("Open download page", "打开下载页面");
    public static string UpdateLaterButton => Lang.T("Later", "以后再说");
    // {0} version, {1} progress
    public static string UpdateDownloading => Lang.T("Downloading ScreenShotX {0}… {1}", "正在下载 ScreenShotX {0}… {1}");
    public static string UpdateProgressOf => Lang.T("{0:0.0} / {1:0.0} MB", "{0:0.0} / {1:0.0} MB");
    public static string UpdateProgressSoFar => Lang.T("{0:0.0} MB", "{0:0.0} MB");
    public static string UpdateInstalling => Lang.T("ScreenShotX {0} checked, installing…", "已校验 ScreenShotX {0}，正在安装…");
    public static string UpdateCaptureOpenTitle => Lang.T("Finish the capture first", "请先完成截图");
    public static string UpdateFailedTitle => Lang.T("The update was not installed", "更新未安装");
    // {0} why
    public static string UpdateFailed => Lang.T("{0}\n\nThe running version has not been changed.", "{0}\n\n当前运行的版本没有任何改动。");

    /// <summary>Why an update cannot be, or was not, installed in place (spec 06 §6.7).</summary>
    public static string UpdateProblemText(UpdateProblem problem) => problem switch
    {
        UpdateProblem.NoPackage => Lang.T("The release has no package for Windows.", "该版本没有提供 Windows 安装包。"),
        UpdateProblem.Unverifiable => Lang.T("The release page gives no checksum (SHA-256) for the package, so it cannot be checked.", "发布页没有给出安装包的校验值（SHA-256），无法校验。"),
        UpdateProblem.ForeignAddress => Lang.T("The package's download address is not on this project's release page.", "安装包的下载地址不在本项目的发布页上。"),
        UpdateProblem.OddVersion => Lang.T("The version number is not purely numeric and cannot be matched against the program file.", "该版本号不是纯数字形式，无法与程序文件核对。"),
        UpdateProblem.TooLarge => Lang.T("The package is larger than allowed.", "安装包超出了允许的大小。"),
        UpdateProblem.Elevated => Lang.T("ScreenShotX is running as administrator and does not replace its own program file.", "ScreenShotX 正以管理员身份运行，不会自行替换程序文件。"),
        UpdateProblem.Signed => Lang.T("The running program is code-signed; this version cannot check that the new one comes from the same signer.", "当前程序带有代码签名，此版本无法核对新程序是否出自同一签名者。"),
        UpdateProblem.FolderNotWritable => Lang.T("The program's folder cannot be written to.", "程序所在的文件夹不可写。"),
        UpdateProblem.CaptureOpen => Lang.T("The update can be installed once the capture is closed.", "截图结束后即可安装更新。"),
        UpdateProblem.Cancelled => Lang.T("The download was cancelled.", "下载已取消。"),
        UpdateProblem.NoConnection => Lang.T("The download did not finish. Check the network connection and try again.", "下载没有完成，请检查网络后重试。"),
        UpdateProblem.ServerError => Lang.T("The release server returned an error. Try again later.", "发布服务器返回了错误，请稍后重试。"),
        UpdateProblem.ForeignRedirect => Lang.T("The download was redirected to an address outside the release page and was stopped.", "下载被转到了不属于发布页的地址，已中止。"),
        UpdateProblem.DigestMismatch => Lang.T("The download does not match the checksum on the release page.", "下载的文件与发布页列出的校验值不一致。"),
        UpdateProblem.NotAPackage => Lang.T("The download is not a package ScreenShotX recognizes.", "下载的文件不是可识别的安装包。"),
        UpdateProblem.NoProgram => Lang.T("The package does not contain exactly one ScreenShotX.exe.", "安装包中没有（唯一的）ScreenShotX.exe。"),
        UpdateProblem.UnsafeName => Lang.T("The package names a file in an unsafe way (possibly outside the program folder), so the whole package was refused.", "安装包中有文件名不安全的文件（可能指向程序文件夹之外），已拒绝整个安装包。"),
        UpdateProblem.Damaged => Lang.T("A file in the package is damaged.", "安装包中的文件已损坏。"),
        UpdateProblem.WrongProgram => Lang.T("The file in the package is not ScreenShotX.", "安装包中的文件不是 ScreenShotX。"),
        UpdateProblem.WrongVersion => Lang.T("The program in the package is not the released version.", "安装包中的程序不是所发布的版本。"),
        UpdateProblem.NotReplaced => Lang.T("The program files could not be replaced; the originals have been restored.", "无法替换程序文件，原文件均已恢复。"),
        UpdateProblem.NotStarted => Lang.T("The new version did not start; the originals have been restored.", "新版本未能启动，原文件均已恢复。"),
        UpdateProblem.NotRestored => Lang.T("The update failed and some original files could not be put back: they are in the ScreenShotX.previous folder inside the program folder. Exit ScreenShotX and move them back into the program folder, keeping their subfolders.", "更新失败，而且有些原来的文件没能放回原处：它们在程序文件夹下的 ScreenShotX.previous 文件夹中。请退出 ScreenShotX 后把其中的文件移回程序文件夹（保留其子文件夹结构）。"),
        _ => "",
    };
    public static string UpdateUpToDate => Lang.T("Version {1} is the newest release.", "当前版本 {1} 已是最新版本。");
    public static string UpdateNoConnection => Lang.T("Could not connect to the release server. Check the network connection and try again.", "无法连接到发布服务器，请检查网络后重试。");
    // {0} HTTP status
    public static string UpdateServerError => Lang.T("The release server returned an error ({0}). Try again later.", "发布服务器返回了错误（{0}），请稍后重试。");
    public static string UpdateUnreadable => Lang.T("The answer from the release server could not be read.", "无法读取发布服务器的回应。");

    // Sounds and notifications
    public static string QuickSavedTitle => Lang.T("Capture saved", "截图已保存");
    public static string QuickSaveFailedTitle => Lang.T("Quick save failed", "快速保存失败");
    public static string QuickSaveFailed => Lang.T("The quick save folder cannot be written to. Check it in the preferences, or click here to save the picture elsewhere.", "无法写入快速保存目录。请在首选项中检查该目录，或点击此处把图片存到别处。");
    public static string NotPrintedTitle => Lang.T("Picture not printed", "图片未能打印");
    public static string NotPrinted => Lang.T("Nothing was printed. Click here to save the picture instead.", "没有打印任何内容。点击此处改为保存图片。");
    public static string NotSavedTitle => Lang.T("Picture not saved", "图片未能保存");
    public static string NotSaved => Lang.T("The file could not be written. Click here to save the picture elsewhere.", "无法写入文件。点击此处把图片存到别处。");

    // Hot corners
    public static string CornerTopLeft => Lang.T("Top left", "左上角");
    public static string CornerTopRight => Lang.T("Top right", "右上角");
    public static string CornerBottomLeft => Lang.T("Bottom left", "左下角");
    public static string CornerBottomRight => Lang.T("Bottom right", "右下角");
    public static string CornerProblemTitle => Lang.T("A hot corner command was not understood", "触发角命令无法识别");
    // {0} corner, {1} what is wrong (in English, from the command-line reader)
    public static string CornerProblem => Lang.T("{0}: {1}", "{0}：{1}");

    // Preferences: pages
    public static string PageGeneral => Lang.T("General", "常规");
    public static string PageCapture => Lang.T("Capture", "截图");
    public static string PageOutput => Lang.T("Output", "输出");
    public static string PagePins => Lang.T("Pins", "贴图");
    public static string PageHotkeys => Lang.T("Hotkeys", "快捷键");
    public static string PageCorners => Lang.T("Hot corners", "触发角");
    public static string PageUpdates => Lang.T("Updates", "更新");

    // Preferences: general
    public static string SettingsAutostartAdmin => Lang.T("Start as administrator", "以管理员身份启动");
    public static string SettingsAutostartAdminHint => Lang.T("Windows asks for permission when this is changed. Global shortcuts then also work while an elevated program is in front.", "更改时 Windows 会请求管理员权限；以管理员身份运行的程序前台时，全局快捷键也能响应。");
    public static string SettingsAutoBackup => Lang.T("Back up pins", "自动备份贴图");
    public static string SettingsAutoBackupHint => Lang.T("Pins are saved when the app exits and restored at the next start. A change takes effect after a restart.", "退出时保存贴图，下次启动时恢复。更改在重新启动后生效。");
    public static string SettingsConfigFile => Lang.T("Config file", "配置文件");
    public static string SettingsOpenFolder => Lang.T("Open config folder", "打开配置文件夹");
    public static string SettingsOpenLog => Lang.T("Open log file", "打开日志文件");
    public static string SettingsReadOnlyNow => Lang.T("The config file cannot be written right now: changes last only until the app exits and are not saved.", "配置文件当前不可写：修改只在本次运行中有效，不会被保存。");
    public static string SettingsDefaultsPage => Lang.T("Restore page defaults", "恢复本页默认值");

    // Preferences: capture
    public static string SettingsCaptureCursor => Lang.T("Show the captured mouse pointer by default", "默认显示截取到的鼠标指针");
    public static string SettingsCancelOnDeactivate => Lang.T("Cancel the capture when another program becomes active", "切换到其他程序时取消截图");
    public static string SettingsConfirmOnEscape => Lang.T("Ask before Esc discards annotations", "按 Esc 放弃标注前先确认");
    public static string SettingsBorderWidth => Lang.T("Selection border width (1–10)", "选区边框宽度（1–10）");
    public static string SettingsShowAnchors => Lang.T("Show handles on the selection", "显示选区控制点");
    public static string SettingsShowKeyTips => Lang.T("Show key tips", "显示按键提示");
    public static string SettingsMaxHistoryRecords => Lang.T("Captures kept in the history (0–1000)", "截图历史条数（0–1000）");
    public static string SettingsMaxHistoryAreas => Lang.T("Remembered regions (1–100)", "记住的选区个数（1–100）");
    public static string SettingsSoundOnCopy => Lang.T("Play a sound when a capture is copied", "复制截图时播放提示音");
    public static string SettingsOmitHexHash => Lang.T("HEX color values without #", "HEX 颜色值不带 #");

    // Preferences: output
    public static string SettingsQuickNotification => Lang.T("Show a notification after a quick save", "快速保存后显示通知");
    public static string SettingsSoundOnQuickSave => Lang.T("Play a sound after a quick save", "快速保存后播放提示音");
    public static string SettingsImageQuality => Lang.T("JPEG quality (-1 automatic, 0–100)", "JPEG 图像质量（-1 自动，0–100）");
    public static string SettingsSoundFile => Lang.T("Sound file", "提示音文件");
    public static string SettingsSoundFileHint => Lang.T("The path of a .wav file; leave it empty for the system's default sound.", "一个 .wav 文件的路径；留空则使用系统默认提示音。");
    public static string SettingsRememberExtension => Lang.T("Remember the last used image format", "记住上次保存时选择的图像格式");
    public static string SettingsTemplateHint => Lang.T("File name template: a date pattern goes between two $ (yyyy MM dd HH mm ss), %title% is the title of the active window at capture time; the extension sets the image format (png, jpg, bmp).", "文件名模板：两个 $ 之间是日期格式（yyyy MM dd HH mm ss），%title% 是截图时活动窗口的标题；扩展名决定图像格式（png、jpg、bmp）。");

    // Preferences: pins
    public static string SettingsPinShadow => Lang.T("Show a shadow around pins", "贴图显示阴影");
    public static string SettingsPinCapturePosition => Lang.T("Place a captured pin where it was captured", "截图贴图出现在截取位置");
    public static string SettingsPinZoomAtPointer => Lang.T("Zoom at the mouse pointer", "以鼠标指针为中心缩放");
    public static string SettingsPinSmoothScaling => Lang.T("Smooth scaling", "平滑缩放");
    public static string SettingsPinActivate => Lang.T("Activate the pin window after pinning", "贴图后激活贴图窗口");
    public static string SettingsThumbnailSize => Lang.T("Thumbnail size (1–500)", "缩略图边长（1–500）");
    public static string SettingsTextToImage => Lang.T("Pin copied text as an image", "把复制的文字贴成图像");
    public static string SettingsNeverPinFilePaths => Lang.T("Never pin copied file paths", "不把复制的文件路径贴成图");
    public static string SettingsTextPinMargin => Lang.T("Text pin margin (0–200)", "文字贴图页边距（0–200）");
    public static string SettingsTextPinMaxWidth => Lang.T("Text pin maximum width (50–10000)", "文字贴图最大宽度（50–10000）");
    public static string SettingsTextPinFontSize => Lang.T("Text pin font size (6–200)", "文字贴图字号（6–200）");
    public static string SettingsRestorableRange => Lang.T("Closed pins that can be brought back (0–100)", "可恢复的已关闭贴图数（0–100）");
    public static string SettingsOpacityRange => Lang.T("Opacity of new pins (10–100 %)", "新贴图的不透明度（10–100 %）");

    // Preferences: hotkeys
    public static string SettingsHotkeyHint => Lang.T("Click the pencil button and press the new key combination. Ctrl, Alt, Shift and the Windows key can be part of it.", "点击铅笔按钮后按下新的组合键，可以包含 Ctrl、Alt、Shift 和 Win 键。");

    // Preferences: hot corners
    public static string SettingsCornersEnabled => Lang.T("Run a command when the pointer rests in a screen corner", "鼠标停在屏幕角落时执行命令");
    public static string SettingsCornerHint => Lang.T("One command per corner (as on the command line, without the program name); leave it empty for none. It runs once when the pointer rests in the corner for about half a second with no button pressed.", "每个角落填一条命令（与命令行相同，不含程序名），留空表示不使用。鼠标在角落停留约半秒且未按下按键时执行一次。");
    public static string SettingsCornerPlaceholder => Lang.T("For example toggle-pins or capture --screen", "例如 toggle-pins 或 capture --screen");
    // {0} corner, {1} what is wrong
    public static string SettingsCornerInvalid => Lang.T("The command for “{0}” is not understood:\n{1}", "{0}的命令无法识别：\n{1}");

    // Preferences: updates
    public static string SettingsCheckUpdates => Lang.T("Look for a newer version once a day", "每天自动检查一次新版本");
    public static string SettingsCheckNow => Lang.T("Check for updates now", "立即检查更新");
    // {0} version
    public static string SettingsVersion => Lang.T("Version {0}", "当前版本：{0}");
    public static string SettingsUpdatePrivacy => Lang.T("The update check sends one request to the project's GitHub release page, with no personal information; a new version is downloaded from there only when you choose to install it.", "检查更新只向项目的 GitHub 发布页发送一次请求，不包含任何个人信息；只有在你选择安装时才会从那里下载新版本。");

    // Preferences: messages
    public static string SettingsNotWritableDetail => Lang.T("The config file cannot be written; the changes last only until the app exits and are not saved.\n\n{0}", "配置文件不可写，本次修改只在本次运行中有效，不会被保存。\n\n{0}");
    public static string AutostartDeclined => Lang.T("Administrator rights were not granted; the way ScreenShotX starts with Windows has not changed.", "没有获得管理员权限，开机启动方式未改变。");
    public static string AutostartNotAdministrator => Lang.T("This account is not an administrator and cannot start ScreenShotX as administrator.", "当前帐户不是管理员，无法设置以管理员身份启动。");
    public static string AutostartFailed => Lang.T("Starting with Windows could not be set up; see the log for details.", "开机启动设置没有成功，详情见日志。");

    // Custom capture
    public static string CustomTitle => Lang.T("Custom capture", "自定义截图");
    public static string CustomRegion => Lang.T("Region", "截取范围");
    public static string CustomRegionArea => Lang.T("Position and size", "指定位置和大小");
    public static string CustomRegionSize => Lang.T("Size at the pointer", "以鼠标指针为中心的指定大小");
    public static string CustomRegionScreen => Lang.T("Screen under the pointer", "鼠标所在的屏幕");
    public static string CustomRegionFull => Lang.T("All screens", "所有屏幕");
    public static string CustomRegionWindow => Lang.T("Active window", "当前活动窗口");
    public static string CustomRegionLast => Lang.T("Last captured region", "上一次截取的范围");
    public static string CustomRegionInteractive => Lang.T("Choose on screen", "在屏幕上选择");
    public static string CustomX => Lang.T("X", "X");
    public static string CustomY => Lang.T("Y", "Y");
    public static string CustomWidth => Lang.T("Width", "宽度");
    public static string CustomHeight => Lang.T("Height", "高度");
    public static string CustomDelay => Lang.T("Delay (s)", "延时（秒）");
    public static string CustomCopy => Lang.T("Copy at once, without the capture screen", "直接复制，不显示截图界面");
    public static string CustomUnits => Lang.T("Positions and sizes are in physical pixels, measured from the top-left corner of the main screen.", "位置和大小以物理像素为单位，原点在主屏幕左上角。");
    public static string CustomStart => Lang.T("Capture", "截图");
    public static string CustomInvalid => Lang.T("Enter a valid number: {0}", "请填写有效的数值：{0}");
}
