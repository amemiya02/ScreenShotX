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
    private const uint TrayMessage = PInvoke.WM_APP + 1;
    private const uint RunCommandsMessage = PInvoke.WM_APP + 2;
    private const uint SettingsTouchedMessage = PInvoke.WM_APP + 3;
    private const uint NotifyMessage = PInvoke.WM_APP + 4;
    private const uint UpdateResultMessage = PInvoke.WM_APP + 5;
    private const uint UpdateInstallMessage = PInvoke.WM_APP + 6;
    // NIN_BALLOONHIDE, NIN_BALLOONTIMEOUT and NIN_BALLOONUSERCLICK.
    private const uint BalloonHidden = PInvoke.WM_USER + 3, BalloonTimedOut = PInvoke.WM_USER + 4, BalloonClicked = PInvoke.WM_USER + 5;
    private const uint TrayIconId = 1;
    private const nuint SettingsTimer = 1, UpdateTimer = 2, CornerTimer = 3, UpdateInstallTimer = 4, TrayTimer = 5, CommandTimer = 6;
    private const uint FirstUpdateCheckDelay = 8_000, UpdateCheckInterval = 3_600_000, CornerInterval = 100, SettingsRetryDelay = 5_000,
        TrayInterval = 1_000, CommandInterval = 200;
    private const nuint FirstDelayTimer = 100;
    private const int MenuSnip = 1, MenuExit = 2, MenuPaste = 3, MenuTogglePins = 4, MenuDisableHotkeys = 5, MenuPreferences = 6,
        MenuSnipAndCopy = 7, MenuCustomCapture = 8, MenuClearHistory = 9, MenuHelp = 10, MenuCheckUpdates = 11, MenuDownloadUpdate = 12, MenuScrollCapture = 13;
    private const int ErrorHotkeyAlreadyRegistered = 1409;

    /// <summary>Every global hotkey: its name in the settings (<c>hotkeys.*</c>), and the command it runs.</summary>
    private static readonly (int Id, Func<string> Name, string Action, Command Command)[] HotkeyTable =
    [
        (1, () => Strings.MenuSnip, "capture", new CaptureCommand()),
        (2, () => Strings.MenuPaste, "pin", new PinCommand()),
        (3, () => Strings.MenuTogglePins, "togglePins", new PinsCommand(Toggle.Flip)),
        (4, () => Strings.CommandSnipAndCopy, "captureAndCopy", new CaptureCommand { Outputs = CaptureOutputs.Clipboard }),
        (5, () => Strings.CommandClickThrough, "toggleClickThrough", new ClickThroughCommand()),
        (6, () => Strings.MenuCustomCapture, "customCapture", new CustomCaptureCommand()),
        (7, () => Strings.CommandSwitchGroup, "switchGroup", new GroupCommand(GroupAction.Next)),
        (10, () => Strings.MenuScrollCapture, "scrollCapture", new CaptureCommand { Scroll = true }),
    ];

    private readonly CaptureSession _session = new();
    private readonly PendingCommands _commands = new();
    private readonly Dictionary<nuint, Command> _delayed = new();
    private readonly List<int> _registeredHotkeys = new();
    /// <summary>Why the hotkey of an action does not work, for those that do not.</summary>
    private readonly Dictionary<string, string> _hotkeyProblems = new();
    // The settings the hotkeys and the corners were last set up from; null: not set up.
    private string? _hotkeysFrom, _cornersFrom;
    private readonly HotCornerWatcher _corners = new();
    // Notices of worker threads on their way to this one, and those that wait for their turn on the screen.
    private readonly ConcurrentQueue<Notice> _posted = new();
    private readonly NoticeQueue _notices = new();
    private List<RectI> _screens = new();
    private bool _settingsReported;
    private ReleaseInfo? _availableUpdate;
    private bool _availableUpdateInstallable;
    private volatile UpdateOutcome? _updateOutcome;
    private bool _checkingUpdates, _updateAnswerWanted, _shutDown;
    private readonly UpdateFlow _updateFlow;
    private readonly uint _taskbarCreated;
    private nuint _nextDelayTimer = FirstDelayTimer;
    private HICON _icon;
    private bool _trayAdded, _trayFailed;
    private string _tip = "";

    public AppHost()
    {
        // A message-only window would not receive broadcasts (taskbar re-creation,
        // display changes), so this is an ordinary top-level window that is never shown.
        Create(SingleInstance.WindowClass, Strings.AppName, WINDOW_STYLE.WS_POPUP, WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, new RectI(0, 0, 0, 0));
        _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
        // Started as administrator, the window would not get Explorer's broadcast otherwise, and
        // the tray icon would stay lost after Explorer restarts. Command lines from ordinary
        // processes are deliberately not let through to an elevated instance (spec 04 §4.7).
        if (_taskbarCreated != 0) PInvoke.ChangeWindowMessageFilterEx(Handle, _taskbarCreated, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW, null);

        SnipHistory.Directory = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "snips");
        _session.RegionsFile = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "regions.txt");
        // Each tool's colour and size, kept between runs (spec 02 §2.3); region presets are settings.
        SavedStyles.File = Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "toolstyles.json");
        _session.SettingsChanged = SaveSettings;
        _session.Prepare();
        // The pins are kept beside the settings file, so a different settings file brings its own set of them.
        // With "auto backup" off nothing of the pins is written or read; what is on disk stays (spec 03 §3.7).
        PinStore.Directory = AppSettings.Current.AutoBackup ? Path.Combine(Path.GetDirectoryName(AppSettings.FilePath)!, "pins") : null;
        PinWindow.Annotate = _session.StartForPin;
        // Messages from worker threads come back here; one can be about the pins already.
        HWND host = Handle;
        Feedback.Notifier = (title, text, warning, click) =>
        {
            _posted.Enqueue(new Notice(title, text, warning, click));
            PInvoke.PostMessage(host, NotifyMessage, default, default);
        };
        // The groups are there from here on; the pins of the last run appear while the program
        // is in use already, below whatever is pinned meanwhile (spec 03 §3.7).
        PinStore.Restore(UpdateTrayTip);
        ServeTray();
        ApplyHotkeys(reportFailures: true);
        ApplyCorners(reportProblems: true);
        ReportUnreadableSettings();
        AppSettings.TakenOver += ApplySettings;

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
            ClearHotkeys();
        };

        // Hand edits to the settings file take effect without a restart.
        HWND handle = Handle;
        AppSettings.Watch(() => PInvoke.PostMessage(handle, SettingsTouchedMessage, default, default));

        // A new interface language (spec 05 §5.7): the tray tip and an open capture show it at once;
        // menus are built each time they open, and the preferences window follows by itself.
        Lang.Changed += OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        UpdateTrayTip();
        if (_session.IsBusy) _session.InvalidateTexts();
    }

    public static int Run()
    {
        while (PInvoke.GetMessage(out var msg, default, 0, 0).Value > 0)
        {
            // Keyboard navigation and accelerators of the WinUI windows, once WinUI is loaded.
            if (Fluent.XamlHost.PreTranslate(&msg)) continue;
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
                RunPending();
                return default;

            case SettingsTouchedMessage:
                // Editors write a file in several steps; wait until it has settled.
                PInvoke.SetTimer(Handle, SettingsTimer, 300, null);
                return default;

            case PInvoke.WM_TIMER:
                OnTimer(wParam.Value);
                return default;

            case NotifyMessage:
                while (_posted.TryDequeue(out var notice)) _notices.Add(notice);
                ServeTray();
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
                if (_corners.IsWatching) _screens = [.. Monitors.Enumerate().Select(m => m.Bounds)];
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
                    ServeTray();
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
            if (AppSettings.ReloadIfChanged()) ApplySettings();
            ReportUnreadableSettings();
        }
        else if (id == UpdateTimer)
        {
            PInvoke.SetTimer(Handle, UpdateTimer, UpdateCheckInterval, null);
            if (AppSettings.Current.CheckForUpdates && UpdateCheck.IsDue(Updater.LastCheckUtc, DateTime.UtcNow))
                CheckForUpdates(answer: false);
        }
        else if (id == TrayTimer)
        {
            ServeTray();
        }
        else if (id == CommandTimer)
        {
            RunPending();
        }
        else if (_delayed.Remove(id, out var command) && _commands.Add(command))
        {
            RunPending();
        }
    }

    // ---- Commands ----

    /// <summary>
    /// Takes a command to be performed once the message loop gets to it: one from a command line, of
    /// this launch or a later one. False when the app is leaving and will not perform it.
    /// </summary>
    public bool Enqueue(Command command)
    {
        if (!_commands.Add(command)) return false;
        PInvoke.PostMessage(Handle, RunCommandsMessage, default, default);
        return true;
    }

    /// <summary>Performs the commands whose turn has come. Those that wait for a capture to close are looked at again soon.</summary>
    private void RunPending()
    {
        // Told to exit: the open capture goes, and what was asked for before is still done.
        if (_commands.Closed) _session.Cancel("exiting");
        while (_commands.Next(_session.IsBusy) is { } command) Run(command);
        if (_commands.Any) PInvoke.SetTimer(Handle, CommandTimer, CommandInterval, null);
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
        // While a capture is in progress hotkeys and the like do nothing (spec 01 §1.12), except
        // leaving. Commands of a command line do not get here before it has closed (RunPending).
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
        if (!SingleInstance.Unpack(data, out string directory, out string[] words)) return false;
        // The sending process has checked the words already; this only fails for one of another version.
        if (CommandLine.Parse(words, directory, out string? error) is not { } invocation)
        {
            Log.Warn($"Command not understood: {error}");
            return false;
        }
        // The sending process is blocked until we return, so the command is only taken here and run
        // afterwards. Without one the sender asks whether an instance is here to stay.
        return invocation.Command is { } command ? Enqueue(command) : !_commands.Closed;
    }

    // The window writes the settings itself. What is wrong with them it says beside the setting.
    private void OpenPreferences() => SettingsWindow.Open(new SettingsHost(
        Applied: () => ApplySettings(report: false),
        CheckUpdates: () => CheckForUpdates(answer: true),
        HotkeyProblem: action => _hotkeyProblems.GetValueOrDefault(action)));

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

    /// <summary>New settings are in effect, from a file edited by hand.</summary>
    private void ApplySettings()
    {
        Log.Info("New settings");
        ApplySettings(report: true);
        SettingsWindow.Current?.Refresh();
    }

    private void ApplySettings(bool report)
    {
        ApplyHotkeys(report);
        ApplyCorners(report);
    }

    /// <summary>Reads the corners' commands from the settings and watches the pointer only if there are any.</summary>
    private void ApplyCorners(bool reportProblems)
    {
        var settings = AppSettings.Current;
        string from = string.Join('\n', settings.HotCorners.OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => $"{c.Key}={c.Value}").Prepend(settings.HotCornersEnabled.ToString()));
        if (from == _cornersFrom) return;
        _cornersFrom = from;
        var problems = _corners.Configure(settings);
        PInvoke.KillTimer(Handle, CornerTimer);
        if (_corners.IsWatching)
        {
            _screens = [.. Monitors.Enumerate().Select(m => m.Bounds)];
            PInvoke.SetTimer(Handle, CornerTimer, CornerInterval, null);
        }
        if (reportProblems && problems.Count > 0) Notify(Strings.CornerProblemTitle, string.Join("\n", problems), warning: true);
    }

    private void OnCornerTick()
    {
        // Never while a capture is open (spec 04 §4.7): the pointer then counts as being nowhere.
        PointI? pointer = !_session.IsBusy && PInvoke.GetCursorPos(out var pt) ? new PointI(pt.X, pt.Y) : null;
        if (_corners.Tick(pointer, () => IsButtonDown(VIRTUAL_KEY.VK_LBUTTON) || IsButtonDown(VIRTUAL_KEY.VK_RBUTTON) || IsButtonDown(VIRTUAL_KEY.VK_MBUTTON), _screens, Environment.TickCount64) is { } command)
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
        try
        {
            // The answer may be a message box; until it is closed no second check is started.
            if (_updateOutcome is { } outcome && Updater.Present(outcome, answer, Updater.Version, Notify, _updateFlow.Offer) is { } changed)
                (_availableUpdate, _availableUpdateInstallable) = (changed.Release, changed.Installable);
        }
        finally
        {
            _checkingUpdates = false;
            _updateAnswerWanted = false;
        }
    }

    // ---- Hotkeys ----

    /// <summary>Registers the hotkeys the settings ask for, replacing whatever was registered.</summary>
    private void ApplyHotkeys(bool reportFailures)
    {
        var settings = AppSettings.Current;
        string[] keys = [.. HotkeyTable.Select(h => (string)settings.Value("hotkeys." + h.Action)!)];
        string from = string.Join('\n', [settings.HotkeysEnabled.ToString(), settings.AllowSimpleHotkeys.ToString(), .. keys]);
        // Nothing to do for other settings, unless a key was taken that may be free by now.
        if (from == _hotkeysFrom && _hotkeyProblems.Count == 0) return;
        ClearHotkeys();
        _hotkeysFrom = from;
        var before = new Dictionary<string, string>(_hotkeyProblems);
        _hotkeyProblems.Clear();
        if (!settings.HotkeysEnabled)
        {
            Log.Info("Global hotkeys are disabled");
            UpdateTrayTip();
            return;
        }

        for (int i = 0; i < keys.Length; i++)
        {
            var (id, name, action, text) = (HotkeyTable[i].Id, HotkeyTable[i].Name(), HotkeyTable[i].Action, keys[i]);
            if (string.IsNullOrWhiteSpace(text)) continue; // not set
            int twin = Array.FindIndex(keys, 0, i, k => Hotkey.Same(k, text));

            if (!Hotkey.TryParse(text, out var hotkey) || !AppSettings.ToNative(hotkey, out var modifiers, out uint key))
            {
                _hotkeyProblems[action] = string.Format(Strings.HotkeyInvalid, name, text);
            }
            else if (twin >= 0)
            {
                // The system would refuse it too, but as if another program had the key.
                _hotkeyProblems[action] = string.Format(Strings.HotkeyTwice, name, hotkey.ToDisplayString(), HotkeyTable[twin].Name());
            }
            else if (hotkey.IsSimple && !settings.AllowSimpleHotkeys)
            {
                _hotkeyProblems[action] = string.Format(Strings.HotkeyTooSimple, name, hotkey.ToDisplayString());
            }
            else if (PInvoke.RegisterHotKey(Handle, id, modifiers | HOT_KEY_MODIFIERS.MOD_NOREPEAT, key))
            {
                _registeredHotkeys.Add(id);
            }
            else
            {
                int error = Marshal.GetLastPInvokeError();
                _hotkeyProblems[action] = string.Format(error == ErrorHotkeyAlreadyRegistered ? Strings.HotkeyInUse : Strings.HotkeyFailedOther, name, hotkey.ToDisplayString());
                Log.Warn($"Hotkey {hotkey} could not be registered, error {error}");
            }
        }
        Log.Info($"{_registeredHotkeys.Count} global hotkeys registered, {_hotkeyProblems.Count} problems");

        UpdateTrayTip();
        // A failed registration must be reported with its reason, never silently (spec 04 §4.2).
        var added = _hotkeyProblems.Where(p => before.GetValueOrDefault(p.Key) != p.Value).Select(p => p.Value).ToList();
        if (reportFailures && added.Count > 0)
            Notify(Strings.HotkeyFailedTitle, string.Join("\n", added) + "\n" + Strings.HotkeyFailedHint, warning: true);
    }

    private void ClearHotkeys()
    {
        foreach (int id in _registeredHotkeys) PInvoke.UnregisterHotKey(Handle, id);
        _registeredHotkeys.Clear();
        _hotkeysFrom = null;
    }

    private void SetHotkeysEnabled(bool enabled)
    {
        if (AppSettings.Current.HotkeysEnabled == enabled) return;
        AppSettings.Current.HotkeysEnabled = enabled;
        SaveSettings();
        ApplyHotkeys(reportFailures: enabled);
        SettingsWindow.Current?.Refresh();
    }

    /// <summary>The key currently registered for a hotkey, or null.</summary>
    private string? ActiveKey(int id) =>
        _registeredHotkeys.Contains(id) && Hotkey.TryParse((string?)AppSettings.Current.Value("hotkeys." + HotkeyTable.First(h => h.Id == id).Action), out var hotkey)
            ? hotkey.ToDisplayString()
            : null;

    /// <summary>Writes the settings; when that fails the user is told why (spec 05 §5.5).</summary>
    private void SaveSettings()
    {
        if (AppSettings.Save()) return;
        if (AppSettings.ReadError is not null) ReportUnreadableSettings(again: true);
        else Notify(Strings.SettingsNotWritableTitle, string.Format(Strings.SettingsNotWritable, AppSettings.FilePath), warning: true);
    }

    /// <summary>
    /// A settings file that cannot be read is reported, once, and left alone until it can be (spec
    /// 05 §5.5). One that another program keeps to itself is tried again every few seconds.
    /// </summary>
    private void ReportUnreadableSettings(bool again = false)
    {
        var error = AppSettings.ReadError;
        if (error is not null && (again || !_settingsReported)) Notify(Strings.SettingsUnreadableTitle, Strings.SettingsProblem(error), warning: true);
        _settingsReported = error is not null;
        if (error is not null and not System.Text.Json.JsonException) PInvoke.SetTimer(Handle, SettingsTimer, SettingsRetryDelay, null);
    }

    /// <summary>Reads the system's look again and, if it changed, redraws what the app draws itself (Theme).</summary>
    private void ApplyTheme()
    {
        if (!Capture.Theme.Refresh()) return;
        Pin.PinWindow.ApplyTheme();
        if (_session.IsBusy) _session.InvalidateAll();
    }

    // ---- Tray ----

    /// <summary>
    /// Puts the icon into the tray and shows the notices that wait. Tried again until both are done:
    /// at sign-in the taskbar may not be ready yet, and one notice waits for the other to go.
    /// </summary>
    private void ServeTray()
    {
        if (!_trayAdded) AddTrayIcon();
        if (_trayAdded) _notices.ShowNext(Environment.TickCount64, ShowNotice);
        if (!_trayAdded || _notices.Any) PInvoke.SetTimer(Handle, TrayTimer, TrayInterval, null);
    }

    private void AddTrayIcon()
    {
        if (_icon.IsNull)
            _icon = TrayIcon.Create(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXSMICON));

        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = TrayMessage;
        data.hIcon = _icon;
        data.szTip = _tip = TipText();

        // A taskbar that answers too late may have added it all the same: then it can be changed.
        bool again = _trayFailed;
        _trayAdded = PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_ADD, in data) || PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
        _trayFailed = !_trayAdded;
        if (_trayFailed && !again) Log.Warn("The tray icon could not be added; trying again");
        else if (_trayAdded && again) Log.Info("The tray icon is there now");
    }

    /// <summary>Version, the current capture and paste keys, and the number of pins (spec 04 §4.5).</summary>
    private string TipText()
    {
        string tip = $"{Strings.AppName} {Updater.Version}\n" +
                     $"{Strings.MenuSnip}: {ActiveKey(1) ?? Strings.TipNoHotkey}\n" +
                     $"{Strings.MenuPaste}: {ActiveKey(2) ?? Strings.TipNoHotkey}\n" +
                     string.Format(Strings.TipPinCount, PinWindow.All.Count) +
                     (PinWindow.GroupNames.Count > 1 ? string.Format(Strings.TipGroup, PinWindow.CurrentGroup) : "");
        return tip.Length > 127 ? tip[..127] : tip;
    }

    private void UpdateTrayTip()
    {
        string tip = TipText();
        if (!_trayAdded || tip == _tip) return;
        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.szTip = _tip = tip;
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
    }

    /// <param name="click">What clicking the notification does.</param>
    private void Notify(string title, string text, bool warning, Action? click = null)
    {
        _notices.Add(new Notice(title, text, warning, click));
        ServeTray();
    }

    private bool ShowNotice(Notice notice)
    {
        var data = NewIconData();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_INFO;
        data.dwInfoFlags = notice.Warning ? NOTIFY_ICON_INFOTIP_FLAGS.NIIF_WARNING : NOTIFY_ICON_INFOTIP_FLAGS.NIIF_INFO;
        data.szInfoTitle = notice.Title.Length > 63 ? notice.Title[..63] : notice.Title;
        data.szInfo = notice.Text.Length > 255 ? notice.Text[..255] : notice.Text;
        return PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_MODIFY, in data);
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

            case PInvoke.WM_MOUSEMOVE:
                // The tip is about to be read. Pins come and go in many ways; this is when their number matters.
                UpdateTrayTip();
                break;

            case BalloonHidden:
            case BalloonTimedOut:
                _notices.Gone();
                ServeTray();
                break;

            case BalloonClicked:
                var click = _notices.Clicked();
                ServeTray();
                click?.Invoke();
                break;
        }
    }

    /// <summary>The tray menu, built anew each time it opens, so it is in the current language (spec 04 §4.5, 05 §5.7).</summary>
    /// <param name="activeKey">The key registered for a hotkey id, or null.</param>
    internal static HMENU BuildMenu(Func<int, string?> activeKey, bool hotkeysEnabled, ReleaseInfo? availableUpdate, bool updateInstallable)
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
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, MenuDownloadUpdate, string.Format(
                updateInstallable ? Strings.MenuInstallUpdate : Strings.MenuDownloadUpdate, update.Version));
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
        _commands.Close();
        Lang.Changed -= OnLanguageChanged;
        AppSettings.TakenOver -= ApplySettings;
        _session.Cancel("exiting");
        SettingsWindow.CloseIfOpen();
        CustomCaptureWindow.CloseIfOpen();
        Feedback.Notifier = null;
        PInvoke.KillTimer(Handle, UpdateTimer);
        PInvoke.KillTimer(Handle, CornerTimer);
        // Closed pins are destroyed; the rest stay on disk for the next start (spec 03 §3.4).
        PinWindow.ShutDown();
        _updateFlow.Cancel();
        ClearHotkeys();

        var data = NewIconData();
        PInvoke.Shell_NotifyIcon(NOTIFY_ICON_MESSAGE.NIM_DELETE, in data);
        if (!_icon.IsNull) PInvoke.DestroyIcon(_icon);
        Log.Info("Exited");
    }
}
