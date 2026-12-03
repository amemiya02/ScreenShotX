using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using Windows.Win32.System.Com;
using Windows.Win32.System.Ole;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App;

// The self-test's sections for pin groups, rich text, transparency, drag and drop and the
// selection of several pins (spec 03 §3.3, §3.5, §3.6). They use a pin store of their own.
internal static unsafe partial class SelfTest
{
    private const int ScanKeyA = 0x1E, ScanKeyC = 0x2E;

    private static void RunPins(string directory, RectI bounds, RectI primary, bool testClipboard, Action<string, bool, string> report)
    {
        void Check(string name, bool ok, string detail = "") => report("pins: " + name, ok, detail);

        string store = Path.Combine(directory, "pins-groups");
        if (Directory.Exists(store)) Directory.Delete(store, recursive: true);
        PinStore.Directory = store;
        Check("an empty store starts with the default group", PinStore.Restore() == 0 && PinWindow.CurrentGroup == PinManifest.DefaultGroup && PinWindow.GroupNames.Count == 1);
        // Hints and questions would get into the pictures and wait for a person.
        PinHint.Enabled = false;
        PinWindow.Confirm = _ => true;
        var at = new PointI(primary.X + 300, primary.Y + 300);

        try
        {
            // ---- Groups ----
            var first = PinWindow.Create(Solid(120, 80, 0x2D7FF9), 120, 80, at, 1f);
            Check("a new group is created and becomes current", PinWindow.CreateGroup(" Work ") && PinWindow.CurrentGroup == "Work"
                && PinWindow.GroupNames.SequenceEqual(["Default", "Work"]));
            Check("a duplicate or empty group name is refused", !PinWindow.CreateGroup("Work") && !PinWindow.CreateGroup("  ") && PinWindow.GroupNames.Count == 2);
            Pump(50);
            Check("the pins of the other group leave the screen but stay", !PInvoke.IsWindowVisible(first.Handle) && PinWindow.All.Count == 0 && PinWindow.Everything.Count == 1);
            var second = PinWindow.Create(Solid(100, 60, 0x20A040), 100, 60, new PointI(at.X + 200, at.Y), 1f);
            Check("a new pin belongs to the current group", second.Group == "Work" && PinWindow.All.Count == 1);

            Check("the group hotkey goes on to the next group", PinWindow.Run(new GroupCommand(GroupAction.Next)) && PinWindow.CurrentGroup == "Default"
                && PInvoke.IsWindowVisible(first.Handle) && !PInvoke.IsWindowVisible(second.Handle), PinHint.LastText ?? "");
            Check("and says which group is shown", PinHint.LastText is { } hint && hint.Contains("Default"), PinHint.LastText ?? "");
            Pump(450);

            var parsed = CommandLine.Parse(["group", "rename", "Work", "Job"], directory, out _)?.Command as GroupCommand;
            Check("group rename from the command line", parsed is not null && PinWindow.Run(parsed) && second.Group == "Job" && PinWindow.GroupNames.SequenceEqual(["Default", "Job"]));
            parsed = CommandLine.Parse(["group", "switch", "Job"], directory, out _)?.Command as GroupCommand;
            Check("group switch from the command line", parsed is not null && PinWindow.Run(parsed) && PinWindow.CurrentGroup == "Job" && PInvoke.IsWindowVisible(second.Handle));
            Check("switching to a group that does not exist changes nothing", !PinWindow.SwitchGroup("Nowhere") && PinWindow.CurrentGroup == "Job");

            PinWindow.SwitchGroup("Default", flash: false);
            first.MoveToGroup("Job");
            Check("a pin moved to another group leaves the screen", first.Group == "Job" && !PInvoke.IsWindowVisible(first.Handle) && PinWindow.All.Count == 0);
            PinWindow.SwitchGroup("Job", flash: false);
            Check("and is on top of the pins there", PinWindow.All.Count == 2 && ReferenceEquals(PinWindow.All[^1], first));

            // Hide all, then switching shows the group.
            PinWindow.SetAllVisible(false);
            PinWindow.SwitchGroup("Default", flash: false);
            var third = PinWindow.Create(Solid(60, 60, 0xC03030), 60, 60, new PointI(at.X, at.Y + 200), 1f);
            Check("switching groups ends hide all", !PinWindow.AllHidden && PInvoke.IsWindowVisible(third.Handle));

            // The name dialog, answered the way a person would: type and press OK.
            NameDialog.Shown = (dialog, edit) =>
            {
                PInvoke.SetWindowText(edit, "Ideas");
                PInvoke.PostMessage(dialog, PInvoke.WM_COMMAND, 1, 0);
            };
            string? asked = PinTrayMenu.AskNewGroup(switchTo: false);
            NameDialog.Shown = null;
            Check("the name dialog creates a group", asked == "Ideas" && PinWindow.GroupNames.Contains("Ideas") && PinWindow.CurrentGroup == "Default", asked ?? "cancelled");

            // Exit and start again: all groups come back, only the current one is shown, in order.
            string[] order = [.. PinWindow.Everything.Select(p => p.Id)];
            PinWindow.ShutDown();
            Pump(100);
            var onDisk = PinManifest.FromJson(File.ReadAllText(Path.Combine(store, "manifest.json")));
            Check("the manifest lists the groups, the current one and each pin's group",
                onDisk.Groups.SequenceEqual(["Default", "Job", "Ideas"]) && onDisk.CurrentGroup == "Default"
                && onDisk.Pins.Select(p => p.Group).SequenceEqual(["Job", "Job", "Default"]), string.Join(",", onDisk.Pins.Select(p => p.Group)));
            int shown = PinStore.Restore();
            Pump(100);
            Check("the next start restores every group and shows the current one", shown == 1 && PinWindow.Everything.Count == 3 && PinWindow.All.Count == 1
                && PinWindow.Everything.Select(p => p.Id).SequenceEqual(order) && PinWindow.Everything.Count(p => PInvoke.IsWindowVisible(p.Handle)) == 1);

            // clear-group is the current group only; closing a group destroys its pins.
            PinWindow.ClearCurrentGroup();
            Pump(50);
            Check("clear-group destroys the current group's pins only", PinWindow.All.Count == 0 && PinWindow.Everything.Count == 2);
            string[] jobFiles = [.. PinWindow.Everything.Select(p => Path.Combine(store, p.ImageFile))];
            Check("closing a group destroys its pins", PinWindow.CloseGroup("Job") && PinWindow.Everything.Count == 0 && !PinWindow.GroupNames.Contains("Job"));
            Pump(50);
            PinStore.Flush();
            Check("and their files", jobFiles.All(f => !File.Exists(f)));
            Check("closing the current group moves on to the next", PinWindow.CloseGroup("Default") && PinWindow.CurrentGroup == "Ideas");
            Check("the last group cannot be closed", !PinWindow.CloseGroup("Ideas") && PinWindow.GroupNames.Count == 1);
            PinWindow.RenameGroup("Ideas", "Default");

            // ---- Restore off-screen pins ----
            var lost = PinWindow.Create(Solid(120, 80, 0x2D7FF9), 120, 80, at, 1f);
            var near = PinWindow.Create(Solid(120, 80, 0x2D7FF9), 120, 80, new PointI(at.X + 150, at.Y), 1f);
            PInvoke.SetWindowPos(lost.Handle, default, bounds.Right + 4000, bounds.Bottom + 4000, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            var nearBounds = near.WindowBounds;
            var restoreCommand = CommandLine.Parse(["restore-pins"], directory, out _)?.Command;
            int moved = PinWindow.RestoreOffScreen();
            Check("restore-pins moves an off-screen pin to the middle of the primary screen", restoreCommand is RestorePinsCommand && moved == 1
                && primary.Intersect(lost.WindowBounds) == lost.WindowBounds && near.WindowBounds == nearBounds, $"{moved} moved");
            lost.Discard();

            // ---- Zoom at a point, smooth scaling, thumbnail anchor ----
            // The point is given from the window's corner; the picture begins after the frame or shadow.
            int nearMargin = near.FrameMargin;
            near.SetZoom(2.0, new PointI(60 + nearMargin, 40 + nearMargin));
            var zoomed = near.WindowBounds;
            Check("zooming at a point keeps that point in place", Math.Abs(zoomed.X - (nearBounds.X - 60)) <= 1 && Math.Abs(zoomed.Y - (nearBounds.Y - 40)) <= 1 && zoomed.Width == 240 + nearMargin * 2,
                $"({nearBounds.X},{nearBounds.Y}) -> ({zoomed.X},{zoomed.Y}) {zoomed.Width}x{zoomed.Height}");
            near.SetZoom(1.0);
            near.SetSmoothScaling(false);
            near.SetThumbnail(true, new PointI(100, 70));
            var thumbBounds = near.WindowBounds;
            var record = near.ToRecord();
            Check("a thumbnail records where it looks and how the pin is scaled", record is { Thumbnail: true, ThumbnailAnchor: not null, SmoothScaling: false },
                record.ThumbnailAnchor is { } anchor ? $"({anchor.X},{anchor.Y})" : "none");
            string nearId = near.Id;
            PinWindow.ShutDown();
            Pump(50);
            PinStore.Restore();
            Pump(50);
            var nearAgain = PinWindow.All.FirstOrDefault(p => p.Id == nearId);
            Check("the thumbnail comes back on the same part of the image", nearAgain is { IsThumbnail: true, SmoothScaling: false } && nearAgain.WindowBounds == thumbBounds,
                nearAgain is null ? "no pin" : $"{nearAgain.WindowBounds} was {thumbBounds}");
            PinWindow.DestroyAll();
            Pump(50);

            // ---- Rich text from HTML ----
            const string html = "<div style=\"background-color:#1e1e1e;color:#d4d4d4;font-family:Consolas\"><b>bold</b> and " +
                                "<span style=\"color:#ff0000\">red</span><br><span style=\"background:#00ff00;color:#000\">marked text</span></div>";
            var rich = PinContent.FromHtml(html, "bold and red\r\nmarked text", 1f);
            Check("HTML is laid out as rich text and keeps the plain text", rich is { Kind: PinKind.Text, SourceText: "bold and red\r\nmarked text" });
            if (rich is not null)
            {
                PngWriter.Write(Path.Combine(directory, "html-pin.png"), rich.Pixels, rich.Width, rich.Height);
                Check("with its page background, text colours and highlights",
                    CountColor(rich.Pixels, 0x1E1E1E, 8) > rich.Width * rich.Height / 3 && CountColor(rich.Pixels, 0xFF0000, 60) > 5 && CountColor(rich.Pixels, 0x00FF00, 8) > 50,
                    $"{rich.Width}x{rich.Height}: page {CountColor(rich.Pixels, 0x1E1E1E, 8)}, red {CountColor(rich.Pixels, 0xFF0000, 60)}, green {CountColor(rich.Pixels, 0x00FF00, 8)}");
            }
            Check("HTML without text gives nothing", PinContent.FromHtml("<div><img src=\"x.png\"></div>", null, 1f) is null);

            // ---- Transparency ----
            var region = new RectI(at.X, at.Y, 120, 80);
            byte[] before = Screen(bounds);
            var cutOut = new byte[120 * 80 * 4];
            for (int y = 0; y < 80; y++)
            for (int x = 60; x < 120; x++)
            {
                int i = (y * 120 + x) * 4;
                (cutOut[i + 2], cutOut[i + 3]) = (255, 255);
            }
            var glass = PinWindow.Create(cutOut, 120, 80, at, 1f);
            glass.SetOpacity(1.0);
            glass.SetBackground(PinBackground.PseudoTransparent);
            Pump(150);
            byte[] with = Screen(bounds);
            var leftHalf = new RectI(region.X + 6, region.Y + 6, 48, 68);
            int redAt = ((region.Y + 40 - bounds.Top) * bounds.Width + (region.X + 90 - bounds.Left)) * 4;
            Check("a picture with transparency shows what is behind it", glass.HasAlpha && DifferingFraction(with, before, bounds, leftHalf) < 0.02
                && with[redAt + 2] == 255 && with[redAt + 1] == 0 && with[redAt] == 0, $"{DifferingFraction(with, before, bounds, leftHalf):P1} differ");
            var emptyPoint = new System.Drawing.Point(region.X + 30, region.Y + 40);
            var solidPoint = new System.Drawing.Point(region.X + 90, region.Y + 40);
            Check("pseudo-transparent: the empty part still takes the mouse", PInvoke.WindowFromPoint(emptyPoint) == glass.Handle);
            glass.SetBackground(PinBackground.Transparent);
            Pump(100);
            Check("transparent: the mouse goes through the empty part only", PInvoke.WindowFromPoint(emptyPoint) != glass.Handle && PInvoke.WindowFromPoint(solidPoint) == glass.Handle);
            glass.SetBackground(PinBackground.DarkCheckerboard);
            Pump(100);
            with = Screen(bounds);
            int emptyAt = ((emptyPoint.Y - bounds.Top) * bounds.Width + (emptyPoint.X - bounds.Left)) * 4;
            Check("the dark checkerboard is drawn behind the picture", with[emptyAt] is 0x26 or 0x3A && with[emptyAt] == with[emptyAt + 1] && with[emptyAt] == with[emptyAt + 2], $"{with[emptyAt]:X2}");
            SaveScreen(Path.Combine(directory, "pin-checkerboard.png"), bounds, out _);
            glass.SetOpacity(0.5);
            Pump(100);
            with = Screen(bounds);
            Check("opacity applies to a picture with transparency too", with[redAt + 2] is > 100 and < 255 || with[redAt + 1] > 0, $"{with[redAt + 2]},{with[redAt + 1]},{with[redAt]}");
            glass.SetOpacity(1.0);

            string glassId = glass.Id;
            PinWindow.ShutDown();
            Pump(50);
            var glassRecord = PinManifest.FromJson(File.ReadAllText(Path.Combine(store, "manifest.json"))).Pins.SingleOrDefault();
            PinStore.Restore();
            Pump(100);
            glass = PinWindow.All.FirstOrDefault(p => p.Id == glassId)!;
            Check("the alpha channel and the background mode survive a restart", glassRecord?.Background == PinBackground.DarkCheckerboard
                && glass is { HasAlpha: true, Background: PinBackground.DarkCheckerboard } && glass.RawPixels.AsSpan().SequenceEqual(cutOut));
            if (glass is null) return;
            Check("the editor and the plain formats get the picture over white", glass.Pixels[0] == 255 && glass.Pixels[1] == 255 && glass.Pixels[2] == 255 && glass.Pixels[3] == 255);

            if (testClipboard)
            {
                glass.HandleKey(default, ScanKeyC, ctrl: true, shift: false);
                Check("copying keeps the transparency for programs that read PNG",
                    PinClipboard.TryGetImage(glass.Handle, out var copied, out int cw, out int ch) && (cw, ch) == (120, 80) && copied.AsSpan().SequenceEqual(cutOut)
                    && ClipboardMatches(AlphaImage.Flatten(cutOut), 120, 80));
                var twin = PinWindow.PasteOrRestore(glass.Handle, new PointI(at.X + 200, at.Y));
                Check("pasting a pin's own copy makes a second pin", twin is not null && !ReferenceEquals(twin, glass) && twin.HasAlpha && PinWindow.All.Count == 2);
                twin?.Discard();

                // The same content twice: the second paste points at the first pin.
                ClipboardText.Set(glass.Handle, "the same text twice");
                var once = PinWindow.PasteOrRestore(glass.Handle, new PointI(at.X, at.Y + 150));
                int count = PinWindow.All.Count;
                var twice = PinWindow.PasteOrRestore(glass.Handle, new PointI(at.X, at.Y + 250));
                Check("content that is already pinned is not pinned again", once is not null && ReferenceEquals(once, twice) && PinWindow.All.Count == count);
                Pump(450);
                once?.Discard();

                // HTML on the clipboard wins over its plain text; a colour value does not become rich text.
                PinClipboard.SetHtml(glass.Handle, "<p>plain and <b style=\"color:#ff0000\">loud</b></p>", "plain and loud");
                var fromHtml = PinContent.FromClipboard(glass.Handle, 1f);
                Check("copied HTML is pinned as rich text", fromHtml is [{ SourceText: "plain and loud", Kind: PinKind.Text } only] && CountColor(only.Pixels, 0xFF0000, 60) > 5);
                PinClipboard.SetHtml(glass.Handle, "<span>#2D7FF9</span>", "#2D7FF9");
                Check("a colour value copied with HTML is still a colour card", PinContent.FromClipboard(glass.Handle, 1f) is [{ Kind: PinKind.Color }]);
            }

            // ---- Dropping pictures on a pin ----
            string dropped = Path.Combine(directory, "dropped.png");
            PngWriter.Write(dropped, Solid(50, 40, 0x8040C0), 50, 40);
            var target = PinWindow.Create(Solid(120, 80, 0x2D7FF9), 120, 80, new PointI(at.X, at.Y + 150), 1f);
            int beforeDrop = PinWindow.All.Count;
            if (testClipboard && PinDrop.TargetOf(target) is var com && com is not null)
            {
                // The files go through the clipboard's data object into our drop target, the way OLE calls it.
                PinClipboard.SetFiles(target.Handle, [dropped, Path.Combine(directory, "report-not-an-image.txt")]);
                // Programs that watch the clipboard open it right after a change; reading through
                // OLE fails while they have it.
                Pump(250);
                IDataObject* data = null;
                PInvoke.OleGetClipboard(&data).ThrowOnFailure();
                var drop = (delegate* unmanaged[Stdcall]<IDropTarget*, IDataObject*, uint, long, uint*, int>)(*(void***)com)[6];
                var enter = (delegate* unmanaged[Stdcall]<IDropTarget*, IDataObject*, uint, long, uint*, int>)(*(void***)com)[3];
                uint effect = 0;
                enter(com, data, 0, 0, &effect);
                Check("a dragged image file is accepted", effect == (uint)DROPEFFECT.DROPEFFECT_COPY, $"{effect}");
                drop(com, data, 0x0004, 0, &effect);
                Check("Shift + drop keeps the pin and opens a second one beside it", PinWindow.All.Count == beforeDrop + 1 && target.ImagePixels == (120, 80)
                    && PinWindow.All[^1].ImagePixels == (50, 40) && PinWindow.All[^1].ImageOrigin == new PointI(target.ImageOrigin.X + 24, target.ImageOrigin.Y + 24));
                PinWindow.All[^1].Discard();
                drop(com, data, 0, 0, &effect);
                data->Release();
                Check("a drop replaces the pin's picture", PinWindow.All.Count == beforeDrop && target.ImagePixels == (50, 40) && target.Kind == PinKind.Image);
            }
            else
            {
                var content = PinContent.FromFile(dropped, 1f);
                target.Drop([content!], keepOriginal: true);
                Check("a drop that keeps the pin opens a second one beside it", PinWindow.All.Count == beforeDrop + 1 && target.ImagePixels == (120, 80));
                PinWindow.All[^1].Discard();
                target.Drop([content!], keepOriginal: false);
                Check("a drop replaces the pin's picture", PinWindow.All.Count == beforeDrop && target.ImagePixels == (50, 40));
            }
            PinWindow.DestroyAll();
            Pump(50);

            // ---- Several pins at once ----
            var a = PinWindow.Create(Solid(100, 70, 0x2D7FF9), 100, 70, at, 1f);
            var b = PinWindow.Create(Solid(100, 70, 0x20A040), 100, 70, new PointI(at.X + 150, at.Y), 1f);
            var c = PinWindow.Create(Solid(100, 70, 0xC03030), 100, 70, new PointI(at.X + 300, at.Y), 1f);
            PinWindow.ToggleSelected(a);
            PinWindow.ToggleSelected(b);
            Pump(100);
            with = Screen(bounds);
            // Just outside the picture's left edge: the frame, or the shadow where it is strongest.
            var imageA = a.ImageOrigin;
            int corner = ((imageA.Y + 35 - bounds.Top) * bounds.Width + (imageA.X - 1 - bounds.Left)) * 4;
            Check("selected pins show it in their frame", a.IsSelected && b.IsSelected && !c.IsSelected
                && with[corner + 2] >= 0xD8 && Math.Abs(with[corner + 1] - 0x8A) <= 0x30 && with[corner] <= 0x48, $"{with[corner + 2]:X2}{with[corner + 1]:X2}{with[corner]:X2}");
            SaveScreen(Path.Combine(directory, "pins-selected.png"), bounds, out _);
            var (ax, bx, cx) = (a.WindowBounds.X, b.WindowBounds.X, c.WindowBounds.X);
            a.HandleKey(VIRTUAL_KEY.VK_RIGHT, 0, false, false);
            Check("an arrow key moves the whole selection", a.WindowBounds.X == ax + 1 && b.WindowBounds.X == bx + 1 && c.WindowBounds.X == cx);
            c.HandleKey(VIRTUAL_KEY.VK_RIGHT, 0, false, false);
            Check("a pin outside the selection acts alone", a.WindowBounds.X == ax + 1 && c.WindowBounds.X == cx + 1);
            a.HandleKey(default, 0x06, false, false);
            Check("an image operation applies to every selected pin", a.Pixels[0] == a.Pixels[2] && b.Pixels[0] == b.Pixels[2] && c.Pixels[0] != c.Pixels[2]);

            PinWindow.Confirm = _ => false;
            a.HandleKey(VIRTUAL_KEY.VK_ESCAPE, 0, false, false);
            Check("closing several pins asks first", PinWindow.All.Count == 3 && PinWindow.ClosedCount == 0);
            PinWindow.Confirm = _ => true;
            a.HandleKey(VIRTUAL_KEY.VK_ESCAPE, 0, false, false);
            Check("and closes the selection when confirmed", PinWindow.All.Count == 1 && PinWindow.Selected.Count == 0
                && PinWindow.ClosedCount == Math.Min(2, AppSettings.Current.MaxRecoverableClosedPins), $"{PinWindow.ClosedCount} kept closed");
            while (PinWindow.ClosedCount > 0) PinWindow.PasteOrRestore(c.Handle);
            int open = PinWindow.All.Count;
            c.HandleKey(default, ScanKeyA, ctrl: true, shift: false);
            Check("Ctrl+A selects every pin shown", open >= 1 && PinWindow.Selected.Count == open, $"{PinWindow.Selected.Count} of {open}");
            c.HandleKey(VIRTUAL_KEY.VK_ESCAPE, 0, false, shift: true);
            Pump(50);
            Check("Shift+Esc destroys the selection", PinWindow.Everything.Count == 0 && PinWindow.ClosedCount == 0);

            // ---- Resizing by an edge, with the real mouse messages ----
            var sized = PinWindow.Create(Solid(200, 100, 0x2D7FF9), 200, 100, at, 1f);
            Pump(50);
            var start = sized.WindowBounds;
            PInvoke.GetCursorPos(out var pointer);
            var grab = new System.Drawing.Point(start.Right - 2, start.Y + start.Height / 2);
            PInvoke.SetCursorPos(grab.X, grab.Y);
            PInvoke.GetCursorPos(out var placed);
            if (placed == grab)
            {
                PInvoke.SendMessage(sized.Handle, PInvoke.WM_LBUTTONDOWN, 1, ((start.Height / 2) << 16) | (start.Width - 2));
                PInvoke.SetCursorPos(grab.X + 100, grab.Y);
                PInvoke.SendMessage(sized.Handle, PInvoke.WM_MOUSEMOVE, 1, 0);
                PInvoke.SendMessage(sized.Handle, PInvoke.WM_LBUTTONUP, 0, 0);
                var end = sized.WindowBounds;
                Check("dragging the right edge enlarges the pin and keeps its shape and its left edge", sized.Zoom == 1.5 && end.X == start.X && end.Y == start.Y
                    && end.Width == 300 + sized.FrameMargin * 2 && end.Height == 150 + sized.FrameMargin * 2, $"zoom {sized.Zoom}, {end.Width}x{end.Height}");

                // A drag inside the picture moves the pin instead.
                PInvoke.SetCursorPos(end.X + 100, end.Y + 60);
                PInvoke.SendMessage(sized.Handle, PInvoke.WM_LBUTTONDOWN, 1, (60 << 16) | 100);
                PInvoke.SetCursorPos(end.X + 130, end.Y + 80);
                PInvoke.SendMessage(sized.Handle, PInvoke.WM_MOUSEMOVE, 1, 0);
                PInvoke.SendMessage(sized.Handle, PInvoke.WM_LBUTTONUP, 0, 0);
                Check("dragging inside moves the pin", sized.WindowBounds == new RectI(end.X + 30, end.Y + 20, end.Width, end.Height), $"{sized.WindowBounds}");
                PInvoke.SetCursorPos(pointer.X, pointer.Y);
            }
            else
            {
                report("pins: (edge resizing not exercised: the pointer could not be moved)", true, "");
            }
            PinWindow.DestroyAll();
            Pump(50);

            RunPinExtras(directory, store, bounds, primary, at, testClipboard, (name, ok, detail) => Check(name, ok, detail));
        }
        finally
        {
            PinWindow.DestroyAll();
            Pump(50);
            PinStore.Flush();
            PinStore.Directory = null;
            PinWindow.Confirm = null;
            NameDialog.Shown = null;
            PinHint.Enabled = true;
        }
    }

    // Shadow, capture position, what the clipboard may become, the rest of the groups, animated
    // images, Solo, printing, one virtual desktop, pasting converted content, dropped text and
    // the file entries of the pin's menu (spec 03 §3.2, §3.3, §3.5, §3.6, §3.8, §3.9).
    private static void RunPinExtras(string directory, string store, RectI bounds, RectI primary, PointI at, bool testClipboard, Action<string, bool, string> report)
    {
        void Check(string name, bool ok, string detail = "") => report(name, ok, detail);
        static Settings With(string key, bool value) => AppSettings.Current.With(new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { [key] = value });
        static bool Visible(PinWindow pin) => PInvoke.IsWindowVisible(pin.Handle);
        static bool Tool(PinWindow pin) => (PInvoke.GetWindowLong(pin.Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) != 0;
        var settings = AppSettings.Current;
        string gif = Path.Combine(directory, "animated.gif");
        string note = Path.Combine(directory, "report-not-an-image.txt"), picture = Path.Combine(directory, "dropped.png");
        File.WriteAllBytes(gif, TwoFrameGif());
        File.WriteAllText(note, "not an image");
        try
        {
            // ---- Shadow ----
            // On white, so that what the shadow adds can be told from what was behind it.
            var paper = PinWindow.Create(Solid(360, 240, 0xFFFFFF), 360, 240, at, 1f);
            paper.SetShadow(false);
            var lit = PinWindow.Create(Solid(100, 70, 0x20A040), 100, 70, new PointI(at.X + 120, at.Y + 80), 1f);
            int margin = lit.FrameMargin;
            Check("a new pin has a shadow, and the picture is where it was put", lit.Shadow && margin == 8 && lit.ImageOrigin == new PointI(at.X + 120, at.Y + 80)
                && lit.WindowBounds == new RectI(at.X + 120 - margin, at.Y + 80 - margin, 100 + margin * 2, 70 + margin * 2), $"margin {margin}, {lit.WindowBounds}");
            Pump(150);
            byte[] seen = Screen(bounds);
            int Offset(int x, int y) => ((y - bounds.Top) * bounds.Width + (x - bounds.Left)) * 4;
            int beside = Offset(at.X + 119, at.Y + 115), beyond = Offset(at.X + 120 - margin - 2, at.Y + 115), inside = Offset(at.X + 170, at.Y + 115);
            Check("the shadow is strongest at the picture and gone at the window's edge",
                seen[beside + 2] < 215 && seen[beyond] == 255 && seen[beyond + 1] == 255 && seen[beyond + 2] == 255
                && seen[inside] == 0x40 && seen[inside + 1] == 0xA0 && seen[inside + 2] == 0x20,
                $"beside {seen[beside + 2]:X2}{seen[beside + 1]:X2}{seen[beside]:X2}, beyond {seen[beyond + 2]:X2}{seen[beyond + 1]:X2}{seen[beyond]:X2}, inside {seen[inside + 2]:X2}{seen[inside + 1]:X2}{seen[inside]:X2}");
            SaveScreen(Path.Combine(directory, "pin-shadow.png"), bounds, out _);
            lit.SetShadow(false);
            Pump(150);
            seen = Screen(bounds);
            int far = Offset(at.X + 120 - 4, at.Y + 115);
            Check("without the shadow the pin has its thin frame again, around the same picture", !lit.Shadow && lit.FrameMargin == 2 && lit.ImageOrigin == new PointI(at.X + 120, at.Y + 80)
                && seen[far] == 255 && seen[far + 2] == 255 && seen[beside + 2] != 255 && !lit.ToRecord().Shadow,
                $"beside {seen[beside + 2]:X2}{seen[beside + 1]:X2}{seen[beside]:X2}");
            lit.SetShadow(true);
            lit.SetZoom(2.0);
            Check("a pin with a shadow is scaled like any other", lit.WindowBounds.Width == 200 + margin * 2 && lit.WindowBounds.Height == 140 + margin * 2 && lit.ToRecord().Shadow);
            AppSettings.Replace(With("pinShadow", false));
            var plainPin = PinWindow.Create(Solid(40, 40, 0xC03030), 40, 40, new PointI(at.X + 10, at.Y + 10), 1f);
            Check("with the setting off a new pin has none", !plainPin.Shadow && plainPin.FrameMargin == 2 && lit.Shadow);
            AppSettings.Replace(settings);
            PinWindow.DestroyAll();
            Pump(50);

            // ---- Where a captured pin appears ----
            var captured = PinWindow.CreateFromCapture(Solid(80, 60, 0x2D7FF9), 80, 60, new PointI(primary.X + 40, primary.Y + 50), 1f);
            AppSettings.Replace(With("pinUseCapturePosition", false));
            var centred = PinWindow.CreateFromCapture(Solid(80, 60, 0x2D7FF9), 80, 60, new PointI(primary.X + 40, primary.Y + 50), 1f);
            PInvoke.GetCursorPos(out var mouse);
            var screens = Monitors.Enumerate();
            var screen = screens.FirstOrDefault(m => m.Bounds.Contains(new PointI(mouse.X, mouse.Y)), screens[0]);
            Check("a captured pin appears where it was captured, or in the middle of the screen when that is turned off",
                captured.ImageOrigin == new PointI(primary.X + 40, primary.Y + 50) && centred.ImageOrigin == PinPlacement.Centered(screen.Bounds, 80, 60),
                $"({centred.ImageOrigin.X},{centred.ImageOrigin.Y})");
            AppSettings.Replace(settings);
            PinWindow.DestroyAll();
            Pump(50);

            // ---- Animated images ----
            var moving = PinContent.FromFile(gif, 1f);
            Check("an animated GIF is read with all its frames and their times",
                moving is { Animation: { Frames.Length: 2, Width: 40, Height: 30, HasAlpha: false } animation, Width: 40, Height: 30 } && animation.Delays.SequenceEqual([50, 100])
                && animation.Frames[0][2] == 0xFF && animation.Frames[0][1] == 0x00
                && animation.Frames[1][(8 * 40 + 15) * 4 + 1] == 0xFF && animation.Frames[1][1] == 0x00 && animation.Frames[1][2] == 0xFF,
                moving?.Animation is { } read ? $"{read.Frames.Length} frames, {string.Join("/", read.Delays)} ms" : "not animated");
            Check("a still image is not an animation", PinAnimation.Load(picture) is null && PinAnimation.Load(new byte[] { 1, 2, 3 }) is null);
            if (moving?.Animation is not null)
            {
                var film = PinWindow.Create(moving.Pixels, moving.Width, moving.Height, at, 1f, animation: moving.Animation);
                var frames = new HashSet<int>();
                for (int i = 0; i < 40 && frames.Count < 2; i++)
                {
                    Pump(25);
                    frames.Add(film.FrameIndex);
                }
                Check("the pin plays the animation", film.IsAnimated && frames.Count == 2);
                PinWindow.SetAllVisible(false);
                Pump(300);
                int stopped = film.FrameIndex;
                Pump(500);
                Check("a pin that is out of sight does not go on playing", film.FrameIndex == stopped);
                PinWindow.SetAllVisible(true);
                PinStore.Flush();
                string filmGif = Path.Combine(store, film.Id + ".gif"), filmPng = Path.Combine(store, film.ImageFile);
                var filmRecord = film.ToRecord();
                Check("the animated file is kept beside the pin's picture and named in the manifest",
                    File.Exists(filmGif) && File.ReadAllBytes(filmGif).AsSpan().SequenceEqual(File.ReadAllBytes(gif)) && File.Exists(filmPng)
                    && filmRecord is { AnimationFile: not null, BaseWidth: 40, BaseHeight: 30, QuarterTurns: 0 } && filmRecord.AnimationFile == film.Id + ".gif");

                film.HandleKey(default, 0x02, false, false);
                var turned = film.ToRecord();
                Check("turning an animated pin turns every frame and is recorded, the file stays as it is",
                    film.IsAnimated && film.ImagePixels == (30, 40) && turned is { QuarterTurns: 1, FlippedHorizontally: false, BaseWidth: 40, BaseHeight: 30 },
                    $"{film.ImagePixels}, turns {turned.QuarterTurns}");
                string filmId = film.Id;
                PinWindow.ShutDown();
                Pump(50);
                PinStore.Restore();
                Pump(50);
                var again = PinWindow.All.FirstOrDefault(p => p.Id == filmId);
                frames.Clear();
                for (int i = 0; i < 40 && frames.Count < 2 && again is not null; i++)
                {
                    Pump(25);
                    frames.Add(again.FrameIndex);
                }
                Check("after a restart the pin plays again, turned as it was", again is { IsAnimated: true } && again.ImagePixels == (30, 40) && frames.Count == 2
                    && again.ToRecord() is { QuarterTurns: 1, BaseWidth: 40, AnimationFile: not null }, again is null ? "no pin" : $"{again.ImagePixels}, animated {again.IsAnimated}");
                if (again is not null)
                {
                    again.HandleKey(default, 0x06, false, false);
                    Pump(50);
                    PinStore.Flush();
                    Check("changing the colours makes it a still picture and removes the animated file",
                        !again.IsAnimated && again.ToRecord().AnimationFile is null && !File.Exists(filmGif) && again.ImagePixels == (30, 40) && again.ToRecord().QuarterTurns == 0);
                }
                var other = PinWindow.Create(moving.Pixels, moving.Width, moving.Height, new PointI(at.X + 100, at.Y), 1f, animation: moving.Animation);
                PinStore.Flush();
                string otherGif = Path.Combine(store, other.Id + ".gif"), otherPng = Path.Combine(store, other.ImageFile);
                bool written = File.Exists(otherGif);
                other.Discard();
                Pump(50);
                PinStore.Flush();
                Check("destroying an animated pin deletes both of its files", written && !File.Exists(otherGif) && !File.Exists(otherPng));
            }
            PinWindow.DestroyAll();
            Pump(50);

            // ---- Solo ----
            var one = PinWindow.Create(Solid(60, 40, 0x2D7FF9), 60, 40, at, 1f);
            var two = PinWindow.Create(Solid(60, 40, 0x20A040), 60, 40, new PointI(at.X + 100, at.Y), 1f);
            var three = PinWindow.Create(Solid(60, 40, 0xC03030), 60, 40, new PointI(at.X + 200, at.Y), 1f);
            PinWindow.Solo([one]);
            Check("Solo shows one pin and puts the others aside without closing them", PinWindow.SoloActive && Visible(one) && !Visible(two) && !Visible(three)
                && PinWindow.All.Count == 3 && PinWindow.ClosedCount == 0);
            var four = PinWindow.Create(Solid(60, 40, 0x808080), 60, 40, new PointI(at.X + 300, at.Y), 1f);
            Check("a pin made meanwhile is shown too", Visible(four) && four.IsSolo);
            PinWindow.EndSolo();
            Check("ending Solo shows the whole group again", !PinWindow.SoloActive && Visible(one) && Visible(two) && Visible(three) && Visible(four));
            PinWindow.ToggleSelected(two);
            PinWindow.ToggleSelected(three);
            PinWindow.Solo(PinWindow.Selected.ToArray());
            Check("Solo works on a selection", Visible(two) && Visible(three) && !Visible(one) && !Visible(four) && PinWindow.Selected.Count == 2);
            PinWindow.ClearSelection();
            two.Discard();
            three.Discard();
            Pump(50);
            Check("when the last pin shown alone goes, the others come back", !PinWindow.SoloActive && Visible(one) && Visible(four));
            PinWindow.Solo([four]);
            PinWindow.SetAllVisible(false);
            PinWindow.SetAllVisible(true);
            Check("show all ends Solo", !PinWindow.SoloActive && Visible(one) && Visible(four));
            PinWindow.Solo([four]);
            PinWindow.CreateGroup("Aside");
            PinWindow.SwitchGroup(PinManifest.DefaultGroup, flash: false);
            Check("so does switching groups", !PinWindow.SoloActive && Visible(one) && Visible(four));

            // ---- The previous group, the order of groups, the group manager ----
            PinWindow.CreateGroup("Third");
            PinWindow.SwitchGroup("Aside", flash: false);
            var back = CommandLine.Parse(["group", "previous"], directory, out _)?.Command as GroupCommand;
            Check("group previous goes back to the group shown before", back is { Action: GroupAction.Previous } && PinWindow.Run(back) && PinWindow.CurrentGroup == "Third"
                && PinWindow.Run(back) && PinWindow.CurrentGroup == "Aside", PinWindow.CurrentGroup);
            PinWindow.RenameGroup("Third", "Last");
            Check("the previous group is followed through a rename and forgotten when it is closed", PinWindow.PreviousGroup == "Last" && PinWindow.CloseGroup("Last") && PinWindow.PreviousGroup is null
                && !PinWindow.SwitchToPreviousGroup() && PinWindow.CurrentGroup == "Aside");
            PinWindow.CreateGroup("Third", switchTo: false);
            Check("a group can be moved in the list", PinWindow.MoveGroup("Third", 0) && PinWindow.GroupNames.SequenceEqual(["Third", "Default", "Aside"])
                && !PinWindow.MoveGroup("Nowhere", 0) && PinWindow.CurrentGroup == "Aside");
            Check("and the switch hotkey follows the new order", PinWindow.SwitchToNextGroup() && PinWindow.CurrentGroup == "Third" && PinWindow.SwitchToNextGroup() && PinWindow.CurrentGroup == "Default");

            var manager = CommandLine.Parse(["group", "manager"], directory, out _)?.Command is GroupCommand { Action: GroupAction.Manager } open && PinWindow.Run(open)
                ? GroupManagerWindow.Current
                : null;
            Check("the group manager lists the groups in order with the current one selected", manager is not null && manager.Names.SequenceEqual(["Third", "Default", "Aside"])
                && manager.Selected == "Default" && ReferenceEquals(GroupManagerWindow.Open(), manager));
            if (manager is not null)
            {
                Pump(100);
                SaveWindow(Path.Combine(directory, "group-manager.png"), manager.Handle);
                manager.Select("Third");
                manager.Press(GroupManagerWindow.IdDown);
                manager.Press(GroupManagerWindow.IdDown);
                manager.Press(GroupManagerWindow.IdDown);
                Check("its buttons move a group down the list, no further than the end", PinWindow.GroupNames.SequenceEqual(["Default", "Aside", "Third"]) && manager.Selected == "Third");
                manager.Press(GroupManagerWindow.IdUp);
                manager.Press(GroupManagerWindow.IdSwitch);
                Check("and up, and switch to it", PinWindow.GroupNames.SequenceEqual(["Default", "Third", "Aside"]) && PinWindow.CurrentGroup == "Third" && !Visible(one));
                NameDialog.Shown = (dialog, edit) =>
                {
                    PInvoke.SetWindowText(edit, "Middle");
                    PInvoke.PostMessage(dialog, PInvoke.WM_COMMAND, 1, 0);
                };
                manager.Press(GroupManagerWindow.IdRename);
                Check("a group is renamed in place", PinWindow.GroupNames.SequenceEqual(["Default", "Middle", "Aside"]) && PinWindow.CurrentGroup == "Middle" && manager.Selected == "Middle");
                NameDialog.Shown = (dialog, edit) =>
                {
                    PInvoke.SetWindowText(edit, "Fresh");
                    PInvoke.PostMessage(dialog, PInvoke.WM_COMMAND, 1, 0);
                };
                manager.Press(GroupManagerWindow.IdNew);
                NameDialog.Shown = null;
                Check("a new group is added without leaving the current one", PinWindow.GroupNames.SequenceEqual(["Default", "Middle", "Aside", "Fresh"]) && PinWindow.CurrentGroup == "Middle"
                    && manager.Selected == "Fresh");
                manager.Press(GroupManagerWindow.IdClose);
                manager.Select("Aside");
                manager.Press(GroupManagerWindow.IdClose);
                Check("groups are closed from the list", PinWindow.GroupNames.SequenceEqual(["Default", "Middle"]) && manager.Names.SequenceEqual(["Default", "Middle"]));

                // The order is the order of the manifest's list and survives a restart.
                PinWindow.MoveGroup("Middle", 0);
                PinWindow.ShutDown();
                Pump(50);
                var onDisk = PinManifest.FromJson(File.ReadAllText(Path.Combine(store, "manifest.json")));
                PinStore.Restore();
                Pump(50);
                Check("the order of the groups is written to the manifest and read back", onDisk.Groups.SequenceEqual(["Middle", "Default"]) && PinWindow.GroupNames.SequenceEqual(["Middle", "Default"])
                    && PinWindow.CurrentGroup == "Middle");
                PInvoke.SendMessage(manager.Handle, PInvoke.WM_CLOSE, default, default);
                Pump(50);
                Check("closing the manager leaves the groups as they are", GroupManagerWindow.Current is null && PinWindow.GroupNames.Count == 2);
            }
            else
            {
                PinWindow.CloseGroup("Third");
                PinWindow.RenameGroup("Aside", "Middle");
                PinWindow.SwitchGroup("Middle", flash: false);
                PinWindow.MoveGroup("Middle", 0);
            }

            // The tray menu: each group has entries of its own.
            var tray = PInvoke.CreatePopupMenu();
            PinTrayMenu.Append(tray, null);
            bool switched = PinTrayMenu.Handle(PinTrayMenu.GroupEntry(1, PinTrayMenu.GroupSwitch)) && PinWindow.CurrentGroup == PinManifest.DefaultGroup;
            NameDialog.Shown = (dialog, edit) =>
            {
                PInvoke.SetWindowText(edit, "Other");
                PInvoke.PostMessage(dialog, PInvoke.WM_COMMAND, 1, 0);
            };
            bool renamed = PinTrayMenu.Handle(PinTrayMenu.GroupEntry(0, PinTrayMenu.GroupRename)) && PinWindow.GroupNames.SequenceEqual(["Other", "Default"]);
            NameDialog.Shown = null;
            PInvoke.DestroyMenu(tray);
            // The menu is built anew every time it is opened.
            tray = PInvoke.CreatePopupMenu();
            PinTrayMenu.Append(tray, null);
            bool closedGroup = PinTrayMenu.Handle(PinTrayMenu.GroupEntry(0, PinTrayMenu.GroupClose)) && PinWindow.GroupNames.SequenceEqual([PinManifest.DefaultGroup]);
            PInvoke.DestroyMenu(tray);
            Check("the tray menu switches to, renames and closes a group that is not the current one", switched && renamed && closedGroup, $"{switched} {renamed} {closedGroup}");
            PinWindow.DestroyAll();
            Pump(50);

            // ---- Click-through off for every pin ----
            var ghost = PinWindow.Create(Solid(60, 40, 0x2D7FF9), 60, 40, at, 1f);
            ghost.SetClickThrough(true);
            Check("click-through is turned off for all pins at once", PinWindow.AnyClickThrough && PinWindow.ClickThroughOffAll() && !PinWindow.AnyClickThrough && !ghost.ToRecord().ClickThrough
                && !PinWindow.ClickThroughOffAll());

            // ---- Replace by file, view in folder ----
            PinWindow.AskImageFile = _ => picture;
            ghost.ReplaceByFile();
            bool replaced = ghost.ImagePixels == (50, 40);
            PinWindow.AskImageFile = _ => note;
            ghost.ReplaceByFile();
            PinWindow.AskImageFile = _ => null;
            ghost.ReplaceByFile();
            Check("replace by file takes an image file and leaves the pin alone otherwise", replaced && ghost.ImagePixels == (50, 40) && ghost.Kind == PinKind.Image);
            PinWindow.AskImageFile = _ => gif;
            ghost.ReplaceByFile();
            Check("an animated file put into a pin plays there", ghost.IsAnimated && ghost.ImagePixels == (40, 30));
            PinWindow.AskImageFile = null;
            bool wasSilent = Dialogs.Silent;
            Dialogs.Silent = true;
            Dialogs.Shown.Clear();
            ghost.ViewInFolder();
            Check("view in folder shows the pin's image file", Dialogs.Shown is [var shown] && shown == "reveal " + Path.Combine(store, ghost.ImageFile) && File.Exists(Path.Combine(store, ghost.ImageFile)),
                string.Join(" | ", Dialogs.Shown));
            Dialogs.Shown.Clear();
            Dialogs.Silent = wasSilent;

            // ---- Printing: never a printer, a page in memory ----
            int asked = 0;
            PinPrinter.ChoosePrinter = _ =>
            {
                asked++;
                return default;
            };
            ghost.HandleKey(default, 0x19, ctrl: true, shift: false);
            Check("Ctrl+P asks for a printer and prints nothing when that is cancelled", asked == 1);
            using (var page = Frame.Create(new RectI(0, 0, 800, 600)))
            {
                new Span<byte>(page.Pixels, 800 * 600 * 4).Fill(255);
                var area = PinPrinter.Draw(page.DC, 800, 600, 192, 192, Solid(100, 50, 0x2D7FF9), 100, 50, 1f);
                PInvoke.GdiFlush();
                byte* p = page.Pixels;
                static int In(int x, int y) => (y * 800 + x) * 4;
                Check("a printed pin keeps its size on paper and sits in the middle of the page", area == new RectI(300, 250, 200, 100)
                    && p[In(400, 300)] == 0xF9 && p[In(400, 300) + 1] == 0x7F && p[In(400, 300) + 2] == 0x2D && p[In(290, 300)] == 255 && p[In(400, 360) + 1] == 255,
                    $"{area}, {p[In(400, 300) + 2]:X2}{p[In(400, 300) + 1]:X2}{p[In(400, 300)]:X2}");
                var small = PinPrinter.Draw(page.DC, 150, 600, 192, 192, Solid(100, 50, 0x2D7FF9), 100, 50, 1f);
                Check("and is made smaller, in proportion, for a page it does not fit", small == new RectI(0, 262, 150, 75), $"{small}");
            }

            // ---- One virtual desktop ----
            var roaming = PinWindow.Create(Solid(60, 40, 0x20A040), 60, 40, new PointI(at.X + 100, at.Y), 1f);
            Check("a pin shows on every virtual desktop unless told otherwise", !roaming.OneDesktop && Tool(roaming) && roaming.ToRecord().Desktop is null
                && VirtualDesktops.DesktopOf(roaming.Handle) is null);
            roaming.SetOneDesktop(true);
            Guid? home = null;
            for (int i = 0; i < 40 && home is null; i++)
            {
                Pump(50);
                home = VirtualDesktops.DesktopOf(roaming.Handle);
            }
            if (home is null) Check("(one virtual desktop not exercised: the system does not say which desktop a window is on)", true, VirtualDesktops.LastAnswer);
            else
            {
                Check("fixed to one desktop, the system keeps it on the desktop in view", roaming.OneDesktop && !Tool(roaming) && VirtualDesktops.IsOnCurrent(roaming.Handle) == true
                    && roaming.ToRecord().Desktop == home, $"{home}");
                string roamingId = roaming.Id;
                PinWindow.ShutDown();
                Pump(50);
                var inFile = PinManifest.FromJson(File.ReadAllText(Path.Combine(store, "manifest.json"))).Pins.FirstOrDefault(r => r.Id == roamingId);
                PinStore.Restore();
                Pump(900);
                var returned = PinWindow.All.FirstOrDefault(r => r.Id == roamingId);
                Check("the desktop is in the manifest and the pin is on it again after a restart", inFile?.Desktop == home && returned is { OneDesktop: true } && !Tool(returned)
                    && VirtualDesktops.DesktopOf(returned.Handle) == home && returned.ToRecord().Desktop == home, $"{inFile?.Desktop}");
                returned?.SetOneDesktop(false);
                Check("and can be put on all desktops again", returned is { OneDesktop: false } && Tool(returned) && returned.ToRecord().Desktop is null);
                AppSettings.Replace(With("pinOnAllSpaces", false));
                var settled = PinWindow.Create(Solid(40, 40, 0xC03030), 40, 40, new PointI(at.X + 200, at.Y), 1f);
                Check("with the setting off a new pin is fixed to the desktop it is made on", settled.OneDesktop && !Tool(settled));
                AppSettings.Replace(settings);
            }
            PinWindow.DestroyAll();
            Pump(50);

            if (testClipboard)
            {
                // ---- What the paste key may pin ----
                var owner = PinWindow.Create(Solid(60, 40, 0x2D7FF9), 60, 40, at, 1f);
                ClipboardText.Set(owner.Handle, "some copied words");
                AppSettings.Replace(With("textToImage", false));
                bool noText = PinContent.FromClipboard(owner.Handle, 1f).Count == 0;
                PinClipboard.SetHtml(owner.Handle, "<b>loud</b>", "loud");
                bool noHtml = PinContent.FromClipboard(owner.Handle, 1f).Count == 0;
                ClipboardText.Set(owner.Handle, "#20A040");
                bool card = PinContent.FromClipboard(owner.Handle, 1f) is [{ Kind: PinKind.Color }];
                AppSettings.Replace(settings);
                bool cardStill = PinContent.FromClipboard(owner.Handle, 1f) is [{ Kind: PinKind.Color }];
                Check("with text-to-image off copied text is not pinned, a colour value still is", noText && noHtml && card && cardStill, $"{noText} {noHtml} {card} {cardStill}");

                PinClipboard.SetFiles(owner.Handle, [note, picture]);
                var defaults = PinContent.FromClipboard(owner.Handle, 1f);
                AppSettings.Replace(With("neverPinFilePaths", false));
                var withPaths = PinContent.FromClipboard(owner.Handle, 1f);
                AppSettings.Replace(With("textToImage", false));
                var noTextAtAll = PinContent.FromClipboard(owner.Handle, 1f);
                Check("copied files: images are pinned; the path of another file only when paths may be pinned",
                    defaults is [{ Kind: PinKind.Image, Width: 50 }] && withPaths is [{ Kind: PinKind.Text } path, { Kind: PinKind.Image }] && path.SourceText == note
                    && noTextAtAll is [{ Kind: PinKind.Image }], $"{defaults.Count} / {withPaths.Count} / {noTextAtAll.Count}");

                AppSettings.Replace(settings);
                AppSettings.Replace(With("neverPinFilePaths", false));
                PinClipboard.SetFiles(owner.Handle, [picture]);
                int beforePaste = PinWindow.All.Count;
                var asImage = PinWindow.PasteOrRestore(owner.Handle, new PointI(at.X + 100, at.Y));
                var asPath = PinWindow.PasteOrRestore(owner.Handle, new PointI(at.X + 100, at.Y + 100));
                var third = PinWindow.PasteOrRestore(owner.Handle, new PointI(at.X + 100, at.Y + 200));
                Check("an image file pasted a second time is pinned as its path, a third time as nothing new",
                    asImage is { Kind: PinKind.Image } && asPath is { Kind: PinKind.Text, SourceText: not null } && asPath.SourceText == picture && PinWindow.All.Count == beforePaste + 2
                    && (ReferenceEquals(third, asImage) || ReferenceEquals(third, asPath)), $"{PinWindow.All.Count - beforePaste} pins");
                AppSettings.Replace(settings);
                Pump(450);
                asPath?.Discard();
                PinClipboard.SetFiles(owner.Handle, [picture]);
                Check("with paths not pinned the second paste only points at the pin", ReferenceEquals(PinWindow.PasteOrRestore(owner.Handle), asImage) && PinWindow.All.Count == beforePaste + 1);
                Pump(450);
                asImage?.Discard();

                PinClipboard.SetFiles(owner.Handle, [gif]);
                var pastedFilm = PinWindow.PasteOrRestore(owner.Handle, new PointI(at.X + 200, at.Y));
                Check("a copied animated image file is pinned playing", pastedFilm is { IsAnimated: true } && pastedFilm.ImagePixels == (40, 30));
                pastedFilm?.Discard();

                // ---- Text dropped on a pin ----
                if (PinDrop.TargetOf(owner) is var com && com is not null)
                {
                    var drop = (delegate* unmanaged[Stdcall]<IDropTarget*, IDataObject*, uint, long, uint*, int>)(*(void***)com)[6];
                    var enter = (delegate* unmanaged[Stdcall]<IDropTarget*, IDataObject*, uint, long, uint*, int>)(*(void***)com)[3];
                    PinClipboard.SetHtml(owner.Handle, "<p>dropped <b style=\"color:#ff0000\">words</b></p>", "dropped words");
                    Pump(250);
                    IDataObject* data = null;
                    PInvoke.OleGetClipboard(&data).ThrowOnFailure();
                    uint effect = 0;
                    AppSettings.Replace(With("textToImage", false));
                    enter(com, data, 0, 0, &effect);
                    bool refused = effect == (uint)DROPEFFECT.DROPEFFECT_NONE;
                    AppSettings.Replace(settings);
                    enter(com, data, 0, 0, &effect);
                    bool accepted = effect == (uint)DROPEFFECT.DROPEFFECT_COPY;
                    drop(com, data, 0, 0, &effect);
                    data->Release();
                    Check("dropped text replaces the pin's content with a picture of it, formatted as it was copied",
                        refused && accepted && owner is { Kind: PinKind.Text, SourceText: "dropped words" } && CountColor(owner.Pixels, 0xFF0000, 60) > 5, $"{refused} {accepted} {owner.Kind}");
                }

                // ---- Pasting in another form ----
                ClipboardText.Set(owner.Handle, "words to paste as a picture");
                bool pictured = PasteConverted.TextToImage(owner.Handle) && PinClipboard.TryGetImage(owner.Handle, out _, out int pw, out int ph) && pw > 20 && ph > 8;
                Check("the clipboard's text is replaced by a picture of it", pictured);
                PinClipboard.SetHtml(owner.Handle, "<p>plain and <b>loud</b></p>", "plain and loud");
                bool plain = PasteConverted.ToPlainText(owner.Handle) && PinClipboard.TryGetHtml(owner.Handle) is null && ClipboardText.TryGet(owner.Handle) == "plain and loud";
                Check("formatted text on the clipboard is replaced by its plain text", plain);
                PinClipboard.SetImage(owner.Handle, Solid(8, 8, 0x2D7FF9), 8, 8, false);
                Check("nothing is converted when there is no text", !PasteConverted.ToPlainText(owner.Handle) && PasteConverted.TextToImage(owner.Handle));
                Check("the paste commands are read from the command line", CommandLine.Parse(["paste-as-image"], directory, out _)?.Command is PasteConvertedCommand { AsImage: true }
                    && CommandLine.Parse(["paste-as-text"], directory, out _)?.Command is PasteConvertedCommand { AsImage: false });

                // The keys are only ever sent into a window of this test's own.
                var field = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, "EDIT", "",
                    WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_BORDER, at.X, at.Y + 300, 260, 28, default, default,
                    (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value, null);
                try
                {
                    PInvoke.SetForegroundWindow(field);
                    PInvoke.SetFocus(field);
                    Pump(150);
                    PinClipboard.SetHtml(owner.Handle, "<p>typed <i>for me</i></p>", "typed for me");
                    bool idle = !new[] { VIRTUAL_KEY.VK_SHIFT, VIRTUAL_KEY.VK_CONTROL, VIRTUAL_KEY.VK_MENU, VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_RWIN }
                        .Any(key => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0);
                    if (PInvoke.GetForegroundWindow() == field && PInvoke.GetFocus() == field && idle)
                    {
                        bool sent = PasteConverted.Run(asImage: false, owner.Handle, onlyInto: field);
                        string got = "";
                        char* buffer = stackalloc char[64];
                        for (int i = 0; i < 20 && got.Length == 0; i++)
                        {
                            Pump(50);
                            got = new string(buffer, 0, Math.Max(0, PInvoke.GetWindowText(field, buffer, 64)));
                        }
                        Check("paste as plain text converts the clipboard and pastes it into the window in front", sent && got == "typed for me", got);
                    }
                    else Check("(pasting into the window in front not exercised: the test's window did not get the keyboard)", true);
                }
                finally
                {
                    PInvoke.DestroyWindow(field);
                }
            }
        }
        finally
        {
            AppSettings.Replace(settings);
            PinWindow.AskImageFile = null;
            PinPrinter.ChoosePrinter = null;
            NameDialog.Shown = null;
            if (GroupManagerWindow.Current is { } left) PInvoke.SendMessage(left.Handle, PInvoke.WM_CLOSE, default, default);
        }
    }

    // A small animated GIF, written by hand: 40×30, all red for 50 ms, then a yellow 20×10 piece
    // at (10,5) over it whose time is too short to be meant (it is shown for 100 ms).
    private static byte[] TwoFrameGif()
    {
        var file = new List<byte>();
        void Word(int value)
        {
            file.Add((byte)value);
            file.Add((byte)(value >> 8));
        }
        void Image(int left, int top, int width, int height, byte colour, int delay)
        {
            file.AddRange([0x21, 0xF9, 0x04, 0x04]);
            Word(delay);
            file.AddRange([0x00, 0x00, 0x2C]);
            Word(left);
            Word(top);
            Word(width);
            Word(height);
            file.AddRange([0x00, 0x07]);
            // Codes of eight bits, with the table cleared often enough that they never grow:
            // every pixel is then one byte and nothing is compressed.
            var codes = new List<byte>();
            for (int i = 0; i < width * height; i++)
            {
                if (i % 100 == 0) codes.Add(0x80);
                codes.Add(colour);
            }
            codes.Add(0x81);
            for (int i = 0; i < codes.Count; i += 255)
            {
                int length = Math.Min(255, codes.Count - i);
                file.Add((byte)length);
                file.AddRange(codes.GetRange(i, length));
            }
            file.Add(0x00);
        }

        file.AddRange("GIF89a"u8.ToArray());
        Word(40);
        Word(30);
        file.AddRange([0xF6, 0x00, 0x00]);
        var palette = new byte[128 * 3];
        (palette[3], palette[4], palette[5]) = (0xFF, 0x00, 0x00);
        (palette[6], palette[7], palette[8]) = (0xFF, 0xFF, 0x00);
        file.AddRange(palette);
        file.AddRange([0x21, 0xFF, 0x0B]);
        file.AddRange("NETSCAPE2.0"u8.ToArray());
        file.AddRange([0x03, 0x01, 0x00, 0x00, 0x00]);
        Image(0, 0, 40, 30, 1, 5);
        Image(10, 5, 20, 10, 2, 1);
        file.Add(0x3B);
        return [.. file];
    }

    private static byte[] Solid(int width, int height, uint rgb)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = ((byte)rgb, (byte)(rgb >> 8), (byte)(rgb >> 16), 255);
        return pixels;
    }

    private static byte[] Screen(RectI bounds)
    {
        using var frame = ScreenGrabber.Grab(bounds);
        return frame.CopyOpaque(bounds);
    }

    // How many pixels are within a tolerance of a colour, per channel.
    private static int CountColor(byte[] bgra, uint rgb, int tolerance)
    {
        int b = (int)(rgb & 0xFF), g = (int)((rgb >> 8) & 0xFF), r = (int)(rgb >> 16);
        int count = 0;
        for (int i = 0; i < bgra.Length; i += 4)
            if (Math.Abs(bgra[i] - b) <= tolerance && Math.Abs(bgra[i + 1] - g) <= tolerance && Math.Abs(bgra[i + 2] - r) <= tolerance) count++;
        return count;
    }
}
