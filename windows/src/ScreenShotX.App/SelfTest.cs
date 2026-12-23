using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using Windows.Win32.System.Ole;

namespace ScreenShotX.App;

/// <summary>
/// Developer check, run with <c>--selftest &lt;directory&gt; [--clipboard]</c>. It drives the real
/// capture and pin code on the live desktop without a person at the mouse: measures how long
/// the capture UI takes to become ready, and saves pictures of what ends up on screen so the
/// rendering can be inspected. Results go to <c>report.txt</c> in the given directory.
///
/// It briefly covers the screen, and with <c>--clipboard</c> it overwrites the clipboard.
/// </summary>
internal static unsafe partial class SelfTest
{
    private const int TimingRuns = 20;

    /// <param name="only">One section alone, for work on it: pins, windows (the ordinary ones) or scroll.</param>
    public static int Run(string directory, bool testClipboard, string? only = null)
    {
        // The checks compare paths as text, so one spelling, whatever was typed.
        directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(directory);
        var report = new StringBuilder();
        bool passed = true;
        // A fixed interface language, English, whatever the system's is (spec 05 §5.7); every
        // text asked for is collected, to be checked at the end.
        AppSettings.Current.Language = "en";
        Lang.Apply("en");
        Lang.Recorded = new();
        report.AppendLine("Interface language for the self-test: en");
        // Pictures taken right after a change must show it finished, not half faded in.
        Capture.Theme.MotionSuppressed = true;

        void Check(string name, bool ok, string detail = "")
        {
            passed &= ok;
            report.AppendLine($"[{(ok ? "PASS" : "FAIL")}] {name}{(detail.Length > 0 ? " - " + detail : "")}");
        }

        int Finish()
        {
            report.AppendLine(passed ? "RESULT: PASS" : "RESULT: FAIL");
            File.WriteAllText(Path.Combine(directory, "report.txt"), report.ToString());
            return passed ? 0 : 1;
        }

        try
        {
            var monitors = Monitors.Enumerate();
            var bounds = Monitors.VirtualBounds(monitors);
            report.AppendLine($"Monitors: {monitors.Count}, virtual screen {bounds.Width}x{bounds.Height} at ({bounds.X},{bounds.Y})");
            foreach (var m in monitors)
                report.AppendLine($"  {m.Bounds.Width}x{m.Bounds.Height} at ({m.Bounds.X},{m.Bounds.Y}) scale {m.Scale * 100:0}%{(m.IsPrimary ? " primary" : "")}");

            if (only is not null)
            {
                var screen = Monitors.Primary(monitors).Bounds;
                if (only == "pins") RunPins(directory, bounds, screen, testClipboard, Check);
                else if (only == "windows") RunAppSections(directory, Check, report);
                else if (only == "scroll") RunScrollCapture(directory, bounds, screen, testClipboard, report, Check);
                else Check("there is such a section", false, only);
                return Finish();
            }

            var session = new CaptureSession();
            session.Prepare();
            Pump(200);

            // 1. Time from trigger to ready.
            for (int i = 0; i < TimingRuns; i++)
            {
                bool started = session.Start(Stopwatch.GetTimestamp());
                if (!started) { Check("capture starts", false, $"run {i}"); break; }
                Pump(50);
                session.Cancel("selftest");
                Pump(100);
            }
            var times = session.ReadyTimes.OrderBy(t => t).ToList();
            if (times.Count > 0)
            {
                double median = Percentile(times, 0.5), p90 = Percentile(times, 0.9);
                report.AppendLine($"Ready time over {times.Count} runs (ms): min {times[0]:0.0}, median {median:0.0}, p90 {p90:0.0}, max {times[^1]:0.0}");
                report.AppendLine($"  first run (cold): {session.ReadyTimes[0]:0.0}");
                Check("median ready time <= 80 ms", median <= 80, $"{median:0.0}");
                Check("p90 ready time <= 150 ms", p90 <= 150, $"{p90:0.0}");
            }

            // 2. What the capture UI looks like with a selection, on every monitor.
            var primary = Monitors.Primary(monitors).Bounds;
            var selection = new RectI(primary.X + primary.Width / 2 - 300, primary.Y + primary.Height / 2 - 200, 600, 400);

            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            Pump(150);
            // Before any selection: the window under the pointer is highlighted and the magnifier is up.
            Check("window under the pointer is offered as the selection", session.Model!.Hover is not null,
                session.Model.Hover is { } hv ? $"{hv.Width}x{hv.Height} at ({hv.X},{hv.Y})" : "none");
            Check("magnifier is shown before a selection exists", session.MagnifierVisible);
            SaveScreen(Path.Combine(directory, "hover.png"), bounds, out _);

            session.Model!.Select(selection.Offset(-1, 0));
            session.OnKeyDown(Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_RIGHT, 0);
            Check("arrow key moves the selection one pixel", session.Model.Selection == selection);
            Check("magnifier is hidden once a selection is made", !session.MagnifierVisible);
            session.InvalidateAll();
            Pump(150);
            byte[] expected = session.Frame!.CopyOpaque(selection);
            byte[] original = session.Frame.CopyOpaque(bounds);
            SaveScreen(Path.Combine(directory, "overlay.png"), bounds, out byte[] withOverlay);

            // Inside the selection the screen must show the frozen frame untouched;
            // outside it must be darker.
            // The handles straddle the border, so stay clear of them.
            Check("selection interior is undimmed",
                RegionEquals(withOverlay, original, bounds, Inset(selection, 8)));
            // Top left: clear of the key hints, whose card is light in light mode.
            Check("outside the selection is dimmed",
                MeanLuma(withOverlay, bounds, new RectI(primary.X + 10, primary.Y + 40, 200, 40)) <
                MeanLuma(original, bounds, new RectI(primary.X + 10, primary.Y + 40, 200, 40)) * 0.8 + 1);

            // 3. Copy.
            if (testClipboard)
            {
                session.CopySelection();
                Pump(100);
                Check("capture ended after copy", !session.IsActive);
                Check("clipboard holds the selection pixels", ClipboardMatches(expected, selection.Width, selection.Height));

                // The paste key with an image on the clipboard pins it.
                var pasted = PinWindow.PasteOrRestore(default);
                Pump(150);
                Check("paste pins the clipboard image", pasted is not null && pasted.ImagePixels == (selection.Width, selection.Height));
                SaveScreen(Path.Combine(directory, "pasted.png"), bounds, out _);
                PinWindow.DestroyAll();

                // Text on the clipboard is rendered into an image and remembered.
                Clipboard.SetText(default, "ScreenShotX self-test\nsecond line 第二行");
                var textPin = PinWindow.PasteOrRestore(default);
                Pump(150);
                Check("paste pins clipboard text as an image", textPin is { SourceText: not null });
                SaveScreen(Path.Combine(directory, "pasted-text.png"), bounds, out _);
                PinWindow.DestroyAll();
                Pump(100);
            }
            else
            {
                session.Cancel("selftest");
                Pump(100);
            }

            // 4. Pin at the original position, then zoom.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            // Compare against the frame this pin is cut from: the live desktop keeps changing between steps.
            byte[] pinSource = session.Frame!.CopyOpaque(bounds);
            var pin = session.PinSelection();
            Pump(200);
            Check("pin created", pin is not null);
            if (pin is not null)
            {
                SaveScreen(Path.Combine(directory, "pin.png"), bounds, out byte[] withPin);
                Check("pin shows the selection at its original position",
                    RegionEquals(withPin, pinSource, bounds, selection), FirstDifference(withPin, pinSource, bounds, selection));

                var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(pin.Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
                Check("pin is topmost", style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOPMOST));
                Check("pin is kept out of Alt-Tab (tool window)", style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW));

                var before = pin.WindowBounds;
                pin.SetZoom(pin.Zoom + 0.5);
                Pump(150);
                var after = pin.WindowBounds;
                SaveScreen(Path.Combine(directory, "pin-zoomed.png"), bounds, out _);
                Check("wheel zoom enlarges the pin and keeps its top-left corner",
                    after.Width > before.Width && after.Height > before.Height && after.X == before.X && after.Y == before.Y,
                    $"{before.Width}x{before.Height} -> {after.Width}x{after.Height}");

                pin.Transform(ImageOps.RotateClockwise(expected, selection.Width, selection.Height), selection.Height, selection.Width);
                Pump(100);
                var rotated = pin.WindowBounds;
                Check("rotating swaps the pin's width and height", pin.ImagePixels == (selection.Height, selection.Width) && rotated.Width < rotated.Height);

                pin.SetOpacity(0.5);
                Pump(100);
                SaveScreen(Path.Combine(directory, "pin-rotated-translucent.png"), bounds, out _);

                pin.Close();
                Pump(100);
                Check("a closed pin is hidden but kept", PinWindow.All.Count == 0 && PinWindow.ClosedCount == 1);
                var restored = PinWindow.PasteOrRestore(default);
                Pump(100);
                Check("the paste key brings the closed pin back", ReferenceEquals(restored, pin) && PinWindow.All.Count == 1 && PinWindow.ClosedCount == 0);

                PinWindow.ToggleAll();
                Pump(100);
                Check("hide all keeps the pin", PinWindow.All.Count == 1 && !PInvoke.IsWindowVisible(pin.Handle));
                PinWindow.ToggleAll();
                Pump(100);
                Check("show all shows it again", PInvoke.IsWindowVisible(pin.Handle));

                PinWindow.DestroyAll();
                Pump(100);
                Check("all pins destroyed", PinWindow.All.Count == 0 && PinWindow.ClosedCount == 0);
            }

            // 5. Annotations, driven through the same handlers the mouse uses.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            session.InvalidateAll();
            Pump(100);
            var editor = session.Editor!;
            var window = session.WindowAt(new PointI(selection.X, selection.Y));
            Check("toolbar appears with the selection", session.ToolbarLayout is not null);

            void Drag(ToolbarButton tool, PointI from, PointI to)
            {
                if (AnnotationEditor.ToolOf(tool) != editor.Tool)
                {
                    var layout = session.ToolbarLayout!;
                    var b = layout.Buttons[Array.IndexOf(AnnotationEditor.Buttons, tool)];
                    session.OnLeftDown(window, new PointI(b.X + b.Width / 2, b.Y + b.Height / 2));
                    session.OnLeftUp(new PointI(b.X + b.Width / 2, b.Y + b.Height / 2));
                }
                session.OnLeftDown(window, from);
                session.OnMouseMove(new PointI((from.X + to.X) / 2, from.Y + 3));
                session.OnMouseMove(to);
                session.OnLeftUp(to);
            }
            PointI At(int dx, int dy) => new(selection.X + dx, selection.Y + dy);

            Drag(ToolbarButton.Rectangle, At(40, 40), At(240, 160));
            Check("clicking a tool button selects the tool", editor.Tool == AnnotationKind.Rectangle);
            Check("dragging with a tool adds an annotation and leaves the selection alone",
                editor.Document.Items.Count == 1 && session.Model.Selection == selection);
            Drag(ToolbarButton.Ellipse, At(280, 40), At(440, 160));
            Drag(ToolbarButton.Arrow, At(60, 220), At(260, 340));
            Drag(ToolbarButton.Line, At(300, 220), At(420, 220));
            Drag(ToolbarButton.Pen, At(460, 60), At(560, 180));
            Drag(ToolbarButton.Mosaic, At(300, 250), At(560, 370));
            editor.AddText("ScreenShotX 标注", At(60, 180), 20);
            // A new text stays picked up, and the wheel would then resize it instead.
            editor.Deselect();
            Check("six shapes and one text were added", editor.Document.Items.Count == 7, $"{editor.Document.Items.Count}");

            // The mosaic tool is selected: its size is the strength (spec 02 §2.7).
            session.OnWheel(2);
            Check("wheel changes the stroke width while a tool is selected", editor.StrokeDip == ToolStyle.DefaultStrength + 2, $"{editor.StrokeDip}");

            session.Press(ToolbarButton.Undo);
            Check("undo removes the last annotation", editor.Document.Items.Count == 6);
            session.Press(ToolbarButton.Redo);
            Check("redo brings it back", editor.Document.Items.Count == 7);

            session.InvalidateAll();
            Pump(200);
            SaveScreen(Path.Combine(directory, "annotated.png"), bounds, out byte[] annotated);
            byte[] clean = session.Frame!.CopyOpaque(bounds);
            // The rectangle's top edge passes through (140, 40) and is drawn in the first palette colour.
            int edge = ((selection.Y + 40 - bounds.Top) * bounds.Width + (selection.X + 140 - bounds.Left)) * 4;
            uint red = AnnotationEditor.Palette[0];
            Check("the rectangle is drawn in the chosen colour",
                annotated[edge] == (byte)red && annotated[edge + 1] == (byte)(red >> 8) && annotated[edge + 2] == (byte)(red >> 16),
                $"{annotated[edge + 2]},{annotated[edge + 1]},{annotated[edge]}");
            Check("the mosaic area differs from the original picture",
                !RegionEquals(annotated, clean, bounds, new RectI(selection.X + 310, selection.Y + 260, 240, 100))
                || IsFlat(clean, bounds, new RectI(selection.X + 310, selection.Y + 260, 240, 100)),
                "identical only if the area is one flat colour");

            // The pinned image must carry the annotations exactly as they were shown.
            var annotatedPin = session.PinSelection();
            Pump(200);
            Check("annotated capture can be pinned", annotatedPin is not null);
            SaveScreen(Path.Combine(directory, "annotated-pin.png"), bounds, out byte[] pinned);
            double differing = DifferingFraction(annotated, pinned, bounds, Inset(selection, 8));
            Check("the pinned image matches what was shown while annotating", differing < 0.01, $"{differing:P2} of pixels differ");
            PinWindow.DestroyAll();
            Pump(100);

            // 6. A command with a preset region and outputs runs without any user interface.
            string jpeg = Path.Combine(directory, "silent.jpg");
            File.Delete(jpeg);
            var silentCommand = CommandLine.Parse(["capture", "--area", $"{selection.X}", $"{selection.Y}", $"{selection.Width}", $"{selection.Height}",
                "-o", $"pin;file:{Path.GetFileName(jpeg)}"], directory, out _)?.Command as CaptureCommand;
            Check("the command line gives a silent capture", silentCommand is { IsSilent: true, Outputs: CaptureOutputs.Pin | CaptureOutputs.File } && silentCommand.Files.SequenceEqual([Path.GetFullPath(jpeg)]));
            bool silent = silentCommand is not null && session.Start(Stopwatch.GetTimestamp(), silentCommand);
            Check("silent capture shows no capture UI", silent && !session.IsActive);
            Check("silent capture pins the region", PinWindow.All.Count == 1 && PinWindow.All[0].ImagePixels == (selection.Width, selection.Height));
            PinWindow.DestroyAll();

            // --last takes the region of the capture just made; --size is centred on the pointer.
            session.Start(Stopwatch.GetTimestamp(), new CaptureCommand { Region = CaptureRegion.Last, Outputs = CaptureOutputs.Pin });
            Check("capture --last uses the last region", PinWindow.All.Count == 1 && PinWindow.All[0].ImageOrigin == new PointI(selection.X, selection.Y)
                && PinWindow.All[0].ImagePixels == (selection.Width, selection.Height));
            PinWindow.DestroyAll();
            PInvoke.GetCursorPos(out var pointer);
            session.Start(Stopwatch.GetTimestamp(), new CaptureCommand { Region = CaptureRegion.Size, Area = new RectI(0, 0, 200, 100), Outputs = CaptureOutputs.Pin });
            var sized = PinWindow.All.Count == 1 ? PinWindow.All[0] : null;
            Check("capture --size is centred on the pointer and clipped to the screens",
                sized is not null && sized.ImagePixels.Width is > 0 and <= 200 && sized.ImagePixels.Height is > 0 and <= 100
                && (sized.ImagePixels != (200, 100) || sized.ImageOrigin == new PointI(pointer.X - 100, pointer.Y - 50)),
                sized is null ? "no pin" : $"{sized.ImagePixels.Width}x{sized.ImagePixels.Height} at ({sized.ImageOrigin.X},{sized.ImageOrigin.Y})");
            PinWindow.DestroyAll();
            for (int i = 0; i < 50 && !File.Exists(jpeg); i++) Pump(50);
            Pump(200);
            var decoded = ImageCodec.Load(jpeg, out int jw, out int jh);
            Check("silent capture saves a JPEG that reads back", decoded is not null && (jw, jh) == (selection.Width, selection.Height), $"{jw}x{jh}");

            PinWindow.CreateFromFiles([Path.Combine(directory, "overlay.png"), jpeg]);
            Pump(100);
            Check("image files can be pinned", PinWindow.All.Count == 2 && PinWindow.All[0].ImagePixels == (bounds.Width, bounds.Height));
            PinWindow.DestroyAll();
            Pump(100);

            // 7. Pin features and persistence, in a store of its own so the user's pins are untouched.
            string store = Path.Combine(directory, "pins");
            if (Directory.Exists(store)) Directory.Delete(store, recursive: true);
            PinStore.Directory = store;
            RestorePins();

            var asText = PinWindow.CreateFromText("#2D7FF9", new PointI(primary.X + 40, primary.Y + 40));
            Check("pin --text keeps a colour value as text", asText is { Kind: PinKind.Text, SourceText: "#2D7FF9" });
            asText?.Destroy();
            var card = PinWindow.CreateFromText("#2D7FF9", new PointI(primary.X + 40, primary.Y + 40), detectColor: true);
            Pump(100);
            Check("a colour value is pinned as a colour card", card is { SourceText: "#2D7FF9", Kind: PinKind.Color });
            SaveScreen(Path.Combine(directory, "color-card.png"), bounds, out byte[] withCard);
            int cardPixel = ((primary.Y + 60 - bounds.Top) * bounds.Width + (primary.X + 60 - bounds.Left)) * 4;
            Check("the card shows the colour", withCard[cardPixel] == 0xF9 && withCard[cardPixel + 1] == 0x7F && withCard[cardPixel + 2] == 0x2D,
                $"{withCard[cardPixel + 2]:X2}{withCard[cardPixel + 1]:X2}{withCard[cardPixel]:X2}");

            var kept = PinWindow.Create(expected, selection.Width, selection.Height, new PointI(selection.X, selection.Y), 1f);
            kept.SetZoom(0.5);
            kept.SetOpacity(0.8);
            var full = kept.WindowBounds;
            kept.SetThumbnail(true, new PointI(100, 80));
            Pump(100);
            var thumb = kept.WindowBounds;
            Check("thumbnail mode shrinks the pin where it is", kept.IsThumbnail && thumb.Width < full.Width && thumb.Height < full.Height
                && thumb.X >= full.X && thumb.Right <= full.Right, $"{full.Width}x{full.Height} -> {thumb.Width}x{thumb.Height}");
            SaveScreen(Path.Combine(directory, "pin-thumbnail.png"), bounds, out _);
            kept.SetThumbnail(false, null);
            Check("leaving thumbnail mode puts the pin back", kept.WindowBounds == full);

            kept.SetClickThrough(true);
            var keptStyle = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(kept.Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            Check("a click-through pin is transparent to the mouse", keptStyle.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT));

            kept.Transform(ImageOps.Grayscale(kept.Pixels), selection.Width, selection.Height);
            Check("grayscale leaves equal channels", kept.Pixels[0] == kept.Pixels[1] && kept.Pixels[1] == kept.Pixels[2]);

            // Close the card (it must not survive the exit), then "exit" and "start again".
            var keptOrigin = kept.ImageOrigin;
            string keptId = kept.Id, keptFile = kept.ImageFile, cardId = card!.Id;
            card.Close();
            PinWindow.ShutDown();
            Pump(100);
            Check("exit leaves no pin windows", PinWindow.All.Count == 0 && PinWindow.ClosedCount == 0);
            Check("exit keeps the open pin on disk and deletes the closed one",
                File.Exists(Path.Combine(store, keptFile)) && !File.Exists(Path.Combine(store, cardId + ".png")) && File.Exists(Path.Combine(store, "manifest.json")));
            Check("pin ids are upper-case UUIDs", Guid.TryParseExact(keptId, "D", out _) && !keptId.Any(char.IsAsciiLetterLower), keptId);
            CheckManifestShape(Path.Combine(store, "manifest.json"), keptId, keptFile, keptOrigin, selection, Check);

            int back = RestorePins();
            Pump(150);
            var again = PinWindow.All.Count == 1 ? PinWindow.All[0] : null;
            Check("the next start restores the pin", back == 1 && again is not null);
            if (again is not null)
            {
                Check("restored pin keeps position, zoom, opacity and click-through",
                    again.ImageOrigin == keptOrigin && again.Zoom == 0.5 && again.Opacity == 0.8 && again.ClickThrough && again.Id == keptId,
                    $"({again.ImageOrigin.X},{again.ImageOrigin.Y}) zoom {again.Zoom} opacity {again.Opacity}");
                Check("restored pin keeps its image", again.ImagePixels == (selection.Width, selection.Height) && again.Pixels[0] == again.Pixels[1]);
            }
            PinWindow.DestroyAll();
            Pump(100);
            PinStore.Flush();
            Check("destroying a pin deletes its file", !File.Exists(Path.Combine(store, keptFile)));

            // A record written by a platform that keeps turns and flips in the manifest, placed off
            // every screen: the pixels are turned here, the pin comes back on a screen, and the
            // record is written again the Windows way.
            string turnedId = PinRecord.NewId();
            var turnedImage = new byte[30 * 20 * 4];
            for (int i = 0; i < turnedImage.Length; i += 4) (turnedImage[i], turnedImage[i + 1], turnedImage[i + 2], turnedImage[i + 3]) = ((byte)(i / 4 % 30 * 8), 80, 160, 255);
            ImageCodec.Save(Path.Combine(store, turnedId + ".png"), turnedImage, 30, 20);
            var foreign = new PinManifest();
            foreign.Pins.Add(new PinRecord
            {
                Id = turnedId, ImageFile = turnedId + ".png", Origin = new PointI(bounds.Right + 5000, bounds.Bottom + 5000),
                BaseWidth = 30, BaseHeight = 20, QuarterTurns = 1, FlippedHorizontally = true, Opacity = 70,
            });
            File.WriteAllText(Path.Combine(store, "manifest.json"), foreign.ToJson());
            Check("a turned record is restored", RestorePins() == 1 && PinWindow.All.Count == 1);
            Pump(100);
            PinStore.Flush();
            if (PinWindow.All.Count == 1)
            {
                var turned = PinWindow.All[0];
                int w = 30, h = 20;
                byte[] want = ImageOps.Orient(turnedImage, ref w, ref h, 1, true, false);
                Check("its picture is turned and mirrored as recorded", turned.ImagePixels == (20, 30) && turned.Pixels.AsSpan().SequenceEqual(want));
                Check("a pin off every screen is moved back onto one", monitors.Any(m => !m.Bounds.Intersect(turned.WindowBounds).IsEmpty),
                    $"({turned.ImageOrigin.X},{turned.ImageOrigin.Y})");
                var rewritten = PinManifest.FromJson(File.ReadAllText(Path.Combine(store, "manifest.json"))).Pins.SingleOrDefault();
                int fw = 0, fh = 0;
                var file = rewritten is null ? null : ImageCodec.Load(Path.Combine(store, rewritten.ImageFile), out fw, out fh);
                Check("the record and its file are written again with the turn in the image",
                    rewritten is { QuarterTurns: 0, FlippedHorizontally: false, BaseWidth: 20, BaseHeight: 30, Opacity: 70 } && (fw, fh) == (20, 30) && file is not null
                    && !File.Exists(Path.Combine(store, turnedId + ".png")),
                    rewritten is null ? "no record" : $"turns {rewritten.QuarterTurns}, {rewritten.BaseWidth}x{rewritten.BaseHeight}, file {fw}x{fh}");
            }
            PinWindow.DestroyAll();
            Pump(100);

            // A manifest that cannot be parsed is kept aside, not overwritten.
            PinStore.Flush();
            File.WriteAllText(Path.Combine(store, "manifest.json"), "{ this is not json");
            int none = RestorePins();
            PinStore.Flush();
            Check("an unreadable manifest is renamed aside and kept",
                none == 0 && Directory.GetFiles(store, "manifest.unreadable-*.json").Any(f => File.ReadAllText(f) == "{ this is not json"));
            PinStore.Directory = null;

            // The settings file in the shared flat shape, read and written by this build.
            var settings = Settings.FromJson("""
                { "version": 1, "fromAnotherBuild": [1, "two"], "pinDefaultOpacity": 250, "enterAction": "pin",
                  "hotkeys": { "capture": "Mod+Alt+Shift+F9", "laterAction": "F7" } }
                """);
            string written = settings.ToJson();
            Check("settings: values are read, clamped and unknown keys kept",
                settings.PinDefaultOpacity == 100 && settings.EnterAction == CaptureAction.Pin && Hotkey.TryParse(settings.Hotkeys.Capture, out var capture)
                && capture.ToDisplayString() == "Ctrl+Alt+Shift+F9" && written.Contains("\"fromAnotherBuild\"") && written.Contains("\"laterAction\": \"F7\"")
                && !written.Contains("pinDefaultOpacity") && new Settings().ToJson().Replace(" ", "").Replace("\n", "").Replace("\r", "") == "{\"version\":1}", written.ReplaceLineEndings(" "));

            // 8. Annotating a pin: the editor opens on the pin, and confirming writes the result back.
            var canvas = PinWindow.Create(expected, selection.Width, selection.Height, new PointI(selection.X, selection.Y), 1f);
            canvas.SetZoom(1.5);
            Pump(100);
            Check("the annotation editor opens on a pin", session.StartForPin(canvas) && session.Model!.Selection == selection);
            Check("the pin steps aside while it is edited", !PInvoke.IsWindowVisible(canvas.Handle));
            Pump(100);
            session.Press(ToolbarButton.Rectangle);
            var pinWindow = session.WindowAt(new PointI(selection.X, selection.Y));
            session.OnLeftDown(pinWindow, new PointI(selection.X + 50, selection.Y + 50));
            session.OnMouseMove(new PointI(selection.X + 200, selection.Y + 150));
            session.OnLeftUp(new PointI(selection.X + 200, selection.Y + 150));
            // Dragging the edge must not resize a pin's picture.
            session.Press(ToolbarButton.Rectangle);
            session.OnLeftDown(pinWindow, new PointI(selection.X, selection.Y + 100));
            session.OnMouseMove(new PointI(selection.X - 80, selection.Y + 100));
            session.OnLeftUp(new PointI(selection.X - 80, selection.Y + 100));
            Check("the pin's area cannot be resized in the editor", session.Model.Selection == selection);
            Pump(100);
            session.Perform(CaptureAction.Copy);
            Pump(150);
            int marked = (50 * selection.Width + 120) * 4;
            Check("confirming writes the annotation into the pin",
                !session.IsActive && canvas.ImagePixels == (selection.Width, selection.Height)
                && canvas.Pixels[marked] == (byte)red && canvas.Pixels[marked + 1] == (byte)(red >> 8) && canvas.Pixels[marked + 2] == (byte)(red >> 16),
                $"{canvas.Pixels[marked + 2]},{canvas.Pixels[marked + 1]},{canvas.Pixels[marked]}");
            Check("the pin comes back with its zoom", PInvoke.IsWindowVisible(canvas.Handle) && canvas.Zoom == 1.5);
            PinWindow.DestroyAll();
            Pump(100);

            // 9. Earlier regions (R), kept in a file; the captured pointer.
            string regionList = Path.Combine(directory, "regions.txt");
            File.Delete(regionList);
            session.RegionsFile = regionList;
            // Forget the regions of the command-line captures above (the clear-history command).
            session.ClearHistory();
            string snips = Path.Combine(directory, "snips");
            if (Directory.Exists(snips)) Directory.Delete(snips, recursive: true);
            SnipHistory.Directory = snips;
            var earlier = new RectI(selection.X + 10, selection.Y + 10, 120, 90);
            byte[] lastCaptured = [];
            foreach (var region in (RectI[])[earlier, selection])
            {
                session.Start(Stopwatch.GetTimestamp());
                session.Model!.Select(region);
                lastCaptured = session.PinSelection()!.Pixels;
                Pump(50);
            }
            PinWindow.DestroyAll();
            Check("successful regions are written to a file", File.Exists(regionList) && File.ReadAllLines(regionList).Length == 2);
            var regionSession = new CaptureSession { RegionsFile = regionList };
            regionSession.Prepare();
            Check("capture starts", regionSession.Start(Stopwatch.GetTimestamp()));
            regionSession.OnKeyDown((global::Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY)0x52, 0x13);
            bool newestFirst = regionSession.Model!.Selection == selection;
            regionSession.OnKeyDown((global::Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY)0x52, 0x13);
            Check("R steps through earlier regions, newest first", newestFirst && regionSession.Model.Selection == earlier, $"{regionSession.Model.Selection}");
            if (regionSession.HasPointer)
            {
                var whole = regionSession.Frame!.Bounds;
                byte[] before = regionSession.Frame.CopyOpaque(whole);
                regionSession.TogglePointer();
                bool shown = regionSession.PointerShown && !before.AsSpan().SequenceEqual(regionSession.Frame.CopyOpaque(whole));
                Pump(100);
                regionSession.TogglePointer();
                Check("the pointer layer goes into the picture and out again without a trace",
                    shown && !regionSession.PointerShown && before.AsSpan().SequenceEqual(regionSession.Frame.CopyOpaque(whole)));
            }
            else report.AppendLine("[SKIP] no visible pointer to capture");
            // The record of captures: , goes back, . comes forward again.
            PinStore.Flush();
            Check("each successful capture leaves a complete record", Directory.GetFiles(snips, "*.png").Length == 2 && Directory.GetFiles(snips, "*.txt").Length == 2 && Directory.GetFiles(snips, "*.tmp").Length == 0);
            SnipHistory.Directory = snips;
            regionSession.OnKeyDown(0, 0x33);
            bool newestShown = regionSession.Model.Selection == selection;
            byte[] replayed = regionSession.Frame!.CopyOpaque(selection);
            regionSession.OnKeyDown(0, 0x33);
            bool olderShown = regionSession.Model.Selection == earlier;
            regionSession.OnKeyDown(0, 0x33);
            Check(", replays earlier captures with their selections", newestShown && olderShown && regionSession.Model.Selection == earlier && replayed.AsSpan().SequenceEqual(lastCaptured),
                $"newest {newestShown}, older {olderShown}, pixels {replayed.AsSpan().SequenceEqual(lastCaptured)}");
            regionSession.OnKeyDown(0, 0x34);
            regionSession.OnKeyDown(0, 0x34);
            Check(". comes back to the screen as it is now, with the region chosen on it", regionSession.Model.Selection == earlier && regionSession.IsActive);
            regionSession.OnKeyDown(0, 0x33);
            Pump(100);
            regionSession.PinSelection();
            Pump(50);
            PinWindow.DestroyAll();
            PinStore.Flush();
            Check("a replayed capture that is used again leaves a record of its own", !regionSession.IsActive && Directory.GetFiles(snips, "*.png").Length == 3);
            SnipHistory.Directory = null;
            Check("capture starts", regionSession.Start(Stopwatch.GetTimestamp()));
            regionSession.Model!.Select(selection);
            regionSession.OnAltKey(true);
            Check("Alt brings the magnifier up", regionSession.MagnifierVisible);
            regionSession.OnAltKey(false);
            Check("and releasing it takes it away", !regionSession.MagnifierVisible);
            regionSession.Cancel("self-test");
            Pump(50);

            // 10. Marker and blur.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            byte[] plain = session.Frame!.CopyOpaque(selection);
            var toolWindow = session.WindowAt(new PointI(selection.X, selection.Y));
            void Stroke(ToolbarButton tool, int x0, int y0, int x1, int y1)
            {
                session.Press(tool);
                session.OnLeftDown(toolWindow, new PointI(selection.X + x0, selection.Y + y0));
                session.OnMouseMove(new PointI(selection.X + x1, selection.Y + y1));
                session.OnLeftUp(new PointI(selection.X + x1, selection.Y + y1));
            }
            Stroke(ToolbarButton.Marker, 30, 40, 230, 40);
            Stroke(ToolbarButton.Blur, 30, 100, 230, 200);
            Pump(150);
            SaveScreen(Path.Combine(directory, "marker-blur.png"), bounds, out _);
            var toolPin = session.PinSelection();
            Pump(50);
            if (toolPin is not null)
            {
                byte[] drawn = toolPin.Pixels;
                int Offset(int x, int y) => (y * selection.Width + x) * 4;
                // Under the marker each channel sits between the picture and the marker colour.
                int m = Offset(130, 40);
                uint colour = SavedStyles.Current[AnnotationKind.Marker].Color;
                bool between = true, changed = false;
                for (int c = 0; c < 3; c++)
                {
                    int ink = (int)(colour >> (8 * c)) & 0xFF, was = plain[m + c], now = drawn[m + c];
                    between &= now >= Math.Min(was, ink) - 1 && now <= Math.Max(was, ink) + 1;
                    changed |= now != was;
                    if (was == ink) changed = true;
                }
                Check("the marker tints the picture without covering it", between && changed, $"{drawn[m + 2]},{drawn[m + 1]},{drawn[m]} over {plain[m + 2]},{plain[m + 1]},{plain[m]}");
                byte[] blurredAll = ImageOps.Blur(plain, selection.Width, selection.Height, 1);
                int inside = Offset(130, 150), outside = Offset(400, 300);
                bool untouched = drawn.AsSpan(outside, 4).SequenceEqual(plain.AsSpan(outside, 4));
                // Blurring only ever moves a pixel towards its neighbours.
                int lo = 255, hi = 0;
                for (int dy = -30; dy <= 30; dy++)
                for (int dx = -30; dx <= 30; dx++)
                {
                    int v = plain[Offset(130 + dx, 150 + dy) + 1];
                    lo = Math.Min(lo, v);
                    hi = Math.Max(hi, v);
                }
                Check("blur stays inside its rectangle and within the range of nearby pixels",
                    untouched && drawn[inside + 1] >= lo && drawn[inside + 1] <= hi && blurredAll.Length == plain.Length, $"{lo}..{hi}: {drawn[inside + 1]}");
            }
            else Check("pinning the annotated selection", false);
            PinWindow.DestroyAll();
            Pump(50);

            RunPins(directory, bounds, primary, testClipboard, Check);
            // 11. App-level features: preferences, custom capture, hot corners, updates, sounds.
            // That section edits settings through the preferences window; what follows wants them as they were.
            var settingsBeforeAppSections = AppSettings.Current;
            RunAppSections(directory, Check, report);
            AppSettings.Replace(settingsBeforeAppSections);
            RunCaptureExtras(directory, bounds, selection, report, (name, ok, detail) => Check(name, ok, detail));
            RunCaptureTools(directory, bounds, selection, testClipboard, report, (name, ok, detail) => Check(name, ok, detail));
            RunScrollCapture(directory, bounds, primary, testClipboard, report, Check);
            CheckRecordedTexts((name, ok, detail) => Check(name, ok, detail));
        }
        catch (Exception ex)
        {
            Check("no exception", false, ex.ToString());
        }

        return Finish();
    }

    /// <summary>The manifest on disk has the shared shape of spec 03 §3.10, read as plain JSON.</summary>
    private static void CheckManifestShape(string path, string id, string imageFile, PointI origin, RectI selection, Action<string, bool, string> check)
    {
        try
        {
            var file = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            var pins = file["pins"]!.AsArray();
            var pin = pins.Count == 1 ? pins[0]!.AsObject() : null;
            check("manifest: version, current group, groups and allHidden at the top",
                (int)file["version"]! == 1 && (string)file["currentGroup"]! == "Default" && (string)file["groups"]![0]! == "Default" && file["allHidden"] is not null, "");
            check("manifest: the open pin with id, kind, imageFile, origin, baseSize, zoom and opacity in percent",
                pin is not null && (string)pin["id"]! == id && (string)pin["kind"]! == "image" && (string)pin["imageFile"]! == imageFile
                && (int)pin["origin"]![0]! == origin.X && (int)pin["origin"]![1]! == origin.Y
                && (int)pin["baseSize"]![0]! == selection.Width && (int)pin["baseSize"]![1]! == selection.Height
                && (double)pin["zoom"]! == 0.5 && (int)pin["opacity"]! == 80 && (int)pin["quarterTurns"]! == 0
                && (bool)pin["clickThrough"]! && !(bool)pin["thumbnail"]! && (string)pin["group"]! == "Default" && pin["sourceText"] is null,
                pin?.ToJsonString() ?? $"{pins.Count} pins");
        }
        catch (Exception ex)
        {
            check("manifest: readable as plain JSON", false, ex.Message);
        }
    }

    /// <summary>Brings the pins of the store back and waits until all are there. Returns how many there are.</summary>
    private static int RestorePins()
    {
        PinStore.Restore();
        for (int i = 0; i < 500 && PinStore.IsRestoring; i++) Pump(20);
        return PinWindow.Everything.Count;
    }

    /// <summary>Lets the program run for a while, the way its own message loop does.</summary>
    private static void Pump(int milliseconds)
    {
        long start = Stopwatch.GetTimestamp();
        while (milliseconds - Stopwatch.GetElapsedTime(start).TotalMilliseconds is > 0 and var left)
        {
            while (PInvoke.PeekMessage(out var msg, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                if (Fluent.XamlHost.PreTranslate(&msg)) continue;
                PInvoke.TranslateMessage(in msg);
                PInvoke.DispatchMessage(in msg);
            }
            // Not a sleep: that takes a sixtieth of a second each time, and drawing a window takes dozens of messages.
            PInvoke.MsgWaitForMultipleObjects(0, null, false, (uint)Math.Ceiling(left), QUEUE_STATUS_FLAGS.QS_ALLINPUT);
        }
    }

    private static double Percentile(List<double> sorted, double p) =>
        sorted[Math.Clamp((int)Math.Ceiling(sorted.Count * p) - 1, 0, sorted.Count - 1)];

    private static void SaveScreen(string path, RectI bounds, out byte[] pixels)
    {
        // Always with GDI: the witness must not be the one that is being tested.
        using var frame = Frame.Create(bounds);
        ScreenGrabber.GrabInto(frame, includeLayeredWindows: true);
        pixels = frame.CopyOpaque(bounds);
        ImageCodec.Save(path, pixels, bounds.Width, bounds.Height);
    }

    private static RectI Inset(RectI r, int by) => new(r.X + by, r.Y + by, r.Width - by * 2, r.Height - by * 2);

    /// <summary>Where two pictures first differ inside region, and how, for a failure's detail.</summary>
    private static string FirstDifference(byte[] a, byte[] b, RectI bounds, RectI region)
    {
        string first = "";
        int count = 0, left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        for (int y = region.Top; y < region.Bottom; y++)
        for (int x = region.Left; x < region.Right; x++)
        {
            int i = ((y - bounds.Top) * bounds.Width + (x - bounds.Left)) * 4;
            if (a[i] == b[i] && a[i + 1] == b[i + 1] && a[i + 2] == b[i + 2]) continue;
            if (count++ == 0) first = $"first difference at ({x}, {y}): {a[i + 2]:X2}{a[i + 1]:X2}{a[i]:X2} for {b[i + 2]:X2}{b[i + 1]:X2}{b[i]:X2}";
            left = Math.Min(left, x); top = Math.Min(top, y); right = Math.Max(right, x); bottom = Math.Max(bottom, y);
        }
        return count == 0 ? "" : $"{first}; {count} pixels differ, within ({left}, {top})–({right}, {bottom})";
    }

    private static bool RegionEquals(byte[] a, byte[] b, RectI bounds, RectI region)
    {
        for (int y = region.Top; y < region.Bottom; y++)
        {
            int offset = ((y - bounds.Top) * bounds.Width + (region.Left - bounds.Left)) * 4;
            if (!a.AsSpan(offset, region.Width * 4).SequenceEqual(b.AsSpan(offset, region.Width * 4))) return false;
        }
        return true;
    }

    /// <summary>Share of pixels in region where any channel differs by more than a little.</summary>
    private static double DifferingFraction(byte[] a, byte[] b, RectI bounds, RectI region)
    {
        int differing = 0;
        for (int y = region.Top; y < region.Bottom; y++)
        {
            int offset = ((y - bounds.Top) * bounds.Width + (region.Left - bounds.Left)) * 4;
            for (int x = 0; x < region.Width; x++)
            {
                int i = offset + x * 4;
                if (Math.Abs(a[i] - b[i]) > 24 || Math.Abs(a[i + 1] - b[i + 1]) > 24 || Math.Abs(a[i + 2] - b[i + 2]) > 24) differing++;
            }
        }
        return differing / (double)(region.Width * region.Height);
    }

    private static double MeanLuma(byte[] image, RectI bounds, RectI region)
    {
        double sum = 0;
        for (int y = region.Top; y < region.Bottom; y++)
        {
            int offset = ((y - bounds.Top) * bounds.Width + (region.Left - bounds.Left)) * 4;
            for (int x = 0; x < region.Width; x++)
                sum += image[offset + x * 4] + image[offset + x * 4 + 1] + image[offset + x * 4 + 2];
        }
        return sum / (3.0 * region.Width * region.Height);
    }

    private static bool ClipboardMatches(byte[] expectedTopDown, int width, int height)
    {
        if (!PInvoke.OpenClipboard(default)) return false;
        try
        {
            var handle = PInvoke.GetClipboardData((uint)CLIPBOARD_FORMAT.CF_DIB);
            if (handle.IsNull) return false;
            byte* p = (byte*)PInvoke.GlobalLock((HGLOBAL)handle.Value);
            if (p is null) return false;
            try
            {
                var header = (BITMAPINFOHEADER*)p;
                if (header->biWidth != width || header->biHeight != height || header->biBitCount != 32) return false;
                byte* rows = p + header->biSize;
                int rowBytes = width * 4;
                for (int y = 0; y < height; y++)
                {
                    var actual = new ReadOnlySpan<byte>(rows + (long)(height - 1 - y) * rowBytes, rowBytes);
                    if (!actual.SequenceEqual(expectedTopDown.AsSpan(y * rowBytes, rowBytes))) return false;
                }
                return true;
            }
            finally
            {
                PInvoke.GlobalUnlock((HGLOBAL)handle.Value);
            }
        }
        finally
        {
            PInvoke.CloseClipboard();
        }
    }
}
