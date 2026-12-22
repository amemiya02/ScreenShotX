using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using Windows.Win32.System.DataExchange;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Shell;

namespace ScreenShotX.App;

/// <summary>
/// The resident part of the app: a hidden top-level window that owns the tray icon,
/// the global hotkeys and the command channel from later process launches, and
/// dispatches every entry point to the same set of commands (spec 04 §4.1).
/// </summary>
internal sealed unsafe class AppHost : Win32Window
{
    public const string ClassName = "ScreenShotX.Host";

    /// <summary>Tags our WM_COPYDATA payload so stray messages from other programs are ignored.</summary>
    public const nuint CommandMagic = 0x53535832; // "SSX2"

    private const uint TrayMessage = PInvoke.WM_APP + 1;
    private const uint RunCommandsMessage = PInvoke.WM_APP + 2;
    private const uint SettingsTouchedMessage = PInvoke.WM_APP + 3;
    private const uint NotifyMessage = PInvoke.WM_APP + 4;
    private const uint UpdateResultMessage = PInvoke.WM_APP + 5;
    private const uint UpdateInstallMessage = PInvoke.WM_APP + 6;
    private const uint BalloonClicked = PInvoke.WM_USER + 5; // NIN_BALLOONUSERCLICK
    private const uint TrayIconId = 1;
    private const nuint SettingsTimer = 1, UpdateTimer = 2, CornerTimer = 3, UpdateInstallTimer = 4;
    private const uint FirstUpdateCheckDelay = 8_000, UpdateCheckInterval = 3_600_000, CornerInterval = 100;
    private const nuint FirstDelayTimer = 100;
    private const int MenuSnip = 1, MenuExit = 2, MenuPaste = 3, MenuTogglePins = 4, MenuDisableHotkeys = 5, MenuPreferences = 6,
        MenuSnipAndCopy = 7, MenuCustomCapture = 8, MenuClearHistory = 9, MenuHelp = 10, MenuCheckUpdates = 11, MenuDownloadUpdate = 12, MenuScrollCapture = 13;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    /// <summary>Every global hotkey: where its key comes from in the settings, and the command it runs.</summary>
    private static readonly (int Id, Func<string> Name, Func<HotkeySettings, string> Key, Command Command)[] HotkeyTable =
    [
        (1, () => Strings.MenuSnip, h => h.Capture, new CaptureCommand()),
        (2, () => Strings.MenuPaste, h => h.Pin, new PinCommand()),
        (3, () => Strings.MenuTogglePins, h => h.TogglePins, new PinsCommand(Toggle.Flip)),
        (4, () => Strings.CommandSnipAndCopy, h => h.CaptureAndCopy, new CaptureCommand { Outputs = CaptureOutputs.Clipboard }),
        (5, () => Strings.CommandClickThrough, h => h.ToggleClickThrough, new ClickThroughCommand()),
        (6, () => Strings.MenuCustomCapture, h => h.CustomCapture, new CustomCaptureCommand()),
        (7, () => Strings.CommandSwitchGroup, h => h.SwitchGroup, new GroupCommand(GroupAction.Next)),
        (8, () => Strings.CommandPasteAsImage, h => h.PasteAsImage, new PasteConvertedCommand(AsImage: true)),
        (9, () => Strings.CommandPasteAsText, h => h.PasteAsText, new PasteConvertedCommand(AsImage: false)),
        (10, () => Strings.MenuScrollCapture, h => h.ScrollCapture, new CaptureCommand { Scroll = true }),
    ];

    private readonly CaptureSession _session = new();
    private readonly Queue<(string Directory, string[] Args)> _pendingCommands = new();
    private readonly Dictionary<nuint, Command> _delayed = new();
    private readonly List<int> _registeredHotkeys = new();
    private readonly HotCornerWatcher _corners = new();
    private readonly ConcurrentQueue<(string Title, string Text, bool Warning, Action? Click)> _notifications = new();
    private List<RectI> _screens = new();
    private int _cornerTicks;
    private Action? _balloonClick;
    private ReleaseInfo? _availableUpdate;
    private bool _availableUpdateInstallable;
    private volatile UpdateOutcome? _updateOutcome;
    private bool _checkingUpdates, _updateAnswerWanted, _shutDown;
    private readonly UpdateFlow _updateFlow;
    private readonly uint _taskbarCreated;
    private nuint _nextDelayTimer = FirstDelayTimer;
    private HICON _icon;
    private bool _trayAdded;

    public AppHost()
    {
        // A message-only window would not receive broadcasts (taskbar re-creation,
        // display changes), so this is an ordinary top-level window that is never shown.
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP, WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, new RectI(0, 0, 0, 0));
        _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
        // Started as administrator, the window would not get Explorer's broadcast otherwise, and
        // the tray icon would stay lost after Explorer restarts. Command lines from ordinary
        // processes are deliberately not let through to an elevated instance (spec 04 §4.7).
        if (_taskbarCreated != 0) PInvoke.ChangeWindowMessageFilterEx(Handle, _taskbarCreated, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW, null);

        SnipHistory.Directory = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "snips");
        _session.RegionsFile = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "regions.txt");
        // Each tool's colour and size, kept between runs (spec 02 §2.3); region presets are settings.
        AnnotationEditor.StylesFile = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "toolstyles.json");
        _session.SettingsChanged = SaveSettings;
        _session.Prepare();
        // Pins from the last run come back before anything else can add new ones (spec 06 §6.6).
        // Beside the settings file, so a different settings file brings its own set of pins.
        // With "auto backup" off nothing of the pins is written or read; what is on disk stays (spec 03 §3.7).
        PinStore.Directory = AppSettings.Current.AutoBackup ? Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "pins") : null;
        PinWindow.Annotate = pin => _session.StartForPin(pin);
        int restored = PinStore.Restore();
        if (restored > 0) Log.Info($"{restored} pins restored");
        AddTrayIcon();
        ApplyHotkeys(reportFailures: true);
        ApplyCorners(reportProblems: true);
        ReportUnreadableSettings();

        // Quick saves finish on worker threads; their notifications come back here.
        HWND host = Handle;
        Feedback.Notifier = (title, text, warning, click) =>
        {
            _notifications.Enqueue((title, text, warning, click));
            PInvoke.PostMessage(host, NotifyMessage, default, default);
        };
        // Installing an update: asked for by the user, never while a capture is open (spec 06 §6.7).
        _updateFlow = new UpdateFlow(Handle, UpdateInstallMessage, UpdateInstallTimer, () => _session.IsBusy, (title, text, warning, click) => Notify(title, text, warning, click), Destroy);
        // The quiet update check, a little after the start and then whenever a day has passed (spec 06 §6.7).
        PInvoke.SetTimer(Handle, UpdateTimer, FirstUpdateCheckDelay, null);

        // While a shortcut field records keys, the keys must reach it and not start a capture.
        Fluent.HotkeyBox.Suspend = suspend =>
        {
            if (!suspend)
            {
                ApplyHotkeys(reportFailures: false);
                return;
            }
            foreach (int id in _registeredHotkeys) PInvoke.UnregisterHotKey(Handle, id);
            _registeredHotkeys.Clear();
        };

        // Hand edits to the settings file take effect without a restart.
        HWND handle = Handle;
        AppSettings.Watch(() => PInvoke.PostMessage(handle, SettingsTouchedMessage, default, default));

        // A new interface language (spec 05 §5.7): the tray tip and an open capture show it at once;
        // menus are built each time they open, and form windows follow by themselves.
        Lang.Changed += OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        UpdateTrayTip();
        if (_session.IsBusy) _session.InvalidateTexts();
    }

    public int Run()
    {
        while (PInvoke.GetMessage(out var msg, default, 0, 0).Value > 0)
        {
            // Keyboard navigation and accelerators of the WinUI windows, once WinUI is loaded.
            if (Fluent.XamlHost.PreTranslate(&msg)) continue;
            // Tab, Enter and Esc in the custom capture window work the way they do in any dialog.
            if (FormWindow.HandleDialogMessage(&msg)) continue;
            PInvoke.TranslateMessage(in msg);
            PInvoke.DispatchMessage(in msg);
        }
        Fluent.XamlHost.Shutdown();
        return 0;
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_HOTKEY:
                // Taken as early as possible: this is the start of the "trigger to ready" measurement.
                long trigger = Stopwatch.GetTimestamp();
                foreach (var entry in HotkeyTable)
                    if (entry.Id == (int)wParam.Value) Execute(entry.Command, trigger);
                return default;

            case TrayMessage:
                OnTrayMouse((uint)(lParam.Value & 0xFFFF));
                return default;

            case PInvoke.WM_COPYDATA:
                return (LRESULT)(ReceiveCommands((COPYDATASTRUCT*)lParam.Value) ? 1 : 0);

            case RunCommandsMessage:
                while (_pendingCommands.TryDequeue(out var pending)) RunCommand(pending.Args, pending.Directory);
                return default;

            case SettingsTouchedMessage:
                // Editors write a file in several steps; wait until it has settled.
                PInvoke.SetTimer(Handle, SettingsTimer, 300, null);
                return default;

            case PInvoke.WM_TIMER:
                OnTimer(wParam.Value);
                return default;

            case NotifyMessage:
                while (_notifications.TryDequeue(out var note)) Notify(note.Title, note.Text, note.Warning, note.Click);
                return default;

            case UpdateResultMessage:
                OnUpdateResult();
                return default;

            case UpdateInstallMessage:
                _updateFlow.OnPosted(wParam.Value, lParam.Value);
                return default;

            case PInvoke.WM_DISPLAYCHANGE:
            case PInvoke.WM_DPICHANGED:
                // Rebuild immediately so the next capture never uses stale monitor geometry (spec 06 §6.2).
                _session.Prepare();
                return default;

            case PInvoke.WM_SETTINGCHANGE:
                // Covers scale-factor changes, which do not always raise WM_DISPLAYCHANGE.
                if (!_session.IsBusy) _session.Prepare();
                // Light or dark mode, high contrast and animation effects arrive this way too.
                ApplyTheme();
                break;

            case PInvoke.WM_DWMCOLORIZATIONCOLORCHANGED:
            case PInvoke.WM_SYSCOLORCHANGE:
            case PInvoke.WM_THEMECHANGED:
                ApplyTheme();
                break;

            case PInvoke.WM_ENDSESSION:
                if (wParam.Value != 0) Shutdown();
                return default;

            case PInvoke.WM_DESTROY:
                // Clean up here, while the window handle the tray icon and hotkeys belong to is still valid.
                Shutdown();
                PInvoke.PostQuitMessage(0);
                return default;

            default:
                if (msg == _taskbarCreated && _taskbarCreated != 0)
                {
                    // Explorer restarted and dropped every tray icon.
                    _trayAdded = false;
                    AddTrayIcon();
                    return default;
                }
                break;
        }
        return Default(msg, wParam, lParam);
    }

    private void OnTimer(nuint id)
    {
        if (id == CornerTimer)
        {
            OnCornerTick();
            return;
        }
        if (id == UpdateInstallTimer)
        {
            // The update is ready and was waiting for a capture to close.
            _updateFlow.TryCommit();
            return;
        }
        PInvoke.KillTimer(Handle, id);
        if (id == SettingsTimer)
        {
            if (!AppSettings.ReloadIfChanged())
            {
                ReportUnreadableSettings();
                return;
            }
            Log.Info("Settings file changed, reloaded");
            ApplyHotkeys(reportFailures: true);
            ApplyCorners(reportProblems: true);
        }
        else if (id == UpdateTimer)
        {
            PInvoke.SetTimer(Handle, UpdateTimer, UpdateCheckInterval, null);
            if (AppSettings.Current.CheckForUpdates && UpdateCheck.IsDue(Updater.LastCheckUtc, DateTime.UtcNow))
                CheckForUpdates(answer: false);
        }
        else if (_delayed.Remove(id, out var command))
        {
            Execute(command, Stopwatch.GetTimestamp());
        }
    }

    // ---- Commands ----

    /// <summary>Runs a command line once the message loop is running; used for the launch that starts the app.</summary>
    public void Enqueue(string baseDirectory, string[] args)
    {
        _pendingCommands.Enqueue((baseDirectory, args));
        PInvoke.PostMessage(Handle, RunCommandsMessage, default, default);
    }

    /// <summary>Runs a command given as words, the same form a command line takes (spec 04 §4.7).</summary>
    public void RunCommand(string[] args, string baseDirectory)
    {
        // The sending process has checked the words already; this only fails for a stray message.
        if (CommandLine.Parse(args, baseDirectory, out string? error) is not { Command: { } command })
        {
            if (error is not null) Log.Warn($"Command not understood: {error}");
            return;
        }
        if (command is HelpCommand or VersionCommand) return;
        Run(command);
    }

    /// <summary>Runs a command now, or after its delay when it is a capture that asks for one.</summary>
    private void Run(Command command, int extraMilliseconds = 0)
    {
        double wait = extraMilliseconds + (command is CaptureCommand capture ? capture.DelaySeconds * 1000 : 0);
        if (wait <= 0)
        {
            Execute(command, Stopwatch.GetTimestamp());
            return;
        }
        nuint id = _nextDelayTimer++;
        _delayed[id] = command is CaptureCommand delayed ? delayed with { DelaySeconds = 0 } : command;
        PInvoke.SetTimer(Handle, id, (uint)Math.Round(wait), null);
    }

    /// <summary>The single place every entry point ends up: hotkeys, tray, menu and command line.</summary>
    private void Execute(Command command, long trigger)
    {
        // While a capture is in progress the app's own commands do nothing (spec 01 §1.12),
        // except leaving.
        if (_session.IsBusy && command is not QuitCommand) return;

        switch (command)
        {
            case CaptureCommand capture:
                _session.Start(trigger, capture);
                break;

            case WhiteboardCommand whiteboard:
                _session.StartWhiteboard(whiteboard);
                break;

            case PinCommand { Text: { } text } pin:
                // Given text is pinned as text, even when it looks like a colour (spec 04 §4.7).
                PinWindow.CreateFromText(text, pin.Position, detectColor: false);
                break;

            case PinCommand { Files.Count: > 0 } pin:
                PinWindow.CreateFromFiles(pin.Files, pin.Position);
                break;

            case PinCommand pin:
                PinWindow.PasteOrRestore(Handle, pin.Position);
                break;

            case ClearGroupCommand:
                PinWindow.ClearCurrentGroup();
                Log.Info("All pins of the current group destroyed");
                break;

            case GroupCommand group:
                PinWindow.Run(group);
                break;

            case RestorePinsCommand:
                PinTrayMenu.RestoreOffScreen();
                break;

            case PasteConvertedCommand paste:
                PasteConverted.Run(paste.AsImage, Handle);
                break;

            case ClearHistoryCommand:
                _session.ClearHistory();
                break;

            case PinsCommand pins:
                PinWindow.SetAllVisible(pins.Visible switch
                {
                    Toggle.On => true,
                    Toggle.Off => false,
                    _ => PinWindow.AllHidden,
                });
                break;

            case ClickThroughCommand:
                PinWindow.ToggleClickThroughAtCursor();
                break;

            case HotkeysCommand hotkeys:
                SetHotkeysEnabled(hotkeys.Enabled switch
                {
                    Toggle.On => true,
                    Toggle.Off => false,
                    _ => !AppSettings.Current.HotkeysEnabled,
                });
                break;

            case PreferencesCommand:
                OpenPreferences();
                break;

            case CustomCaptureCommand:
                OpenCustomCapture();
                break;

            case CheckUpdatesCommand:
                CheckForUpdates(answer: true);
                break;

            case QuitCommand:
                Destroy();
                return;
        }
        UpdateTrayTip();
    }

    private bool ReceiveCommands(COPYDATASTRUCT* data)
    {
        if (data is null || data->dwData != CommandMagic || data->lpData is null) return false;
        if (data->cbData < 2 * sizeof(char) || (data->cbData & 1) != 0 || data->cbData > 1024 * 1024) return false;

        // The sender's working directory, for relative file paths, then the words, each ended by a
        // NUL so that words containing line breaks (pin --text) arrive intact.
        int chars = (int)(data->cbData / sizeof(char));
        if (((char*)data->lpData)[chars - 1] != '\0') return false;
        string text = new((char*)data->lpData, 0, chars);
        string[] words = text.Split('\0');
        if (words.Length < 2) return false;

        // The sending process is blocked until we return, so only queue here and run afterwards.
        Enqueue(words[0], words[1..^1]);
        return true;
    }

    // The window writes the settings itself and says so when it cannot.
    private void OpenPreferences() => SettingsWindow.Open(
        applied: () =>
        {
            ApplyHotkeys(reportFailures: true);
            ApplyCorners(reportProblems: true);
        },
        checkUpdates: () => CheckForUpdates(answer: true));

    /// <summary>The custom capture dialog (spec 04 §4.7), starting from the region of the last capture.</summary>
    private void OpenCustomCapture()
    {
        var region = new RectI(100, 100, 800, 600);
        try
        {
            if (_session.RegionsFile is { } file && File.Exists(file) && RegionHistory.FromText(File.ReadAllText(file)).Regions is [var last, ..])
                region = last;
        }
        catch (IOException)
        {
            // The standard region will do.
        }
        // A moment for the dialog to leave the screen and the window behind it to come forward.
        CustomCaptureWindow.Open(region, command => Run(command, extraMilliseconds: 250));
    }

    // ---- Hot corners ----

    /// <summary>Reads the corners' commands from the settings and watches the pointer only if there are any.</summary>
    private void ApplyCorners(bool reportProblems)
    {
        var problems = _corners.Configure(AppSettings.Current);
        PInvoke.KillTimer(Handle, CornerTimer);
        if (_corners.IsWatching) PInvoke.SetTimer(Handle, CornerTimer, CornerInterval, null);
        if (reportProblems && problems.Count > 0) Notify(Strings.CornerProblemTitle, string.Join("\n", problems), warning: true);
    }

    private void OnCornerTick()
    {
        // The screens rarely change; looking them up now and then is enough.
        if (_cornerTicks++ % 20 == 0 || _screens.Count == 0) _screens = [.. Monitors.Enumerate().Select(m => m.Bounds)];

        // Never while a capture is open (spec 04 §4.7): the pointer then counts as being nowhere.
        PointI? pointer = !_session.IsBusy && PInvoke.GetCursorPos(out var pt) ? new PointI(pt.X, pt.Y) : null;
        bool buttonDown = IsButtonDown(VIRTUAL_KEY.VK_LBUTTON) || IsButtonDown(VIRTUAL_KEY.VK_RBUTTON) || IsButtonDown(VIRTUAL_KEY.VK_MBUTTON);
        if (_corners.Tick(pointer, buttonDown, _screens, Environment.TickCount64) is { } command)
        {
            Log.Info($"Hot corner: {command.GetType().Name}");
            Run(command);
        }
    }

    private static bool IsButtonDown(VIRTUAL_KEY button) => (PInvoke.GetAsyncKeyState((int)button) & 0x8000) != 0;

    // ---- Updates ----

    /// <summary>Asks the release page on a worker thread. Only one request is under way at a time.</summary>
    /// <param name="answer">The user asked: tell them the result whatever it is.</param>
    private void CheckForUpdates(bool answer)
    {
        _updateAnswerWanted |= answer;
        if (_checkingUpdates) return;
        _checkingUpdates = true;
        HWND host = Handle;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                _updateOutcome = Updater.Check();
            }
            catch (Exception ex)
            {
                // Nothing here may take the app down; an answer that cannot be dealt with is an unreadable one.
                Log.Warn($"Update check: {ex.GetType().Name}");
                _updateOutcome = new UpdateOutcome(UpdateResult.Unreadable);
            }
            PInvoke.PostMessage(host, UpdateResultMessage, default, default);
        });
    }

    private void OnUpdateResult()
    {
        bool answer = _updateAnswerWanted;
        // The answer may be a message box; until it is closed no second check is started.
        if (_updateOutcome is { } outcome && Updater.Present(outcome, answer, Updater.Version, Notify, _updateFlow.Offer) is { } changed)
        {
            _availableUpdate = changed.Release;
            _availableUpdateInstallable = changed.Release is { } release && UpdateInstaller.Obstacle(release, out _) == UpdateProblem.None;
        }
        _checkingUpdates = false;
        _updateAnswerWanted = false;
    }


    // ---- Hotkeys ----

    /// <summary>Registers the hotkeys the settings ask for, replacing whatever was registered.</summary>
    private void ApplyHotkeys(bool reportFailures)
    {
        foreach (int id in _registeredHotkeys) PInvoke.UnregisterHotKey(Handle, id);
        _registeredHotkeys.Clear();

        var settings = AppSettings.Current;
        if (!settings.HotkeysEnabled)
        {
            Log.Info("Global hotkeys are disabled");
            UpdateTrayTip();
            return;
        }

        var problems = new List<string>();
        foreach (var (id, nameOf, keyOf, _) in HotkeyTable)
        {
            string name = nameOf();
            string text = keyOf(settings.Hotkeys);
            if (string.IsNullOrWhiteSpace(text)) continue; // not set

            if (!Hotkey.TryParse(text, out var hotkey) || !AppSettings.ToNative(hotkey, out var modifiers, out uint key))
            {
                problems.Add(string.Format(Strings.HotkeyInvalid, name, text));
            }
            else if (hotkey.IsSimple && !settings.AllowSimpleHotkeys)
            {
                problems.Add(string.Format(Strings.HotkeyTooSimple, name, hotkey.ToDisplayString()));
            }
            else if (PInvoke.RegisterHotKey(Handle, id, modifiers | HOT_KEY_MODIFIERS.MOD_NOREPEAT, key))
            {
                _registeredHotkeys.Add(id);
            }
            else
            {
                int error = Marshal.GetLastPInvokeError();
                problems.Add(string.Format(error == ErrorHotkeyAlreadyRegistered ? Strings.HotkeyInUse : Strings.HotkeyFailedOther, name, hotkey.ToDisplayString()));
                Log.Warn($"Hotkey {hotkey} could not be registered, error {error}");
            }
        }
        Log.Info($"{_registeredHotkeys.Count} global hotkeys registered, {problems.Count} problems");

        UpdateTrayTip();
        // A failed registration must be reported with its reason, never silently (spec 04 §4.2).
        if (reportFailures && problems.Count > 0)
            Notify(Strings.HotkeyFailedTitle, string.Join("\n", problems) + "\n" + Strings.HotkeyFailedHint, warning: true);
    }

    private void SetHotkeysEnabled(bool enabled)
    {
        if (AppSettings.Current.HotkeysEnabled == enabled) return;
        AppSettings.Current.HotkeysEnabled = enabled;
        SaveSettings();
        ApplyHotkeys(reportFailures: enabled);
    }

    /// <summary>The key currently registered for a hotkey, or null.</summary>
    private string? ActiveKey(int id) =>
        _registeredHotkeys.Contains(id) && Hotkey.TryParse(HotkeyTable.First(h => h.Id == id).Key(AppSettings.Current.Hotkeys), out var hotkey)
            ? hotkey.ToDisplayString()
            : null;

    /// <summary>Writes the settings; when that fails the user is told why (spec 05 §5.5).</summary>
    private void SaveSettings()
    {
        if (AppSettings.Save()) return;
        if (AppSettings.Unreadable) ReportUnreadableSettings();
        else Notify(Strings.SettingsNotWritableTitle, Strings.SettingsNotWritable, warning: true);
    }

    /// <summary>A settings file that cannot be parsed is reported, and left alone until it is fixed (spec 05 §5.5).</summary>
    private void ReportUnreadableSettings()
    {
        if (AppSettings.Unreadable) Notify(Strings.SettingsUnreadableTitle, Strings.SettingsUnreadable, warning: true);
    }

    /// <summary>Reads the system's look again and, if it changed, redraws what the app draws itself (Theme).</summary>
    private void ApplyTheme()
    {
        if (!Capture.Theme.Refresh()) return;
        Pin.PinWindow.ApplyTheme();
        if (_session.IsBusy) _session.InvalidateAll();
    }

    // ---- Tray ----

    private void AddTrayIcon()
    {
        if (_icon.IsNull)
            _icon = TrayIcon.Create(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON));

        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = TrayMessage;
        data.hIcon = _icon;
        data.szTip = TipText();

        _trayAdded = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, in data);
        if (!_trayAdded) Log.Warn("Tray icon could not be added");
    }

    /// <summary>Version, the current capture and paste keys, and the number of pins (spec 04 §4.5).</summary>
    private string TipText()
    {
        string version = typeof(AppHost).Assembly.GetName().Version?.ToString(3) ?? "";
        string tip = $"{Strings.AppName} {version}\n" +
                     $"{Strings.MenuSnip}: {ActiveKey(1) ?? Strings.TipNoHotkey}\n" +
                     $"{Strings.MenuPaste}: {ActiveKey(2) ?? Strings.TipNoHotkey}\n" +
                     string.Format(Strings.TipPinCount, PinWindow.All.Count) +
                     (PinWindow.GroupNames.Count > 1 ? string.Format(Strings.TipGroup, PinWindow.CurrentGroup) : "");
        return tip.Length > 127 ? tip[..127] : tip;
    }

    private void UpdateTrayTip()
    {
        if (!_trayAdded) return;
        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.szTip = TipText();
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
    }

    /// <param name="click">What clicking the notification does.</param>
    private void Notify(string title, string text, bool warning, Action? click = null)
    {
        _balloonClick = click;
        if (!_trayAdded) return;
        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_INFO;
        data.dwInfoFlags = warning ? NOTIFY_ICON_INFOTIP_FLAGS.NIIF_WARNING : NOTIFY_ICON_INFOTIP_FLAGS.NIIF_INFO;
        data.szInfoTitle = title.Length > 63 ? title[..63] : title;
        data.szInfo = text.Length > 255 ? text[..255] : text;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
    }

    private NOTIFYICONDATAW NewIconData() => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = Handle,
        uID = TrayIconId,
    };

    private void OnTrayMouse(uint mouseMessage)
    {
        long trigger = Stopwatch.GetTimestamp();
        switch (mouseMessage)
        {
            case PInvoke.WM_LBUTTONUP:
                // Clicking the tray icon during a capture force-ends it: an exit that does
                // not depend on the capture windows themselves (spec 01 §1.12).
                if (_session.IsBusy) _session.Cancel("tray icon clicked");
                else Execute(new CaptureCommand(), trigger);
                break;

            case PInvoke.WM_MBUTTONUP:
                // Middle click pastes (spec 04 §4.5).
                Execute(new PinCommand(), trigger);
                break;

            case PInvoke.WM_RBUTTONUP:
                if (_session.IsBusy) _session.Cancel("tray icon clicked");
                ShowMenu();
                break;

            case BalloonClicked:
                var click = _balloonClick;
                _balloonClick = null;
                click?.Invoke();
                break;
        }
    }

    /// <summary>The tray menu, built anew each time it opens, so it is in the current language (spec 04 §4.5, 05 §5.7).</summary>
    /// <param name="activeKey">The key registered for a hotkey id, or null.</param>
    internal static HMENU BuildMenu(Func<int, string?> activeKey, bool hotkeysEnabled, ReleaseInfo? availableUpdate, bool? updateInstallable = null)
    {
        var menu = PInvoke.CreatePopupMenu();
        string Label(string text, int hotkeyId) => activeKey(hotkeyId) is { } key ? $"{text}\t{key}" : text;
        // The order of spec 04 §4.5.
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuSnip, Label(Strings.MenuSnip, 1));
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuSnipAndCopy, Label(Strings.CommandSnipAndCopy, 4));
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuScrollCapture, Label(Strings.MenuScrollCapture, 10));
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuCustomCapture, Label(Strings.MenuCustomCapture, 6));
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuPaste, Label(Strings.MenuPaste, 2));
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuTogglePins, Label(Strings.MenuTogglePins, 3));
        PinTrayMenu.Append(menu, activeKey(7));
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuClearHistory, Strings.MenuClearHistory);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | (hotkeysEnabled ? 0 : MENU_ITEM_FLAGS.MF_CHECKED),
            MenuDisableHotkeys, Strings.MenuDisableHotkeys);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuPreferences, Strings.MenuPreferences);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuHelp, Strings.MenuHelp);
        if (availableUpdate is { } update)
        {
            bool installable = updateInstallable ?? UpdateInstaller.Obstacle(update, out _) == UpdateProblem.None;
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuDownloadUpdate, string.Format(
                installable ? Strings.MenuInstallUpdate : Strings.MenuDownloadUpdate, update.Version));
        }
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuCheckUpdates, Strings.MenuCheckUpdates);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuExit, Strings.MenuExit);
        return menu;
    }

    private void ShowMenu()
    {
        var menu = BuildMenu(ActiveKey, AppSettings.Current.HotkeysEnabled, _availableUpdate, _availableUpdateInstallable);

        // The menu only dismisses on an outside click if its owner is the foreground window.
        PInvoke.SetForegroundWindow(Handle);
        PInvoke.GetCursorPos(out var pt);
        uint flags = (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY);
        int chosen = PInvoke.TrackPopupMenuEx(menu, flags, pt.X, pt.Y, Handle, null).Value;
        PInvoke.DestroyMenu(menu);
        if (PinTrayMenu.Handle(chosen)) return;

        if (chosen == MenuHelp) Dialogs.Open(UpdateCheck.HelpPage);
        else if (chosen == MenuDownloadUpdate && _availableUpdate is { } release) _updateFlow.Offer(release);

        Command? command = chosen switch
        {
            MenuSnip => new CaptureCommand(),
            MenuSnipAndCopy => new CaptureCommand { Outputs = CaptureOutputs.Clipboard },
            MenuScrollCapture => new CaptureCommand { Scroll = true },
            MenuCustomCapture => new CustomCaptureCommand(),
            MenuClearHistory => new ClearHistoryCommand(),
            MenuCheckUpdates => new CheckUpdatesCommand(),
            MenuPaste => new PinCommand(),
            MenuTogglePins => new PinsCommand(Toggle.Flip),
            MenuDisableHotkeys => new HotkeysCommand(Toggle.Flip),
            MenuPreferences => new PreferencesCommand(),
            MenuExit => new QuitCommand(),
            _ => null,
        };
        if (command is not null) Execute(command, Stopwatch.GetTimestamp());
    }

    private void Shutdown()
    {
        if (_shutDown) return;
        _shutDown = true;
        Lang.Changed -= OnLanguageChanged;
        _session.Cancel("exiting");
        SettingsWindow.CloseIfOpen();
        CustomCaptureWindow.CloseIfOpen();
        Feedback.Notifier = null;
        _updateFlow.Abandon();
        PInvoke.KillTimer(Handle, UpdateTimer);
        PInvoke.KillTimer(Handle, CornerTimer);
        // Closed pins are destroyed; the rest stay on disk for the next start (spec 03 §3.4).
        PinWindow.ShutDown();
        foreach (int id in _registeredHotkeys) PInvoke.UnregisterHotKey(Handle, id);

        var data = NewIconData();
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, in data);
        if (!_icon.IsNull) PInvoke.DestroyIcon(_icon);
        Log.Info("Exited");
    }
}
