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
        var autostartBefore = Autostart.Read();
        int applied = 0;
        var problems = new Dictionary<string, string>();
        var host = new SettingsHost(() => applied++, () => { }, action => problems.GetValueOrDefault(action));
        Settings Saved() => Settings.FromJson(File.ReadAllText(settingsFile));

        SettingsWindow.Open(host);
        Pump(300);
        var window = SettingsWindow.Current;
        Check("preferences: the window opens", window is not null && PInvoke.IsWindowVisible(window.Handle));
        if (window is null) return;
        for (int wait = 0; wait < 100 && autostartBefore is not null && window.Shown("@autostart") == ""; wait++) Pump(50);

        // Every page, in both themes, for looking at; and every setting on one page only.
        void Photograph(string suffix)
        {
            for (int page = 0; page < window.PageCount; page++)
            {
                window.SelectPage(page);
                // A page with many rows takes a few frames more to be drawn the first time.
                for (int wait = 0; wait < 20 && !window.PageReady; wait++) Pump(50);
                window.OpenFolded();
                Pump(250);
                SaveWindow(Path.Combine(directory, $"preferences-{page + 1}{suffix}.png"), window.Handle);
                if (!window.ScrollDown()) continue;
                Pump(150);
                SaveWindow(Path.Combine(directory, $"preferences-{page + 1}{suffix}-end.png"), window.Handle);
            }
        }
        // A window behind others is not drawn, and its list of pages opens with a movement.
        SaveWindow(Path.Combine(directory, "preferences-1.png"), window.Handle);
        Pump(400);
        Photograph("");
        window.Theme = Microsoft.UI.Xaml.ElementTheme.Dark;
        Photograph("-dark");
        window.Theme = Microsoft.UI.Xaml.ElementTheme.Default;
        var keys = Enumerable.Range(0, window.PageCount).SelectMany(window.KeysOn).ToList();
        var unbound = keys.Where(k => AppSettings.Current.Value(k) is null).ToList();
        Check("preferences: every row stands for settings this build knows, each once", unbound.Count == 0 && keys.Count >= 30 && keys.Distinct().Count() == keys.Count,
            unbound.Count > 0 ? string.Join(", ", unbound) : $"{keys.Count} settings on {window.PageCount} pages");

        // Looking at every page changed nothing.
        Check("preferences: opening the pages changes no setting", applied == 0, $"{applied}");
        Check("preferences: the shortcut and the way of starting are shown as they are",
            window.Shown("hotkeys.togglePins") == "Meta+Shift+F8" && window.Shown("@autostart") == (autostartBefore?.ToString() ?? ""), $"{window.Shown("hotkeys.togglePins")}, {window.Shown("@autostart")}");

        // One change of every kind of control: each in effect and saved at once.
        string quick = Path.Combine(home, "quick");
        var wrong = new List<string>();
        void Enter(string key, string typed, string? expected = null)
        {
            int before = applied;
            window.Enter(key, typed);
            string now = window.Shown(key) ?? "no such row";
            if (now != (expected ?? typed) || applied != before + 1 || Saved().ToJson() != AppSettings.Current.ToJson())
                wrong.Add($"{key}: {typed} became {now}, applied {applied - before} times");
        }
        Enter("detectElements", "false false");
        Enter("captureCursor", "true");
        Enter("maxHistoryRecords", "5000", "1000");
        int before = applied;
        window.Step("maxHistoryRecords", 999);
        Check("preferences: a step of a number is in effect at once", AppSettings.Current.MaxHistoryRecords == 999 && Saved().MaxHistoryRecords == 999 && applied == before + 1,
            $"{AppSettings.Current.MaxHistoryRecords}, applied {applied - before} times");
        window.Step("maxHistoryRecords", 1000);
        Enter("pinDefaultOpacity", "55");
        Enter("enterAction", "quickSave");
        Enter("fileNameTemplate", "Shot_$yyyy$.jpg");
        Enter("quickSaveFolder", quick);
        Enter("hotkeys.capture", "Mod+Alt+Shift+F7");
        Enter("hotkeys.pin", "");
        Enter("hotCorners.topLeft", "toggle-pins");
        Enter("uppercaseHex", "true true");
        Enter("imageQuality", "85");
        Enter("playSoundOnQuickSave", "true");
        var now = AppSettings.Current;
        Check("preferences: a change of any control is in effect and in the file at once", wrong.Count == 0
            && !now.DetectWindows && !now.DetectElements && now.CaptureCursor && now.MaxHistoryRecords == 1000 && now.PinDefaultOpacity == 55
            && now.EnterAction == CaptureAction.QuickSave && now.FileNameTemplate == "Shot_$yyyy$.jpg" && now.QuickSaveFolder == quick
            && now.Hotkeys.Capture == "Mod+Alt+Shift+F7" && now.Hotkeys.Pin == "" && now.HotCorners["topLeft"] == "toggle-pins"
            && now.UppercaseHex && now.OmitHexHash && now.ImageQuality == 85 && now.PlaySoundOnQuickSave, string.Join("; ", wrong));
        Enter("fileNameTemplate", "", new Settings().FileNameTemplate);
        Enter("fileNameTemplate", "Shot_$yyyy$.jpg");
        window.Enter("pinDefaultOpacity", "");
        window.Enter("pinDefaultOpacity", "abc");
        Check("preferences: an emptied file name is the default, and no number is no change", wrong.Count == 0 && AppSettings.Current.PinDefaultOpacity == 55
            && window.Shown("pinDefaultOpacity") == "55", string.Join("; ", wrong) + window.Shown("pinDefaultOpacity"));

        var onDisk = JsonNode.Parse(File.ReadAllText(settingsFile))!.AsObject();
        Check("preferences: what the window does not show is left in the file as it was",
            onDisk["fromAnotherBuild"] is JsonArray && (string)onDisk["hotkeys"]!["laterAction"]! == "F7" && (string)onDisk["hotkeys"]!["togglePins"]! == "Meta+Shift+F8", onDisk.ToJsonString());
        Check("preferences: starting with Windows is left alone", Autostart.Read() == autostartBefore);

        // A shortcut that does not work says so beside its field.
        problems["capture"] = "taken by a test";
        window.Refresh();
        Check("preferences: a shortcut that does not work says so in its row", window.Texts().Contains("taken by a test"));
        problems.Clear();

        // Defaults for the page in view, and back.
        window.Enter("hotCorners.bottomRight", "group next");
        string changed = AppSettings.Current.ToJson();
        window.PressDefaults();
        Pump(50);
        bool reset = AppSettings.Current.HotCorners.Values.All(c => c == "") && AppSettings.Current.Hotkeys.Capture == new Settings().Hotkeys.Capture
            && AppSettings.Current.PinDefaultOpacity == 55 && window.Notice == Strings.SettingsDefaultsDone;
        SaveWindow(Path.Combine(directory, "preferences-defaults.png"), window.Handle);
        window.PressUndo();
        Pump(50);
        bool Same(string json) => JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(changed));
        Check("preferences: defaults are for the page in view only, and can be undone", reset && Same(AppSettings.Current.ToJson()) && Same(Saved().ToJson())
            && window.Shown("hotCorners.bottomRight") == "group next" && window.Notice is null,
            $"reset {reset}, notice {window.Notice}, corner {window.Shown("hotCorners.bottomRight")}, settings {Same(AppSettings.Current.ToJson())}, file {Same(Saved().ToJson())}");

        window.Enter("textPinFontSize", "21");
        window.PressDefaults();
        Pump(50);
        Check("preferences: defaults hold for numbers too", AppSettings.Current.TextPinFontSize == new Settings().TextPinFontSize && Saved().PinDefaultOpacity == new Settings().PinDefaultOpacity,
            $"{AppSettings.Current.TextPinFontSize}, {Saved().PinDefaultOpacity}");
        window.PressUndo();
        Pump(50);

        // A setting changed elsewhere is shown, and not put back by a change made here.
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?> { ["maxHistoryAreas"] = 33, ["hotCorners.topRight"] = "capture --full" }));
        window.Refresh();
        window.Enter("captureCursor", "false");
        Check("preferences: a change made elsewhere is shown and kept", window.Shown("maxHistoryAreas") == "33" && AppSettings.Current.MaxHistoryAreas == 33
            && window.Shown("hotCorners.topRight") == "capture --full" && AppSettings.Current.HotCorners["topRight"] == "capture --full");

        // One window, which opens again on the page it was closed on.
        SettingsWindow.Open(host);
        Check("preferences: there is one window at most", ReferenceEquals(window, SettingsWindow.Current));
        int page = window.CurrentPage;
        SettingsWindow.CloseIfOpen();
        Pump(30);
        bool closed = SettingsWindow.Current is null;
        SettingsWindow.Open(host);
        window = SettingsWindow.Current!;
        Check("preferences: opened again it shows the page it was closed on", closed && window.CurrentPage == page && page > 0, $"page {window.CurrentPage}");

        // A settings file that cannot be written: said in the window until a save succeeds, and nothing is lost meanwhile.
        string file = File.ReadAllText(settingsFile);
        File.SetAttributes(settingsFile, FileAttributes.ReadOnly);
        try
        {
            window.Enter("pinDefaultOpacity", "70");
            Pump(50);
            Check("preferences: a change that cannot be saved holds, and the window says it is not saved", window.Notice?.Contains(settingsFile) == true
                && AppSettings.Current.PinDefaultOpacity == 70 && File.ReadAllText(settingsFile) == file, $"{window.Notice}");
            SaveWindow(Path.Combine(directory, "preferences-not-saved.png"), window.Handle);
            window.SelectPage(0);
            Check("preferences: the message stays on every page", window.Notice is not null);
        }
        finally
        {
            File.SetAttributes(settingsFile, FileAttributes.Normal);
        }
        window.Enter("captureCursor", "true");
        Check("preferences: once the file can be written everything is saved and the message goes", window.Notice is null && Saved().PinDefaultOpacity == 70 && Saved().CaptureCursor, $"{window.Notice}");

        window.Enter("pinDefaultOpacity", "70.4");
        Check("preferences: a number is shown as it was understood, also when nothing changes", window.Typed("pinDefaultOpacity") == "70", $"{window.Typed("pinDefaultOpacity")}");

        // On a narrow window the controls go under their labels.
        window.Resize(500, 700);
        var cutOff = new List<string>();
        for (int p = 0; p < window.PageCount; p++)
        {
            window.SelectPage(p);
            Pump(300);
            cutOff.AddRange(window.CutOff());
        }
        Check("preferences: nothing is cut off on a narrow window", cutOff.Count == 0, string.Join(", ", cutOff));
        window.SelectPage(3);
        Pump(300);
        SaveWindow(Path.Combine(directory, "preferences-narrow.png"), window.Handle);
        window.CloseWhileTyping("textPinMargin", "17");
        Pump(50);
        Check("preferences: a number still being typed counts when the window closes", SettingsWindow.Current is null && Saved().TextPinMargin == 17, $"{Saved().TextPinMargin}");
    }

    private static void CustomCaptureDialog(string directory, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        var monitors = Monitors.Enumerate();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary, monitors[0]).Bounds;
        var region = new RectI(primary.X + 200, primary.Y + 150, 320, 240);

        CaptureCommand? asked = null;
        CustomCaptureWindow.Open(region, command => asked = command);
        Pump(300);
        var dialog = CustomCaptureWindow.Current;
        Check("custom capture: the dialog opens", dialog is not null && PInvoke.IsWindowVisible(dialog.Handle));
        if (dialog is null) return;
        SaveWindow(Path.Combine(directory, "custom-capture.png"), dialog.Handle);

        (bool, bool) Asks(CaptureRegion kind)
        {
            dialog.Fill(kind, region, 0, false);
            return dialog.Asks;
        }
        Check("custom capture: only the numbers the chosen region needs are asked for",
            Asks(CaptureRegion.Interactive) == (false, false) && Asks(CaptureRegion.Size) == (false, true) && Asks(CaptureRegion.Full) == (false, false) && Asks(CaptureRegion.Area) == (true, true));
        Pump(150);
        SaveWindow(Path.Combine(directory, "custom-capture-area.png"), dialog.Handle);
        Check("custom capture: the window is as high as what it asks for", dialog.Overflow is <= 0 and > -2, $"{dialog.Overflow}");

        dialog.Fill(CaptureRegion.Area, region with { Width = 0 }, 1.5, false);
        dialog.PressOk();
        Pump(150);
        SaveWindow(Path.Combine(directory, "custom-capture-problem.png"), dialog.Handle);
        Check("custom capture: a size of nothing is not taken, and the window says why", CustomCaptureWindow.Current is not null && asked is null && dialog.Problem == string.Format(Strings.CustomNumberProblem, 1, 100000)
            && dialog.Overflow is <= 0 and > -2, $"{asked?.Area}, {dialog.Problem}, {dialog.Overflow}");

        dialog.Fill(CaptureRegion.Area, region, 5000, false);
        dialog.LeaveField();
        dialog.PressOk();
        Pump(100);
        Check("custom capture: nor is a delay that is too long", CustomCaptureWindow.Current is not null && asked is null && dialog.Problem == string.Format(Strings.CustomNumberProblem, 0, 3600), $"{asked?.DelaySeconds}, {dialog.Problem}");

        dialog.Fill(CaptureRegion.Area, region, 1.5, false);
        dialog.PressOk();
        Pump(100);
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

        // Top-left toggles the pins, bottom-right captures the screen.
        AppSettings.Replace(AppSettings.Current.With(new Dictionary<string, JsonNode?>
        {
            ["hotCornersEnabled"] = true, ["hotCorners.topLeft"] = "toggle-pins", ["hotCorners.topRight"] = "", ["hotCorners.bottomLeft"] = "", ["hotCorners.bottomRight"] = "capture --screen -o clipboard",
        }));
        var watcher = new HotCornerWatcher();
        var problems = watcher.Configure(AppSettings.Current);
        Check("hot corners: the commands from the settings are understood", problems.Count == 0 && watcher.IsWatching, string.Join("; ", problems));

        // The pointer comes to rest in the corner: nothing for half a second, then the command, once.
        long t = 10_000;
        var fired = new List<Command>();
        void Rest(PointI? at, bool button, int milliseconds)
        {
            for (int elapsed = 0; elapsed <= milliseconds; elapsed += 100, t += 100)
                if (watcher.Tick(at, () => button, screens, t) is { } command) fired.Add(command);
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
            ImageCodec.Save(file, pixels, width, height, quality: quality);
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
        settings.RememberLastExtension = remember;
        settings.LastExtension = before;
        AppSettings.Save();
    }
}
