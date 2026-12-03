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
            near.SetZoom(2.0, new PointI(62, 42));
            var zoomed = near.WindowBounds;
            Check("zooming at a point keeps that point in place", Math.Abs(zoomed.X - (nearBounds.X - 60)) <= 1 && Math.Abs(zoomed.Y - (nearBounds.Y - 40)) <= 1 && zoomed.Width == 244,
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
            var frameA = a.WindowBounds;
            int corner = ((frameA.Y - bounds.Top) * bounds.Width + (frameA.X - bounds.Left)) * 4;
            Check("selected pins show it in their frame", a.IsSelected && b.IsSelected && !c.IsSelected
                && with[corner + 2] == 0xFF && with[corner + 1] == 0x8A && with[corner] == 0x00, $"{with[corner + 2]:X2}{with[corner + 1]:X2}{with[corner]:X2}");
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
                    && end.Width == 300 + 4 && end.Height == 150 + 4, $"zoom {sized.Zoom}, {end.Width}x{end.Height}");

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
