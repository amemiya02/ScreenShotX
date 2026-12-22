using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;

namespace ScreenShotX.App;

/// <summary>
/// Self-test sections for the app-level features: the preferences window, the custom capture
/// dialog, hot corners, the update check and the sounds and notifications after an output.
///
/// Nothing here touches the network, the user's settings, their autostart entries or their
/// ears: the settings live in the test's own folder, message boxes and opened pages are
/// recorded instead of shown, sounds are counted, and the update answers are canned.
/// </summary>
internal static unsafe partial class SelfTest
{
    private static void RunAppSections(string directory, Action<string, bool, string> check, StringBuilder report)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);

        string home = Path.Combine(directory, "app");
        if (Directory.Exists(home))
        {
            foreach (string file in Directory.GetFiles(home)) File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(home, recursive: true);
        }
        Directory.CreateDirectory(home);
        string settingsFile = Path.Combine(home, "settings.json");
        File.WriteAllText(settingsFile, """
            { "version": 1, "language": "en", "fromAnotherBuild": [1, "two"], "pinDefaultOpacity": 80, "enterAction": "pin", "autoSave": true,
              "hotkeys": { "capture": "Mod+Alt+Shift+F9", "togglePins": "Meta+Shift+F8", "laterAction": "F7" },
              "hotCorners": { "bottomLeft": "pin" } }
            """);

        Dialogs.Silent = true;
        Feedback.Mute = true;
        Autostart.ReadOnly = true;
        try
        {
            Check("app: the test's own settings file is read", AppSettings.Load(settingsFile) && AppSettings.Current.PinDefaultOpacity == 80);
            Preferences(home, settingsFile, directory, Check);
            LanguageSwitch(settingsFile, Check);
            CustomCaptureDialog(directory, Check);
            Corners(Check);
            Updates(home, Check);
            UpdateInstall(directory, Check);
            OutputSettings(home, Check);
            SoundsAndNotifications(home, Check);
        }
        finally
        {
            SettingsWindow.CloseIfOpen();
            CustomCaptureWindow.CloseIfOpen();
            Feedback.Notifier = null;
            Feedback.Mute = false;
            Dialogs.Silent = false;
            Autostart.ReadOnly = false;
            if (File.Exists(settingsFile)) File.SetAttributes(settingsFile, FileAttributes.Normal);
        }
    }

    /// <summary>A picture of one window, for looking at its layout.</summary>
    private static void SaveWindow(string path, HWND window)
    {
        // The visible frame, without the invisible borders that GetWindowRect includes.
        RECT r;
        if (PInvoke.DwmGetWindowAttribute(window, global::Windows.Win32.Graphics.Dwm.DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)).Failed
            && !PInvoke.GetWindowRect(window, out r)) return;
        var area = RectI.FromEdges(r.left, r.top, r.right, r.bottom).Intersect(Monitors.VirtualBounds(Monitors.Enumerate()));
        if (area.IsEmpty) return;
        // The picture is taken from the screen: for that moment nothing else may cover the window.
        const SET_WINDOW_POS_FLAGS keep = SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE;
        PInvoke.SetWindowPos(window, HWND.HWND_TOPMOST, 0, 0, 0, 0, keep);
        Pump(120);
        SaveScreen(path, area, out _);
        PInvoke.SetWindowPos(window, new HWND(-2), 0, 0, 0, 0, keep);
    }

    private static void Preferences(string home, string settingsFile, string directory, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        var autostartBefore = Autostart.Current;
        int applied = 0;

        SettingsWindow.Open(() => applied++);
        Pump(100);
        var window = SettingsWindow.Current;
        Check("preferences: the window opens", window is not null && PInvoke.IsWindowVisible(window.Handle));
        if (window is null) return;

        // Every page: its rows are in view, the others are not, and every row has a setting behind it.
        var keys = new List<string>();
        var unbound = new List<string>();
        bool pagesExclusive = true;
        var misplaced = new List<string>();
        for (int page = 0; page < window.PageCount; page++)
        {
            window.SelectPage(page);
            Pump(150);
            // A page with many cards takes a few frames more to be drawn the first time.
            for (int wait = 0; wait < 20 && !window.PageReady; wait++) Pump(50);
            Pump(100);
            SaveWindow(Path.Combine(directory, $"preferences-{page + 1}.png"), window.Handle);
            for (int other = 0; other < window.PageCount; other++)
                foreach (string key in window.KeysOn(other))
                    if (window.IsShown(key) != (other == page))
                    {
                        pagesExclusive = false;
                        misplaced.Add($"{key} on page {page + 1}");
                    }
            foreach (string key in window.KeysOn(page))
            {
                keys.Add(key);
                if (!window.IsBound(key)) unbound.Add(key);
            }
        }
        Check("preferences: seven pages, each showing only its own rows", window.PageCount == 7 && pagesExclusive, $"{window.PageCount} pages, {window.RowCount} rows; {string.Join(", ", misplaced.Take(8))}");

        // The same pages in the dark theme, for looking at; then back to the system's theme.
        window.Theme = Microsoft.UI.Xaml.ElementTheme.Dark;
        for (int page = 0; page < window.PageCount; page++)
        {
            window.SelectPage(page);
            Pump(150);
            // A page with many cards takes a few frames more to be drawn the first time.
            for (int wait = 0; wait < 20 && !window.PageReady; wait++) Pump(50);
            Pump(100);
            SaveWindow(Path.Combine(directory, $"preferences-{page + 1}-dark.png"), window.Handle);
        }
        window.Theme = Microsoft.UI.Xaml.ElementTheme.Default;
        window.SelectPage(0);
        Pump(50);
        Check("preferences: every row is bound to a setting this build knows", unbound.Count == 0 && keys.Count >= 30 && keys.Distinct().Count() == keys.Count,
            unbound.Count > 0 ? string.Join(", ", unbound) : $"{keys.Count} settings");

        // The controls show what is in effect.
        var wrong = new List<string>();
        foreach (string key in keys)
        {
            // Shortcuts with the Windows key ("Meta+Shift+F8" here) are shown like any other.
            string expected = AppSettings.Current.Value(key) is { } value ? (value.GetValueKind() == System.Text.Json.JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString()) : "?";
            if (window.Shown(key) != expected) wrong.Add($"{key}: {window.Shown(key)} instead of {expected}");
        }
        Check("preferences: every control shows the value in effect", wrong.Count == 0, string.Join("; ", wrong));
        Check("preferences: the start-with-Windows boxes show the system's state",
            window.Shown("@autostart") == (autostartBefore != AutostartMode.Off ? "true" : "false")
            && window.Shown("@autostartAdmin") == (autostartBefore == AutostartMode.Elevated ? "true" : "false"), $"{autostartBefore}");

        // One change of every kind of control, then OK.
        string quick = Path.Combine(home, "quick");
        bool entered = window.Enter("detectWindows", "false") && window.Enter("maxHistoryRecords", "5000") && window.Enter("pinDefaultOpacity", "55")
            && window.Enter("enterAction", "quickSave") && window.Enter("fileNameTemplate", "Shot_$yyyy$.jpg") && window.Enter("quickSaveFolder", quick)
            && window.Enter("autoSaveFolder", "") && window.Enter("hotkeys.capture", "Mod+Alt+Shift+F7") && window.Enter("hotkeys.pin", "")
            && window.Enter("hotCorners.topLeft", "toggle-pins") && window.Enter("hotCorners.bottomRight", " capture --screen -o clipboard ")
            && window.Enter("hotCorners.topRight", "togle-pins") && window.Enter("checkForUpdates", "false") && window.Enter("playSoundOnQuickSave", "true");
        Check("preferences: values can be entered into every kind of control", entered);

        // A corner's command that cannot be understood keeps the window open and says why.
        window.SelectPage(0);
        Dialogs.Shown.Clear();
        window.PressOk();
        Pump(50);
        Check("preferences: a corner command with a mistake is refused with a message, on its page",
            SettingsWindow.Current is not null && applied == 0 && Dialogs.Shown.Count == 1 && Dialogs.Shown[0].Contains("togle-pins")
            && window.IsShown("hotCorners.topRight") && AppSettings.Current.DetectWindows, string.Join(" | ", Dialogs.Shown));

        window.Enter("hotCorners.topRight", "");
        Dialogs.Shown.Clear();
        window.PressOk();
        Pump(50);
        var now = AppSettings.Current;
        Check("preferences: OK closes the window and puts the values into effect",
            SettingsWindow.Current is null && applied == 1 && Dialogs.Shown.Count == 0
            && !now.DetectWindows && now.MaxHistoryRecords == 1000 && now.PinDefaultOpacity == 55 && now.EnterAction == CaptureAction.QuickSave
            && now.FileNameTemplate == "Shot_$yyyy$.jpg" && now.QuickSaveFolder == quick && now.AutoSaveFolder == new Settings().AutoSaveFolder
            && now.Hotkeys.Capture == "Mod+Alt+Shift+F7" && now.Hotkeys.Pin == "" && !now.CheckForUpdates && now.PlaySoundOnQuickSave
            && now.HotCorners.Count == 3 && now.HotCorners["topLeft"] == "toggle-pins" && now.HotCorners["bottomRight"] == "capture --screen -o clipboard"
            && now.HotCorners["bottomLeft"] == "pin",
            now.ToJson().ReplaceLineEndings(" "));

        var onDisk = JsonNode.Parse(File.ReadAllText(settingsFile))!.AsObject();
        Check("preferences: the file is written, with what the window does not show left as it was",
            onDisk["fromAnotherBuild"] is JsonArray && (string)onDisk["hotkeys"]!["laterAction"]! == "F7" && (string)onDisk["hotkeys"]!["togglePins"]! == "Meta+Shift+F8"
            && (bool)onDisk["autoSave"]! && (int)onDisk["pinDefaultOpacity"]! == 55 && onDisk["autoSaveFolder"] is null
            && Settings.FromJson(File.ReadAllText(settingsFile)).ToJson() == now.ToJson(), onDisk.ToJsonString());
        Check("preferences: start with Windows is left alone when its boxes are not touched", Autostart.Current == autostartBefore);

        // Opened again: the new values, and the page it was closed on.
        SettingsWindow.Open(() => applied++);
        Pump(50);
        window = SettingsWindow.Current!;
        int cornersPage = Enumerable.Range(0, window.PageCount).First(p => window.KeysOn(p).Contains("hotCorners.topLeft"));
        Check("preferences: opened again it shows the saved values on the page it was closed on",
            window.CurrentPage == cornersPage && window.Shown("hotCorners.topLeft") == "toggle-pins" && window.Shown("hotkeys.capture") == "Mod+Alt+Shift+F7"
            && window.Shown("hotkeys.pin") == "" && window.Shown("enterAction") == "quickSave" && window.Shown("maxHistoryRecords") == "1000"
            && window.Shown("detectWindows") == "false",
            $"page {window.CurrentPage}, {window.Shown("hotCorners.topLeft")}, {window.Shown("hotkeys.capture")}, {window.Shown("maxHistoryRecords")}");

        // "Restore defaults" resets the page in view only, and only in the window.
        window.PressDefaults();
        Check("preferences: restore defaults resets the controls of the page in view, not the settings",
            window.Shown("hotCorners.topLeft") == "" && window.Shown("hotCornersEnabled") == "true" && window.Shown("detectWindows") == "false"
            && AppSettings.Current.HotCorners.Count == 3);
        SettingsWindow.CloseIfOpen();
        Pump(30);
        Check("preferences: closing without OK changes nothing", SettingsWindow.Current is null && applied == 1 && AppSettings.Current.HotCorners.Count == 3
            && Settings.FromJson(File.ReadAllText(settingsFile)).HotCorners.Count == 3);

        // A second "open" brings the one window forward instead of making another.
        SettingsWindow.Open(() => applied++);
        var first = SettingsWindow.Current;
        SettingsWindow.Open(() => applied++);
        Check("preferences: there is one window at most", ReferenceEquals(first, SettingsWindow.Current));
        SettingsWindow.CloseIfOpen();

        // A setting changed elsewhere while the window is open (the file edited by hand) is not put back by OK.
        SettingsWindow.Open(() => applied++);
        window = SettingsWindow.Current!;
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["maxHistoryAreas"] = 33, ["hotCorners.topLeft"] = "  pin " }));
        window.Enter("captureCursor", "true");
        window.PressOk();
        Pump(30);
        Check("preferences: OK writes only what was changed in the window", AppSettings.Current.MaxHistoryAreas == 33 && AppSettings.Current.CaptureCursor
            && AppSettings.Current.HotCorners["topLeft"] == "pin" && applied == 2, $"{AppSettings.Current.MaxHistoryAreas}");
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["hotCorners.topLeft"] = "toggle-pins" }));

        // A settings file that cannot be written: said in the window, and again when OK is pressed.
        string before = File.ReadAllText(settingsFile);
        File.SetAttributes(settingsFile, FileAttributes.ReadOnly);
        try
        {
            int rowsBefore = first!.RowCount;
            SettingsWindow.Open(() => applied++);
            window = SettingsWindow.Current!;
            Check("preferences: a file that cannot be written is pointed out in the window", !AppSettings.CanWrite() && window.RowCount == rowsBefore + 1);
            window.Enter("pinDefaultOpacity", "70");
            Dialogs.Shown.Clear();
            window.PressOk();
            Pump(30);
            Check("preferences: when saving fails the user is told, and the change holds for this run",
                Dialogs.Shown.Count == 1 && Dialogs.Shown[0].Contains(settingsFile) && AppSettings.Current.PinDefaultOpacity == 70
                && File.ReadAllText(settingsFile) == before && applied == 3,
                $"shown {Dialogs.Shown.Count}, opacity {AppSettings.Current.PinDefaultOpacity}, file kept {File.ReadAllText(settingsFile) == before}, applied {applied}: {string.Join(" | ", Dialogs.Shown).ReplaceLineEndings(" ")}");
        }
        finally
        {
            File.SetAttributes(settingsFile, FileAttributes.Normal);
        }
        Check("preferences: once the file can be written again it is saved", AppSettings.CanWrite() && AppSettings.Save()
            && Settings.FromJson(File.ReadAllText(settingsFile)).PinDefaultOpacity == 70);
    }

    private static void CustomCaptureDialog(string directory, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        var monitors = Monitors.Enumerate();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary, monitors[0]).Bounds;
        var region = new RectI(primary.X + 200, primary.Y + 150, 320, 240);

        CaptureCommand? asked = null;
        CustomCaptureWindow.Open(new RectI(primary.X + 10, primary.Y + 20, 300, 200), command => asked = command);
        Pump(100);
        var dialog = CustomCaptureWindow.Current;
        Check("custom capture: the dialog opens with the given region", dialog is not null && PInvoke.IsWindowVisible(dialog.Handle)
            && dialog.Shown == ($"{primary.X + 10}", $"{primary.Y + 20}", "300", "200") && dialog.PositionEnabled && dialog.SizeEnabled);
        if (dialog is null) return;
        SaveWindow(Path.Combine(directory, "custom-capture.png"), dialog.Handle);

        dialog.SelectRegion(CaptureRegion.Size);
        bool sizeOnly = !dialog.PositionEnabled && dialog.SizeEnabled;
        dialog.SelectRegion(CaptureRegion.Full);
        bool neither = !dialog.PositionEnabled && !dialog.SizeEnabled;
        dialog.SelectRegion(CaptureRegion.Area);
        Check("custom capture: only the fields the chosen region needs can be typed in", sizeOnly && neither && dialog.PositionEnabled && dialog.SizeEnabled);

        Dialogs.Shown.Clear();
        dialog.Fill($"{region.X}", $"{region.Y}", "0", $"{region.Height}", "1.5", false);
        dialog.PressOk();
        Check("custom capture: a size of nothing is refused with a message", CustomCaptureWindow.Current is not null && asked is null && Dialogs.Shown.Count == 1);

        dialog.Fill($"{region.X}", $"{region.Y}", $"{region.Width}", $"{region.Height}", "1,5", false);
        dialog.PressOk();
        Pump(50);
        Check("custom capture: OK closes the dialog and asks for that region after the delay",
            CustomCaptureWindow.Current is null && asked is { Region: CaptureRegion.Area, DelaySeconds: 1.5, Outputs: CaptureOutputs.None } && asked.Area == region,
            asked is null ? "nothing asked" : $"{asked.Region} {asked.Area} after {asked.DelaySeconds} s");

        // The command it makes captures that region; here straight into a pin, without the wait.
        if (asked is not null)
        {
            var session = new CaptureSession();
            session.Prepare();
            session.Start(Stopwatch.GetTimestamp(), asked with { DelaySeconds = 0, Outputs = CaptureOutputs.Pin });
            Pump(100);
            Check("custom capture: the capture takes exactly the preset region",
                !session.IsActive && PinWindow.All.Count == 1 && PinWindow.All[0].ImagePixels == (region.Width, region.Height)
                && PinWindow.All[0].ImageOrigin == new PointI(region.X, region.Y));
            PinWindow.DestroyAll();
            Pump(50);

            // Without an output the capture screen opens with the region already selected.
            bool started = session.Start(Stopwatch.GetTimestamp(), asked with { DelaySeconds = 0 });
            Pump(100);
            Check("custom capture: without \"copy at once\" the capture screen opens on that region", started && session.IsActive && session.Model?.Selection == region);
            session.Cancel("selftest");
            Pump(50);
        }

        // Asked for again, there is still only one dialog; Cancel closes it without a capture.
        asked = null;
        CustomCaptureWindow.Open(region, command => asked = command);
        var one = CustomCaptureWindow.Current;
        CustomCaptureWindow.Open(region, command => asked = command);
        bool single = ReferenceEquals(one, CustomCaptureWindow.Current);
        CustomCaptureWindow.CloseIfOpen();
        Pump(30);
        Check("custom capture: one dialog at most, and closing it captures nothing", single && CustomCaptureWindow.Current is null && asked is null);
    }

    private static void Corners(Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        var screens = Monitors.Enumerate().Select(m => m.Bounds).ToList();
        var primary = Monitors.Enumerate().FirstOrDefault(m => m.IsPrimary).Bounds;
        var topLeft = new PointI(primary.X, primary.Y);
        var bottomRight = new PointI(primary.Right - 1, primary.Bottom - 1);
        var middle = new PointI(primary.X + primary.Width / 2, primary.Y + primary.Height / 2);

        // The settings the preferences section left: top-left toggles the pins, bottom-right captures the screen.
        var watcher = new HotCornerWatcher();
        var problems = watcher.Configure(AppSettings.Current);
        Check("hot corners: the commands from the settings are understood", problems.Count == 0 && watcher.IsWatching, string.Join("; ", problems));

        // The pointer comes to rest in the corner: nothing for half a second, then the command, once.
        long t = 10_000;
        var fired = new List<Command>();
        void Rest(PointI? at, bool button, int milliseconds)
        {
            for (int elapsed = 0; elapsed <= milliseconds; elapsed += 100, t += 100)
                if (watcher.Tick(at, button, screens, t) is { } command) fired.Add(command);
        }
        Rest(middle, false, 300);
        Rest(topLeft, false, 400);
        bool early = fired.Count > 0;
        Rest(topLeft, false, 3000);
        Check("hot corners: resting in a corner runs its command once, after about half a second",
            !early && fired.Count == 1 && fired[0] == new PinsCommand(Toggle.Flip), $"{fired.Count} fired");

        fired.Clear();
        Rest(middle, false, 200);
        Rest(bottomRight, false, 300);
        Rest(middle, false, 200);
        bool passing = fired.Count == 0;
        Rest(bottomRight, true, 1000);
        Rest(bottomRight, false, 1000);
        bool dragging = fired.Count == 0;
        Rest(middle, false, 200);
        // While a capture is open the pointer counts as being nowhere.
        Rest(null, false, 1000);
        bool capturing = fired.Count == 0;
        Rest(bottomRight, false, 1000);
        Check("hot corners: passing through, a drag into the corner and an open capture do not fire; the next visit does",
            passing && dragging && capturing && fired.Count == 1 && fired[0] is CaptureCommand { Region: CaptureRegion.Screen, Outputs: CaptureOutputs.Clipboard, IsSilent: true },
            $"passing {passing}, dragging {dragging}, capturing {capturing}, then {fired.Count}");

        // The command a corner fires does what it does from anywhere else: here, hide and show the pins.
        var pin = PinWindow.Create(new byte[40 * 30 * 4], 40, 30, new PointI(primary.X + 300, primary.Y + 300), 1f);
        Pump(50);
        fired.Clear();
        Rest(middle, false, 200);
        Rest(topLeft, false, 1000);
        if (fired is [PinsCommand { Visible: Toggle.Flip }]) PinWindow.SetAllVisible(PinWindow.AllHidden);
        Pump(50);
        Check("hot corners: the fired command hides the pins", !PInvoke.IsWindowVisible(pin.Handle) && PinWindow.All.Count == 1);
        PinWindow.DestroyAll();
        Pump(50);

        // A corner with a mistake is named and left out; the switch turns all of them off.
        var broken = AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["hotCorners.topRight"] = "capture --area 1" });
        problems = watcher.Configure(broken);
        fired.Clear();
        Rest(middle, false, 200);
        Rest(new PointI(primary.Right - 1, primary.Y), false, 1000);
        Check("hot corners: a command with a mistake is reported and does nothing", problems.Count == 1 && fired.Count == 0 && watcher.IsWatching, string.Join("; ", problems));
        watcher.Configure(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["hotCornersEnabled"] = false }));
        Rest(middle, false, 200);
        Rest(topLeft, false, 1000);
        Check("hot corners: turned off, nothing is watched", !watcher.IsWatching && fired.Count == 0);
    }

    private static void Updates(string home, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        const string canned = """
            { "tag_name": "v9.9.9", "html_url": "https://github.com/amemiya02/ScreenShotX/releases/tag/v9.9.9",
              "assets": [ { "name": "ScreenShotX-9.9.9-windows-x64.zip" }, { "name": "ScreenShotX-9.9.9-macos.zip" } ] }
            """;
        var notes = new List<(string Title, string Text, Action? Click)>();
        void Notify(string title, string text, bool warning, Action? click) => notes.Add((title, text, click));
        // The question about a newer release, as the app asks it; nothing can be installed here,
        // because this canned release lists no digest.
        var flow = new UpdateFlow(default, 0, 0, () => false, Notify, () => { });
        string stateFile = Path.Combine(home, "update-check.txt");
        File.Delete(stateFile);
        Dialogs.Shown.Clear();
        Dialogs.SilentChoice = null;

        Check("updates: nothing has been checked yet, so a check is due", Updater.LastCheckUtc is null && UpdateCheck.IsDue(Updater.LastCheckUtc, DateTime.UtcNow));

        // No connection: the daily check keeps quiet and stays due; a check the user asked for says so.
        var offline = UpdateCheck.Evaluate(0, null, "0.1.0");
        bool quiet = Updater.Present(offline, answer: false, "0.1.0", Notify, flow.Offer) is null && notes.Count == 0 && Dialogs.Shown.Count == 0;
        bool told = Updater.Present(offline, answer: true, "0.1.0", Notify, flow.Offer) is null && Dialogs.Shown.Count == 1;
        Check("updates: without a connection the daily check is silent and tries again, a requested one answers",
            quiet && told && Updater.LastCheckUtc is null);

        // A newer release, found by the daily check: one notification; clicking it asks, and the answer opens the release page.
        Dialogs.Shown.Clear();
        var newer = UpdateCheck.Evaluate(200, canned, "0.1.0");
        var kept = Updater.Present(newer, answer: false, "0.1.0", Notify, flow.Offer);
        bool notified = kept?.Release?.Version == "9.9.9" && notes.Count == 1 && notes[0].Title.Contains("9.9.9") && notes[0].Text.Contains("0.1.0")
            && notes[0].Text == string.Format(Strings.UpdateAvailableBalloon, "9.9.9", "0.1.0") && Dialogs.Shown.Count == 0;
        Dialogs.SilentChoice = Strings.UpdatePageButton;
        notes.FirstOrDefault().Click?.Invoke();
        Check("updates: a newer release is announced once; clicking asks, and the download page opens when chosen",
            notified && Dialogs.Shown is [var question, "open https://github.com/amemiya02/ScreenShotX/releases/tag/v9.9.9"]
            && question.Contains(Strings.UpdateProblemText(UpdateProblem.Unverifiable)) && question.EndsWith($"[{Strings.UpdatePageButton}|{Strings.UpdateLaterButton}]", StringComparison.Ordinal)
            && newer.Release!.HasPackage(ReleaseInfo.WindowsPlatform), string.Join(" | ", Dialogs.Shown).ReplaceLineEndings(" "));
        Check("updates: the time of the check is kept, and the next one is a day away",
            File.Exists(stateFile) && Updater.LastCheckUtc is { } last && !UpdateCheck.IsDue(last, DateTime.UtcNow) && UpdateCheck.IsDue(last, DateTime.UtcNow.AddHours(25)));

        // Asked for by the user: the question at once instead of a notification; "later" opens nothing.
        notes.Clear();
        Dialogs.Shown.Clear();
        Dialogs.SilentChoice = Strings.UpdateLaterButton;
        Updater.Present(newer, answer: true, "0.1.0", Notify, flow.Offer);
        Dialogs.SilentChoice = null;
        Updater.Present(newer, answer: true, "0.1.0", Notify, flow.Offer);
        Check("updates: a requested check asks, and opens nothing unless told to", notes.Count == 0 && Dialogs.Shown.Count == 2 && Dialogs.Shown.All(d => d.Contains("9.9.9") && !d.StartsWith("open", StringComparison.Ordinal)),
            string.Join(" | ", Dialogs.Shown).ReplaceLineEndings(" "));

        // Up to date, or no release published at all: only a requested check says anything.
        Dialogs.Shown.Clear();
        var same = UpdateCheck.Evaluate(200, canned, "9.9.9");
        var none = UpdateCheck.Evaluate(404, "{}", "0.1.0");
        bool silent = Updater.Present(same, answer: false, "9.9.9", Notify, flow.Offer) is { Release: null } && Updater.Present(none, answer: false, "0.1.0", Notify, flow.Offer) is { Release: null }
            && notes.Count == 0 && Dialogs.Shown.Count == 0;
        Updater.Present(same, answer: true, "9.9.9", Notify, flow.Offer);
        Check("updates: up to date is only said when asked", silent && notes.Count == 0 && Dialogs.Shown.Count == 1 && Dialogs.Shown[0].Contains("9.9.9"));

        // An answer that points somewhere else never gets a page of its own.
        Dialogs.Shown.Clear();
        Dialogs.SilentChoice = Strings.UpdatePageButton;
        var odd = UpdateCheck.Evaluate(200, """{ "tag_name": "v9.9.9", "html_url": "https://example.com/get" }""", "0.1.0");
        Updater.Present(odd, answer: false, "0.1.0", Notify, flow.Offer);
        notes.LastOrDefault().Click?.Invoke();
        Check("updates: only the project's own release pages are ever opened", Dialogs.Shown is [var asked, "open " + UpdateCheck.ReleasesPage]
            && asked.Contains(Strings.UpdateProblemText(UpdateProblem.NoPackage)), string.Join(" | ", Dialogs.Shown).ReplaceLineEndings(" "));
        Dialogs.SilentChoice = null;

        Dialogs.Shown.Clear();
        notes.Clear();
        Updater.Present(UpdateCheck.Evaluate(403, "{}", "0.1.0"), answer: false, "0.1.0", Notify, flow.Offer);
        Updater.Present(UpdateCheck.Evaluate(200, "<html>", "0.1.0"), answer: true, "0.1.0", Notify, flow.Offer);
        Check("updates: a server error is silent for the daily check and explained for a requested one", notes.Count == 0 && Dialogs.Shown.Count == 1);
        Dialogs.Shown.Clear();
    }

    private static void SoundsAndNotifications(string home, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        var notes = new System.Collections.Concurrent.ConcurrentQueue<(string Title, string Text, bool Warning, Action? Click)>();
        Feedback.Notifier = (title, text, warning, click) => notes.Enqueue((title, text, warning, click));

        // The preferences section turned the quick-save sound on and pointed quick saves into the test's folder.
        int sounds = Feedback.SoundsPlayed;
        Feedback.CaptureCopied();
        bool silentByDefault = Feedback.SoundsPlayed == sounds;
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["playSoundOnCopy"] = true }));
        Feedback.CaptureCopied();
        Check("sounds: copying a capture plays the sound only when the setting is on", silentByDefault && Feedback.SoundsPlayed == sounds + 1);

        // A real quick save: the file appears, then the sound and the notification with its path.
        sounds = Feedback.SoundsPlayed;
        var pixels = new byte[32 * 16 * 4];
        Array.Fill(pixels, (byte)200);
        ImageOutput.QuickSave(pixels, 32, 16, null);
        for (int i = 0; i < 100 && notes.IsEmpty; i++) Pump(50);
        string quick = Path.Combine(home, "quick");
        string[] saved = Directory.Exists(quick) ? Directory.GetFiles(quick) : [];
        bool told = notes.TryDequeue(out var note);
        Check("quick save: the file is written, the sound plays and a notification names the file",
            saved.Length == 1 && told && !note.Warning && note.Text == saved[0] && Feedback.SoundsPlayed == sounds + 1 && saved[0].EndsWith(".jpg", StringComparison.Ordinal),
            $"{saved.Length} files, notified {told}");
        Dialogs.Shown.Clear();
        note.Click?.Invoke();
        Check("quick save: clicking the notification shows the file in its folder", saved.Length == 1 && Dialogs.Shown is [var reveal] && reveal == "reveal " + saved[0]);
        Dialogs.Shown.Clear();

        // Both switched off: the file is still written, quietly.
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["playSoundOnQuickSave"] = false, ["quickSaveNotification"] = false }));
        sounds = Feedback.SoundsPlayed;
        Feedback.QuickSaved(Path.Combine(quick, "quiet.png"));
        Check("quick save: with sound and notification off there is neither", notes.IsEmpty && Feedback.SoundsPlayed == sounds);

        // A quick save that fails is always reported.
        Feedback.QuickSaved(null);
        Check("quick save: a failure is reported as a warning", notes.TryDequeue(out var failure) && failure.Warning);

        // So is any other: here the folder is a file.
        string blocked = Path.Combine(quick, "in-the-way", "picture.png");
        File.WriteAllText(Path.Combine(quick, "in-the-way"), "");
        ImageOutput.Save(blocked, pixels, 32, 16);
        for (int i = 0; i < 100 && notes.IsEmpty; i++) Pump(50);
        Check("saving: a failure is reported, and a click on the message can save it elsewhere",
            notes.TryDequeue(out var unsaved) && unsaved is { Warning: true, Click: not null } && unsaved.Title == Strings.NotSavedTitle);
        Printing.PrintInBackground(default, pixels, 32, 16, 1);
        for (int i = 0; i < 100 && notes.IsEmpty; i++) Pump(50);
        Check("printing: so is a job that fails, which can be saved instead",
            notes.TryDequeue(out var unprinted) && unprinted is { Warning: true, Click: not null } && unprinted.Title == Strings.NotPrintedTitle);
        string free = Path.Combine(quick, "new", "picture.png"), held = Path.Combine(quick, "held.png");
        using (File.Create(held))
            Check("saving: whether a file can be written is found out without leaving one",
                ImageOutput.CanWrite(free) && !File.Exists(free) && !ImageOutput.CanWrite(blocked) && !ImageOutput.CanWrite(held));
        Check("saving: trying does not touch a file that is there", ImageOutput.CanWrite(saved[0]) && new FileInfo(saved[0]).Length > 0);
    }

    /// <summary>The settings of saved files: JPEG quality and the remembered format (spec 05 §5.3).</summary>
    private static void OutputSettings(string home, Action<string, bool, string> check)
    {
        // A picture with detail in it, so that the quality shows in the file size.
        const int width = 160, height = 120;
        var pixels = new byte[width * height * 4];
        var random = new Random(7);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)random.Next(256);
            pixels[i + 1] = (byte)(i / 4 % width);
            pixels[i + 2] = (byte)random.Next(128);
            pixels[i + 3] = 255;
        }
        long Size(string name, int quality)
        {
            string file = Path.Combine(home, name);
            ImageCodec.Save(file, pixels, width, height, quality);
            return new FileInfo(file).Length;
        }
        long low = Size("quality-5.jpg", 5), high = Size("quality-100.jpg", 100), automatic = Size("quality-auto.jpg", -1);
        long bitmapLow = Size("quality-5.bmp", 5), bitmapAutomatic = Size("quality-auto.bmp", -1), pngLow = Size("quality-5.png", 5), pngAutomatic = Size("quality-auto.png", -1);
        check("output: the image quality sets how far a JPEG is compressed, and leaves PNG and BMP alone",
            low > 0 && low * 2 < high && automatic > low && automatic < high && bitmapLow == bitmapAutomatic && pngLow == pngAutomatic
            && ImageCodec.Load(Path.Combine(home, "quality-5.jpg"), out int readWidth, out int readHeight) is not null && readWidth == width && readHeight == height,
            $"jpg 5: {low}, auto: {automatic}, 100: {high}");

        // The format of the last manual save is kept, in the settings file too.
        var settings = AppSettings.Current;
        string before = settings.LastExtension;
        bool remember = settings.RememberLastExtension;
        settings.RememberLastExtension = true;
        settings.LastExtension = "png";
        ImageOutput.RememberFormat(Path.Combine(home, "a picture.JPEG"));
        bool kept = settings.LastExtension == "jpg" && File.ReadAllText(AppSettings.FilePath).Contains("\"lastExtension\": \"jpg\"");
        ImageOutput.RememberFormat(Path.Combine(home, "notes.txt"));
        bool unknownIgnored = settings.LastExtension == "jpg";
        settings.RememberLastExtension = false;
        ImageOutput.RememberFormat(Path.Combine(home, "a picture.bmp"));
        bool offIgnored = settings.LastExtension == "jpg";
        check("output: the format chosen at a manual save is remembered, unless that is turned off",
            kept && unknownIgnored && offIgnored && ImageOutput.SaveFormat(".PNG") == "png" && ImageOutput.SaveFormat("gif") is null, settings.LastExtension);
        // A sound file of the user's own: played when it is a .wav file on this computer, the system's sound otherwise.
        string wave = Path.Combine(home, "click.wav");
        File.WriteAllBytes(wave, [.. "RIFF"u8, 36, 0, 0, 0, .. "WAVEfmt "u8, 16, 0, 0, 0, 1, 0, 1, 0, 0x40, 0x1F, 0, 0, 0x40, 0x1F, 0, 0, 1, 0, 8, 0, .. "data"u8, 0, 0, 0, 0]);
        File.WriteAllText(Path.Combine(home, "click.txt"), "not a sound");
        check("output: the sound file is used when it is a .wav file on this computer",
            Feedback.ChosenSound(wave) == wave && Feedback.ChosenSound("") is null && Feedback.ChosenSound(Path.Combine(home, "click.txt")) is null
            && Feedback.ChosenSound(Path.Combine(home, "missing.wav")) is null && Feedback.ChosenSound(@"\server.invalid\share\click.wav") is null && Feedback.ChosenSound("click.wav") is null, "");
        settings.RememberLastExtension = remember;
        settings.LastExtension = before;
        AppSettings.Save();
    }
}
