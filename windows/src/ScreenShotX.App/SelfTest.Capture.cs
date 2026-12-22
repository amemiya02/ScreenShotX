using System.Diagnostics;
using System.Text;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App;

// The capture screen's later additions: picking annotations up again, polylines, step numbers,
// the eraser, tool options, annotations kept with the capture record, Space, the cross lines,
// the key hints, region presets, F5, interface elements and the whiteboard.
internal static unsafe partial class SelfTest
{
    private static void RunCaptureExtras(string directory, RectI bounds, RectI selection, StringBuilder report, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        PointI At(int dx, int dy) => new(selection.X + dx, selection.Y + dy);
        const int ScanComma = 0x33;

        var session = new CaptureSession();
        session.Prepare();
        Pump(100);
        var settings = AppSettings.Current;
        var presetsBefore = settings.RegionPresets.ToList();
        string snips = Path.Combine(directory, "snips-annotated");
        if (Directory.Exists(snips)) Directory.Delete(snips, recursive: true);

        try
        {
            // 11. Picking an annotation up again, polylines, numbers, the eraser, options.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            session.InvalidateAll();
            Pump(100);
            var editor = session.Editor!;
            var window = session.WindowAt(At(0, 0));
            byte[] plain = session.Frame!.CopyOpaque(selection);
            void Click(PointI p)
            {
                session.OnLeftDown(window, p);
                session.OnLeftUp(p);
            }
            void Drag(PointI from, PointI to)
            {
                session.OnLeftDown(window, from);
                session.OnMouseMove(new PointI((from.X + to.X) / 2, (from.Y + to.Y) / 2));
                session.OnMouseMove(to);
                session.OnLeftUp(to);
            }

            session.Press(ToolbarButton.Rectangle);
            var layout = session.ToolbarLayout!;
            Check("the second row offers the tool's options after the swatches",
                layout.Options.Length == editor.Options.Count && layout.Options.Length > 0 && layout.Swatches.Length == AnnotationEditor.Palette.Length,
                $"{layout.Swatches.Length} swatches, {layout.Options.Length} options");
            Drag(At(40, 40), At(240, 160));
            var rectangle = editor.Document.Items[^1];
            Check("a new shape stays picked up", editor.SelectedId == rectangle.Id);

            // Its outline is taken hold of and dragged; the selection stays where it is.
            Drag(At(40, 70), At(70, 90));
            var moved = editor.Document.Find(rectangle.Id)!;
            Check("dragging an annotation moves it instead of drawing a new one",
                editor.Document.Items.Count == 1 && moved.Points[0] == new PointF2(70, 60).Plus(selection) && session.Model.Selection == selection,
                $"{editor.Document.Items.Count} items, first corner {moved.Points[0]}");
            // The bottom-right handle resizes.
            Drag(At(270, 180), At(300, 200));
            var resized = editor.Document.Find(rectangle.Id)!;
            Check("dragging a handle resizes it", resized.Points[0] == moved.Points[0] && resized.Points[1] == new PointF2(300, 200).Plus(selection), $"{resized.Points[1]}");
            session.Press(ToolbarButton.Undo);
            session.Press(ToolbarButton.Undo);
            Check("each change of an annotation is one undo step", editor.Document.Find(rectangle.Id)!.Points.SequenceEqual(rectangle.Points) && editor.Document.Items.Count == 1);
            session.OnKeyDown(VIRTUAL_KEY.VK_RIGHT, 0);
            Check("an arrow key moves the annotation picked up, not the selection",
                editor.Document.Find(rectangle.Id)!.Points[0].X == rectangle.Points[0].X + 1 && session.Model.Selection == selection);
            session.OnKeyDown(VIRTUAL_KEY.VK_DELETE, 0);
            Check("Delete removes it", editor.Document.Items.Count == 0 && editor.SelectedId is null);
            session.Press(ToolbarButton.Undo);
            Check("and undo brings it back", editor.Document.Items.Count == 1);

            // Options: a click on the cell, as the mouse would do it.
            var styleBefore = AnnotationEditor.Styles[AnnotationKind.Rectangle];
            int filledCell = editor.Options.ToList().IndexOf(ToolOption.Filled);
            var cell = layout.Options[filledCell];
            Click(new PointI(cell.X + cell.Width / 2, cell.Y + cell.Height / 2));
            Check("the filled option switches on with a click", AnnotationEditor.Styles[AnnotationKind.Rectangle].Filled);
            editor.Deselect();
            Drag(At(300, 40), At(380, 100));
            var filled = editor.Document.Items[^1];
            Check("a rectangle drawn then is filled", filled.Filled && filled.Kind == AnnotationKind.Rectangle);
            session.OnKeyDown(0, 0x1B);
            Check("] makes the picked-up shape's line thicker", editor.Document.Find(filled.Id)!.StrokeWidth > filled.StrokeWidth && editor.StrokeDip == styleBefore.LineWidth + 1,
                $"{editor.StrokeDip}");
            session.OnKeyDown(0, 0x1A);

            // Tab goes to the other shape of the pair.
            session.OnKeyDown(VIRTUAL_KEY.VK_TAB, 0);
            Check("Tab switches to the sibling tool", editor.Tool == AnnotationKind.Ellipse, $"{editor.Tool}");

            // A polyline: clicks without dragging, ended by a double click.
            session.Press(ToolbarButton.Arrow);
            int beforeLine = editor.Document.Items.Count;
            Click(At(60, 240));
            bool laying = editor.InPolyline;
            session.OnMouseMove(At(160, 300));
            Click(At(160, 300));
            session.OnMouseMove(At(260, 240));
            Click(At(260, 240));
            session.OnLeftDoubleClick(At(260, 240));
            session.OnLeftUp(At(260, 240));
            var polyline = editor.Document.Items[^1];
            Check("clicks with the arrow tool lay out a polyline, a double click ends it",
                laying && !editor.InPolyline && editor.Document.Items.Count == beforeLine + 1 && polyline.Kind == AnnotationKind.Arrow && polyline.Points.Count == 3,
                $"laying {laying}, {editor.Document.Items.Count - beforeLine} added, {polyline.Points.Count} points");

            // Enter ends a polyline too, and only that: the capture goes on.
            session.Press(ToolbarButton.Line);
            Click(At(420, 240));
            session.OnMouseMove(At(480, 300));
            Click(At(480, 300));
            session.OnMouseMove(At(540, 240));
            Click(At(540, 240));
            session.OnKeyDown(VIRTUAL_KEY.VK_RETURN, 0);
            Check("Enter ends a polyline without ending the capture",
                session.IsActive && !editor.InPolyline && editor.Document.Items[^1] is { Kind: AnnotationKind.Line, Points.Count: 3 }, $"active {session.IsActive}");

            // Step numbers count up on their own.
            session.Press(ToolbarButton.Number);
            Click(At(420, 60));
            Click(At(470, 60));
            var numbers = editor.Document.Items.Where(a => a.Kind == AnnotationKind.Number).Select(a => a.Text).ToList();
            Check("the number tool places 1, 2, …", numbers.SequenceEqual(["1", "2"]), string.Join(",", numbers));

            // The eraser shows the picture again where it passes over annotations.
            session.Press(ToolbarButton.Eraser);
            Drag(At(310, 70), At(370, 70));
            session.InvalidateAll();
            Pump(150);
            SaveScreen(Path.Combine(directory, "annotations-more.png"), bounds, out _);
            byte[] composed = editor.Compose(session.Frame, selection, session.PrimaryScale);
            int Offset(int x, int y) => (y * selection.Width + x) * 4;
            uint ink = filled.Color;
            bool Is(byte[] image, int offset, uint rgb) => image[offset] == (rgb & 0xFF) && image[offset + 1] == ((rgb >> 8) & 0xFF) && image[offset + 2] == ((rgb >> 16) & 0xFF);
            Check("the eraser reveals the picture under an annotation",
                composed.AsSpan(Offset(340, 70), 4).SequenceEqual(plain.AsSpan(Offset(340, 70), 4)) && Is(composed, Offset(340, 90), ink),
                $"erased {composed[Offset(340, 70) + 2]},{composed[Offset(340, 70) + 1]},{composed[Offset(340, 70)]}, beside it {composed[Offset(340, 90) + 2]},{composed[Offset(340, 90) + 1]},{composed[Offset(340, 90)]}");

            // A text is opened again by a double click with the text tool.
            session.Press(ToolbarButton.Text);
            editor.AddText("self-test", At(60, 340), editor.FontPx(session.PrimaryScale));
            editor.Deselect();
            int withText = editor.Document.Items.Count;
            session.OnLeftDoubleClick(At(70, 350));
            bool typing = window.TypedText == "self-test";
            session.CommitText();
            Check("a double click with the text tool opens a text for typing again",
                typing && editor.Document.Items.Count == withText && editor.Document.Items[^1].Text == "self-test", $"typing {typing}, {editor.Document.Items.Count - withText} added");

            // Space hides the toolbar and brings it back.
            session.OnKeyDown(VIRTUAL_KEY.VK_SPACE, 0);
            bool hidden = session.ToolbarLayout is null;
            session.OnKeyUp(VIRTUAL_KEY.VK_SPACE);
            session.OnKeyDown(VIRTUAL_KEY.VK_SPACE, 0);
            session.OnKeyUp(VIRTUAL_KEY.VK_SPACE);
            Check("Space hides the toolbar and shows it again", hidden && session.ToolbarLayout is not null);

            // F5 freezes the screen anew and keeps the work.
            int count = editor.Document.Items.Count;
            var oldFrame = session.Frame;
            bool refreshed = session.Refresh();
            Pump(150);
            Check("F5 takes a new frame and keeps the selection and the annotations",
                refreshed && session.IsActive && !ReferenceEquals(session.Frame, oldFrame) && session.Model.Selection == selection && session.Editor!.Document.Items.Count == count,
                $"refreshed {refreshed}, active {session.IsActive}, new frame {!ReferenceEquals(session.Frame, oldFrame)}, selection {session.Model.Selection}, {session.Editor!.Document.Items.Count} of {count} annotations");

            // 12. The annotations go into the capture record and come back with a replay.
            SnipHistory.Directory = snips;
            string expected = AnnotationJson.Write(editor.Document.Items, new PointF2(selection.Left, selection.Top));
            var pin = session.PinSelection();
            Pump(50);
            PinWindow.DestroyAll();
            PinStore.Flush();
            string[] stored = Directory.Exists(snips) ? Directory.GetFiles(snips, "*.json") : [];
            var read = stored.Length == 1 ? AnnotationJson.Read(File.ReadAllText(stored[0]), default) : null;
            Check("the record holds the annotations in the shared format, measured from the selection's corner",
                pin is not null && read is not null && read.Count == count && File.ReadAllText(stored[0]) == expected &&
                read.Any(a => a.Kind == AnnotationKind.Rectangle && a.Points[0] == new PointF2(41, 40)),
                $"{stored.Length} files, {read?.Count} annotations");

            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.OnKeyDown(0, ScanComma);
            Pump(100);
            var replayed = session.Editor!;
            Check("a replayed capture shows its annotations where they were",
                session.Model!.Selection == selection && replayed.Document.Items.Count == count &&
                replayed.Document.Items.Select(a => (a.Kind, a.Points[0])).SequenceEqual(editor.Document.Items.Select(a => (a.Kind, a.Points[0]))),
                $"{replayed.Document.Items.Count} annotations");
            window = session.WindowAt(At(0, 0));
            session.Press(ToolbarButton.Rectangle);
            Drag(At(41, 100), At(141, 150));
            Check("and they can be changed", replayed.Document.Items.Count == count && replayed.Document.Items.First(a => a.Kind == AnnotationKind.Rectangle).Points[0] == new PointF2(141, 90).Plus(selection));
            session.Cancel("self-test");
            Pump(50);
            SnipHistory.Directory = null;

            // 13. Space carries the selection while it is being drawn; cross lines; key hints; presets.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            window = session.WindowAt(At(0, 0));
            session.OnMouseMove(At(0, 0));
            session.OnLeftDown(window, At(0, 0));
            session.OnMouseMove(At(200, 100));
            session.OnKeyDown(VIRTUAL_KEY.VK_SPACE, 0);
            session.OnMouseMove(At(250, 130));
            var carried = session.Model!.Selection;
            session.OnKeyUp(VIRTUAL_KEY.VK_SPACE);
            session.OnMouseMove(At(300, 180));
            session.OnLeftUp(At(300, 180));
            Check("Space held while drawing the selection moves it, and letting go resizes again",
                carried == new RectI(selection.X + 50, selection.Y + 30, 201, 101) && session.Model.Selection == new RectI(selection.X + 50, selection.Y + 30, 251, 151),
                $"{carried} then {session.Model.Selection}");

            session.OnAltKey(true);
            session.OnAltKey(false);
            bool linesOn = session.CrossLines && !session.MagnifierVisible;
            Pump(150);
            SaveScreen(Path.Combine(directory, "cross-lines-hints.png"), bounds, out _);
            session.OnAltKey(true);
            session.OnAltCombination(0);
            session.OnAltKey(false);
            bool stillOn = session.CrossLines;
            session.OnAltKey(true);
            session.OnAltKey(false);
            Check("tapping Alt switches the cross lines on and off; Alt with another key does not", linesOn && stillOn && !session.CrossLines, $"on {linesOn}, kept {stillOn}, off {!session.CrossLines}");
            settings.CrossLinesDisabled = true;
            session.ToggleCrossLines();
            Check("the cross lines can be turned off for good", !session.CrossLines);
            settings.CrossLinesDisabled = false;

            session.InvalidateAll();
            Pump(150);
            bool clear = session.KeyTips is { } tips && session.SizeLabel is { } size && tips.Intersect(size).IsEmpty && tips.Intersect(session.ToolbarLayout!.Bar).IsEmpty;
            Check("the key hints are shown and cover neither the size label nor the toolbar", clear, $"hints {session.KeyTips}, label {session.SizeLabel}");
            // A selection in the corner where the hints would go: they move.
            var monitor = session.MonitorAt(At(0, 0)).Bounds;
            session.Model.Select(new RectI(monitor.Left + 20, monitor.Bottom - 240, 300, 140));
            session.OnMouseMove(new PointI(monitor.Left + 100, monitor.Bottom - 150));
            session.InvalidateAll();
            Pump(150);
            Check("the key hints step aside for the size label, the toolbar and the pointer",
                session.KeyTips is { } aside && session.SizeLabel is { } corner && aside.Intersect(corner).IsEmpty && aside.Intersect(session.ToolbarLayout!.Bar).IsEmpty && !aside.Contains(session.Cursor),
                $"hints {session.KeyTips}, label {session.SizeLabel}");
            settings.ShowKeyTips = false;
            session.InvalidateAll();
            Pump(150);
            Check("the key hints can be turned off", session.KeyTips is null);
            settings.ShowKeyTips = true;

            session.Model.Select(selection);
            session.SavePreset(" self-test ");
            session.ApplyPreset(new RegionPreset("wide", 320, 200));
            bool applied = session.Model.Selection == new RectI(selection.X, selection.Y, 320, 200);
            session.ApplyPreset(new RegionPreset("huge", 100000, 100000));
            Check("a region preset is saved under its name and gives the selection its size, kept on the screens",
                settings.RegionPresets.Any(p => p is { Name: "self-test", Width: 600, Height: 400 }) && applied && session.Model.Selection == bounds,
                $"applied {applied}, {session.Model.Selection}");
            // The box that asks for a preset's name.
            window.StartNameInput(At(0, 0), "600 × 400");
            bool asking = window.IsNameInput && window.TypedText == "600 × 400";
            var named = window.EndTextInput();
            Check("the name of a preset is asked for in a one-line box that suggests the size", asking && named?.Text == "600 × 400" && !window.IsNameInput);
            session.RemovePreset("self-test");
            Check("and can be removed", settings.RegionPresets.All(p => p.Name != "self-test"));
            session.Cancel("self-test");
            Pump(50);

            // 14. Interface elements: a window of our own with a button in it.
            RunElementCheck(session, bounds, report, check);

            // 15. The whiteboard.
            AnnotationEditor.Styles[AnnotationKind.Pen] = ToolStyle.Default(AnnotationKind.Pen);
            Check("the whiteboard opens", session.StartWhiteboard());
            Pump(150);
            var board = session.Editor!;
            Check("it is white all over, with the pen selected and the toolbar hidden",
                session.IsWhiteboard && board.Tool == AnnotationKind.Pen && session.ToolbarLayout is null && session.Model!.Selection == bounds && !session.MagnifierVisible);
            window = session.WindowAt(At(0, 0));
            Drag(At(100, 100), At(300, 100));
            Pump(150);
            SaveScreen(Path.Combine(directory, "whiteboard.png"), bounds, out byte[] boardScreen);
            int Screen(PointI p) => ((p.Y - bounds.Top) * bounds.Width + (p.X - bounds.Left)) * 4;
            Check("a stroke is drawn on the white screen",
                Is(boardScreen, Screen(At(200, 100)), board.Color) && Is(boardScreen, Screen(At(200, 200)), 0xFFFFFF) && Is(boardScreen, Screen(new PointI(bounds.Left + 5, bounds.Top + 5)), 0xFFFFFF),
                $"stroke {boardScreen[Screen(At(200, 100)) + 2]},{boardScreen[Screen(At(200, 100)) + 1]},{boardScreen[Screen(At(200, 100))]}");
            session.OnKeyDown(VIRTUAL_KEY.VK_SPACE, 0);
            session.OnKeyUp(VIRTUAL_KEY.VK_SPACE);
            Check("Space shows the toolbar", session.ToolbarLayout is not null);
            session.OnRightClick();
            session.OnRightClick();
            session.OnKeyDown(VIRTUAL_KEY.VK_ESCAPE, 0);
            bool stays = session.IsActive && session.Message is not null;
            session.OnKeyDown(VIRTUAL_KEY.VK_ESCAPE, 0);
            Check("a right click does not leave it, one Esc only says how, the second leaves", stays && !session.IsActive, $"stays {stays}, active {session.IsActive}");
            Pump(50);

            // 16. The tools' styles are kept between runs.
            string stylesFile = Path.Combine(directory, "toolstyles.json");
            File.Delete(stylesFile);
            AnnotationEditor.StylesFile = stylesFile;
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            session.Press(ToolbarButton.Arrow);
            session.Editor!.SetColor(0x123456);
            session.Editor.StepSize(4);
            session.Cancel("self-test");
            Pump(50);
            AnnotationEditor.StylesFile = stylesFile;
            var kept = AnnotationEditor.Styles[AnnotationKind.Arrow];
            Check("each tool's colour and size are saved when the capture ends and read back",
                File.Exists(stylesFile) && kept.Color == 0x123456 && kept.LineWidth == ToolStyle.Default(AnnotationKind.Arrow).LineWidth + 4 &&
                AnnotationEditor.Styles[AnnotationKind.Rectangle] == ToolStyle.Default(AnnotationKind.Rectangle),
                $"{kept.Color:X6}, {kept.LineWidth}");
        }
        finally
        {
            if (session.IsActive) session.Cancel("self-test");
            SnipHistory.Directory = null;
            AnnotationEditor.StylesFile = null;
            settings.RegionPresets = presetsBefore;
            settings.ShowKeyTips = true;
            settings.CrossLinesDisabled = false;
            PinWindow.DestroyAll();
            Pump(50);
        }
    }

    /// <summary>
    /// Shows a small window of our own with a button in it and checks that, with element
    /// detection on, the button and not the whole window is offered as the region.
    /// </summary>
    private static void RunElementCheck(CaptureSession session, RectI bounds, StringBuilder report, Action<string, bool, string> check)
    {
        var area = new RectI(bounds.Left + 120, bounds.Top + 120, 360, 240);
        var host = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOPMOST, "STATIC", "ScreenShotX self-test",
            WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_BORDER, area.X, area.Y, area.Width, area.Height, default, default, default, null);
        var button = PInvoke.CreateWindowEx(0, "BUTTON", "OK", WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE, 60, 80, 140, 48, host, default, default, null);
        try
        {
            if (host.IsNull || button.IsNull)
            {
                check("a window with a button for the element check", false, "could not be created");
                return;
            }
            Pump(300);
            PInvoke.GetWindowRect(button, out var r);
            var expected = RectI.FromEdges(r.left, r.top, r.right, r.bottom);
            var inside = new PointI(expected.X + expected.Width / 2, expected.Y + expected.Height / 2);

            bool before = AppSettings.Current.DetectElements;
            AppSettings.Current.DetectElements = false;
            check("capture starts", session.Start(Stopwatch.GetTimestamp()), "");
            session.OnMouseMove(inside);
            var asWindow = session.Model!.Hover;
            bool windowsOnly = !session.ElementMode;
            session.OnKeyDown(VIRTUAL_KEY.VK_TAB, 0);
            session.OnMouseMove(inside);
            long start = Stopwatch.GetTimestamp();
            // The pointer is set again each round: the real mouse may be anywhere and says so now and then.
            while (session.Model.Hover != expected && Stopwatch.GetElapsedTime(start).TotalMilliseconds < 3000)
            {
                Pump(20);
                session.OnMouseMove(inside);
            }
            double waited = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            check("Tab switches to interface elements: the button under the pointer is offered, not its window",
                windowsOnly && session.ElementMode && asWindow == area && session.Model.Hover == expected,
                $"window {asWindow}, element {session.Model.Hover} after {waited:0} ms, expected {expected}");
            // Off the button the window is offered again.
            session.OnMouseMove(new PointI(area.X + 20, area.Y + 20));
            Pump(300);
            session.OnMouseMove(new PointI(area.X + 20, area.Y + 20));
            check("away from any element the window is offered", session.Model.Hover == area, $"{session.Model.Hover}");
            session.OnKeyDown(VIRTUAL_KEY.VK_TAB, 0);
            session.OnMouseMove(inside);
            Pump(300);
            session.OnMouseMove(inside);
            check("Tab again goes back to windows only", !session.ElementMode && session.Model.Hover == area, $"{session.Model.Hover}");
            session.Cancel("self-test");
            Pump(50);

            AppSettings.Current.DetectElements = true;
            check("capture starts", session.Start(Stopwatch.GetTimestamp()), "");
            check("the setting decides which of the two a capture starts with", session.ElementMode, "");
            session.Cancel("self-test");
            AppSettings.Current.DetectElements = before;
            Pump(50);
        }
        finally
        {
            if (!host.IsNull) PInvoke.DestroyWindow(host);
            Pump(50);
        }
    }

    /// <summary>
    /// Text recognition, printing up to the page, the toolbar's labels and new controls, brush
    /// and rectangle modes, text styles, the selection's proportions, the whiteboard's options
    /// and the settings that used to be ignored.
    /// </summary>
    private static void RunCaptureTools(string directory, RectI bounds, RectI selection, bool testClipboard, StringBuilder report, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        PointI At(int dx, int dy) => new(selection.X + dx, selection.Y + dy);
        bool Is(byte[] image, int offset, uint rgb) => image[offset] == (rgb & 0xFF) && image[offset + 1] == ((rgb >> 8) & 0xFF) && image[offset + 2] == ((rgb >> 16) & 0xFF);
        int In(int dx, int dy) => (dy * selection.Width + dx) * 4;
        const int ScanC = 0x2E;

        var session = new CaptureSession();
        session.Prepare();
        Pump(100);
        var before = AppSettings.Current.Clone();
        bool hints = PinHint.Enabled, silent = Dialogs.Silent;
        PinHint.Enabled = false;
        Dialogs.Silent = true;
        AnnotationEditor.StylesFile = null;
        void WaitForOcr()
        {
            long start = Stopwatch.GetTimestamp();
            while (session.OcrPending && Stopwatch.GetElapsedTime(start).TotalSeconds < 30) Pump(50);
        }

        try
        {
            // 17. Text recognition: a picture with known text, made here.
            const int textWidth = 640, textHeight = 160;
            byte[] textPicture, blank = new byte[textWidth * textHeight * 4];
            Array.Fill(blank, (byte)0xFF);
            using (var canvas = Frame.Create(new RectI(0, 0, textWidth, textHeight)))
            {
                new Span<byte>(canvas.Pixels, canvas.Stride * canvas.Height).Fill(0xFF);
                var font = PInvoke.CreateFont(-56, 0, 0, 0, 400, 0, 0, 0, FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS,
                    FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS, FONT_QUALITY.ANTIALIASED_QUALITY, 0, "Segoe UI");
                var old = PInvoke.SelectObject(canvas.DC, font);
                PInvoke.SetBkMode(canvas.DC, BACKGROUND_MODE.TRANSPARENT);
                var where = new RECT { left = 30, top = 40, right = textWidth, bottom = textHeight };
                fixed (char* t = "Capture 2468 test")
                    PInvoke.DrawText(canvas.DC, t, 17, &where, DRAW_TEXT_FORMAT.DT_NOPREFIX | DRAW_TEXT_FORMAT.DT_SINGLELINE);
                PInvoke.SelectObject(canvas.DC, old);
                PInvoke.DeleteObject(font);
                PInvoke.GdiFlush();
                textPicture = canvas.CopyOpaque(canvas.Bounds);
            }
            ImageCodec.Save(Path.Combine(directory, "ocr-input.png"), textPicture, textWidth, textHeight);

            bool language = false;
            var asking = new Thread(() => language = TextRecognizer.HasLanguage());
            asking.Start();
            asking.Join(20000);
            report.AppendLine($"Text recognition: a recognition language is {(language ? "installed" : "NOT installed")}");

            OcrResult? direct = null;
            TextRecognizer.RecognizeInBackground(textPicture, textWidth, textHeight, r => direct = r);
            long began = Stopwatch.GetTimestamp();
            while (direct is null && Stopwatch.GetElapsedTime(began).TotalSeconds < 30) Pump(50);
            report.AppendLine($"Text recognition: {direct?.Outcome} \"{direct?.Text}\"");
            Check("the text in a picture is recognized on this machine",
                direct is { } got && (language ? got.Outcome == OcrOutcome.Text && got.Text.Contains("2468") && got.Text.Contains("Capture", StringComparison.OrdinalIgnoreCase) : got.Outcome == OcrOutcome.NoLanguage),
                $"{direct?.Outcome} \"{direct?.Text}\"");

            // The same text with a QR code below it, then the code alone.
            string[] symbol =
            [
                "#######.##..#.#######",
                "#.....#..#.##.#.....#",
                "#.###.#..#..#.#.###.#",
                "#.###.#.##.#..#.###.#",
                "#.###.#.##.##.#.###.#",
                "#.....#.##..#.#.....#",
                "#######.#.#.#.#######",
                "........#.#..........",
                "#...#.#####.######..#",
                "####....###.#..##..##",
                ".###..#..#..#.##....#",
                "#...##...#.##...#####",
                "##.#####.#.#.#.#.##..",
                "........###.####...##",
                "#######.##.#.#..####.",
                "#.....#....#.#.####..",
                "#.###.#.##..#..##..#.",
                "#.###.#..##.##..#.###",
                "#.###.#..###......#..",
                "#.....#...#.#.#.....#",
                "#######.#....###...##",
            ];
            const string symbolText = "SCREENSHOTX 2468";
            byte[] WithCode(byte[] above)
            {
                const int module = 5;
                var picture = new byte[textWidth * (textHeight + 150) * 4];
                Array.Fill(picture, (byte)0xFF);
                above.CopyTo(picture, 0);
                for (int y = 0; y < symbol.Length * module; y++)
                for (int x = 0; x < symbol.Length * module; x++)
                    if (symbol[y / module][x / module] == '#') picture.AsSpan(((textHeight + 10 + y) * textWidth + 60 + x) * 4, 3).Clear();
                return picture;
            }
            OcrResult both = default, only = default;
            var reading = new Thread(() =>
            {
                both = TextRecognizer.Recognize(WithCode(textPicture), textWidth, textHeight + 150);
                only = TextRecognizer.Recognize(WithCode(blank), textWidth, textHeight + 150);
            });
            reading.Start();
            reading.Join(30000);
            Check("a QR code in the picture is read as well, after the text and without its pattern taken for letters",
                both.Outcome == OcrOutcome.Text && !both.CodesOnly == language && both.Text == (language ? direct?.Text + "\n" : "") + symbolText, $"\"{both.Text}\"");
            Check("a QR code alone is read, whatever languages are installed", only == new OcrResult(OcrOutcome.Text, symbolText, CodesOnly: true), $"{only}");

            // A picture too tall for the recognizer in one piece, as a scrolling capture can be.
            const int copies = 70;
            var tall = new byte[textPicture.Length * copies];
            for (int i = 0; i < copies; i++) textPicture.CopyTo(tall, i * textPicture.Length);
            OcrResult lines = default;
            reading = new Thread(() => lines = TextRecognizer.Recognize(tall, textWidth, textHeight * copies));
            reading.Start();
            reading.Join(60000);
            int readLines = lines.Text?.Split('\n').Count(l => l == direct?.Text) ?? 0;
            Check("a very tall picture is read to its end, no line lost or cut at a joint", !language || readLines == copies, $"{readLines} of {copies} lines in {textHeight * copies} rows");

            if (testClipboard)
            {
                const string clipboardBefore = "ScreenShotX self-test: before recognition";
                ClipboardText.Set(default, clipboardBefore);
                session.Recognize(textPicture, textWidth, textHeight);
                Check("recognition runs in the background and says so meanwhile", session.OcrPending && PinHint.LastText == Strings.OcrWorking);
                WaitForOcr();
                var found = session.LastOcr;
                string? copied = ClipboardText.TryGet(default);
                if (language)
                {
                    Check("the recognized text is copied, and a message says how much",
                        found is { Outcome: OcrOutcome.Text } && copied == found.Value.Text && PinHint.LastText == string.Format(Strings.OcrCopied, found.Value.Text.Length),
                        $"{found?.Outcome} \"{found?.Text}\", clipboard \"{copied}\", {PinHint.LastText}");
                }
                else
                {
                    Check("without a recognition language the message says so and the clipboard is left alone",
                        found is { Outcome: OcrOutcome.NoLanguage } && PinHint.LastText == Strings.OcrNoLanguage && copied == clipboardBefore, $"{found?.Outcome}, {PinHint.LastText}");
                }

                ClipboardText.Set(default, clipboardBefore);
                session.Recognize(blank, textWidth, textHeight);
                WaitForOcr();
                Check("when no text is found the clipboard is left alone and a message says so",
                    session.LastOcr is { Outcome: OcrOutcome.Nothing or OcrOutcome.NoLanguage } && ClipboardText.TryGet(default) == clipboardBefore &&
                    PinHint.LastText == (language ? Strings.OcrNothing : Strings.OcrNoLanguage), $"{session.LastOcr?.Outcome}, {PinHint.LastText}");
            }

            // The toolbar button ends the capture and recognizes its selection.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            session.InvalidateAll();
            Pump(100);
            int ocrIndex = Array.IndexOf(AnnotationEditor.Buttons, ToolbarButton.Ocr);
            Check("the toolbar has a text recognition button after cancel",
                ocrIndex == Array.IndexOf(AnnotationEditor.Buttons, ToolbarButton.Cancel) + 1 &&
                session.ToolbarLayout!.Buttons.Length == AnnotationEditor.Buttons.Length);
            if (testClipboard)
            {
                session.Press(ToolbarButton.Ocr);
                bool ended = !session.IsActive && session.OcrPending;
                WaitForOcr();
                Check("its button ends the capture and recognizes the selection", ended && !session.OcrPending && session.LastOcr is not null, $"{session.LastOcr?.Outcome}");
            }
            else session.Cancel("self-test");
            Pump(50);

            // 18. Printing, up to the page: a device context in memory stands in for the printer.
            using (var page = Frame.Create(new RectI(0, 0, 400, 300)))
            {
                new Span<byte>(page.Pixels, page.Stride * page.Height).Fill(0xFF);
                var red = new byte[200 * 100 * 4];
                for (int i = 0; i < red.Length; i += 4) (red[i], red[i + 1], red[i + 2], red[i + 3]) = (0, 0, 255, 255);
                var place = Printing.Render(page.DC, red, 200, 100, 1f, 400, 300, 96, 96);
                PInvoke.GdiFlush();
                byte[] printed = page.CopyOpaque(page.Bounds);
                int Page(int x, int y) => (y * 400 + x) * 4;
                Check("a picture smaller than the page is printed at its natural size in the middle",
                    place == new RectI(100, 100, 200, 100) && Is(printed, Page(100, 100), 0xFF0000) && Is(printed, Page(299, 199), 0xFF0000) &&
                    Is(printed, Page(99, 150), 0xFFFFFF) && Is(printed, Page(300, 150), 0xFFFFFF) && Is(printed, Page(200, 99), 0xFFFFFF) && Is(printed, Page(200, 200), 0xFFFFFF), $"{place}");

                new Span<byte>(page.Pixels, page.Stride * page.Height).Fill(0xFF);
                var green = new byte[800 * 800 * 4];
                for (int i = 0; i < green.Length; i += 4) (green[i], green[i + 1], green[i + 2], green[i + 3]) = (0, 255, 0, 255);
                // From a 200 % screen: 800 pixels are 400 logical units, still more than the page is high.
                place = Printing.Render(page.DC, green, 800, 800, 2f, 400, 300, 96, 96);
                PInvoke.GdiFlush();
                printed = page.CopyOpaque(page.Bounds);
                Check("a larger picture is made to fit, keeping its proportions",
                    place == new RectI(50, 0, 300, 300) && Is(printed, Page(200, 150), 0x00FF00) && Is(printed, Page(52, 2), 0x00FF00) && Is(printed, Page(347, 297), 0x00FF00) &&
                    Is(printed, Page(48, 150), 0xFFFFFF) && Is(printed, Page(351, 150), 0xFFFFFF), $"{place}");
            }
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            Dialogs.Shown.Clear();
            session.PrintSelection();
            Check("printing asks for a printer first, and giving up there returns to the capture",
                Dialogs.Shown.Contains("print dialog") && session.IsActive && session.Model.Selection == selection);

            // 19. The toolbar: the button under the pointer, its label, the size of mosaic and blur.
            var editor = session.Editor!;
            var window = session.WindowAt(At(0, 0));
            session.InvalidateAll();
            Pump(100);
            byte[] plain = session.Frame!.CopyOpaque(selection);
            void Drag(PointI from, PointI to)
            {
                session.OnLeftDown(window, from);
                session.OnMouseMove(new PointI((from.X + to.X) / 2, (from.Y + to.Y) / 2));
                session.OnMouseMove(to);
                session.OnLeftUp(to);
            }
            PointI Centre(RectI r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
            var layout = session.ToolbarLayout!;
            int save = Array.IndexOf(AnnotationEditor.Buttons, ToolbarButton.Save);
            session.OnMouseMove(Centre(layout.Buttons[save]));
            bool hovered = session.HoverButton == save && session.TooltipText is null;
            session.ShowTooltipNow();
            Pump(100);
            SaveScreen(Path.Combine(directory, "toolbar-tooltip.png"), bounds, out _);
            Check("the button under the pointer is marked, and after a moment labelled with its name and shortcut",
                hovered && session.TooltipText == Strings.ToolbarTip(ToolbarButton.Save) && session.TooltipText.Contains("Ctrl+S") && session.TooltipText.Contains("Shift"), $"{session.TooltipText}");
            session.OnMouseMove(At(selection.Width / 2, selection.Height / 2));
            Check("the label goes when the pointer leaves the toolbar", session.HoverButton == -1 && session.TooltipText is null);
            Check("every button has a label", AnnotationEditor.Buttons.All(b => Strings.ToolbarTip(b).Length > 0));

            float scale = session.MonitorAt(At(0, 0)).Scale;
            AnnotationEditor.Styles[AnnotationKind.Mosaic] = ToolStyle.Default(AnnotationKind.Mosaic);
            AnnotationEditor.Styles[AnnotationKind.Blur] = ToolStyle.Default(AnnotationKind.Blur);
            session.Press(ToolbarButton.Mosaic);
            bool strengthShown = editor.SizeKind == SizeKind.Strength && editor.StrokeDip == ToolStyle.DefaultStrength;
            editor.StepSize(8);
            Drag(At(20, 20), At(140, 100));
            var coarse = editor.Document.Items[^1];
            editor.StepSize(-14);
            Drag(At(160, 20), At(280, 100));
            var fine = editor.Document.Items[^1];
            Check("the size of the mosaic tool is its strength, and each mosaic keeps the strength it was drawn with",
                strengthShown && coarse.Strength == MathF.Round(20 * scale) && fine.Strength == MathF.Round(6 * scale) && editor.NeededSources().Count == 2 &&
                AnnotationEditor.Styles[AnnotationKind.Mosaic].Strength == 6, $"{coarse.Strength}, {fine.Strength}, {editor.NeededSources().Count} sources");
            layout = session.ToolbarLayout!;
            session.OnMouseMove(Centre(layout.Options[editor.Options.ToList().IndexOf(ToolOption.SizeValue)]));
            session.ShowTooltipNow();
            Check("the label of the size says what it is", session.TooltipText == string.Format(Strings.TipStrength, "6"), $"{session.TooltipText}");
            session.OnMouseMove(At(selection.Width / 2, selection.Height / 2));

            // 20. Brush and rectangle modes.
            session.PressOption(ToolOption.Mode, window);
            bool brush = editor.ToolIsStroke && editor.SizeKind == SizeKind.LineWidth;
            Drag(At(20, 130), At(140, 130));
            var mosaicStroke = editor.Document.Items[^1];
            session.PressOption(ToolOption.Mode, window);
            Check("mosaic can be brushed on: the mode cell switches between rectangle and brush",
                brush && AnnotationGeometry.IsStroke(mosaicStroke) && mosaicStroke.Points.Count >= 3 && mosaicStroke.Form == AnnotationForm.Stroke && !editor.ToolIsStroke &&
                AnnotationEditor.Styles[AnnotationKind.Mosaic].Form == AnnotationForm.Auto, $"{mosaicStroke.Form}, {mosaicStroke.Points.Count} points");

            AnnotationEditor.Styles[AnnotationKind.Rectangle] = ToolStyle.Default(AnnotationKind.Rectangle) with { Filled = true, Color = 0xE53935 };
            AnnotationEditor.Styles[AnnotationKind.Eraser] = ToolStyle.Default(AnnotationKind.Eraser);
            AnnotationEditor.Styles[AnnotationKind.Marker] = ToolStyle.Default(AnnotationKind.Marker);
            session.Press(ToolbarButton.Rectangle);
            Drag(At(300, 20), At(420, 140));
            session.Press(ToolbarButton.Eraser);
            session.PressOption(ToolOption.Mode, window);
            Drag(At(340, 60), At(380, 100));
            var erased = editor.Document.Items[^1];
            session.Press(ToolbarButton.Marker);
            session.PressOption(ToolOption.Mode, window);
            Drag(At(300, 160), At(420, 220));
            var markerBox = editor.Document.Items[^1];
            session.OnRightClick();
            byte[] composed = editor.Compose(session.Frame!, selection, session.PrimaryScale);
            Check("the eraser in rectangle mode clears a box, the marker in rectangle mode tints one",
                erased.Form == AnnotationForm.Box && erased.Points.Count == 2 && markerBox.Form == AnnotationForm.Box &&
                Is(composed, In(310, 30), 0xE53935) && composed.AsSpan(In(360, 80), 3).SequenceEqual(plain.AsSpan(In(360, 80), 3)) &&
                !composed.AsSpan(In(360, 190), 3).SequenceEqual(plain.AsSpan(In(360, 190), 3)) && composed.AsSpan(In(360, 240), 3).SequenceEqual(plain.AsSpan(In(360, 240), 3)),
                $"{erased.Form}, {markerBox.Form}");
            string written = AnnotationJson.Write(editor.Document.Items, new PointF2(selection.Left, selection.Top));
            var reread = AnnotationJson.Read(written, new PointF2(selection.Left, selection.Top));
            Check("the modes are kept in the annotation data", written.Contains("\"mode\"") && reread is not null && reread.Count == editor.Document.Items.Count &&
                reread.Select(a => a.Form).SequenceEqual(editor.Document.Items.Select(a => a.Form)));

            // 21. Strokes: picked up, moved, made larger; drawn as a curve.
            AnnotationEditor.Styles[AnnotationKind.Pen] = ToolStyle.Default(AnnotationKind.Pen) with { Color = 0x1E88E5, LineWidth = 4 };
            session.Press(ToolbarButton.Pen);
            session.OnLeftDown(window, At(40, 260));
            foreach (var (dx, dy) in ((int, int)[])[(60, 300), (80, 260), (100, 300), (120, 260)]) session.OnMouseMove(At(dx, dy));
            session.OnLeftUp(At(120, 260));
            var stroke = editor.Document.Items[^1];
            bool notByPlainPress = editor.GripAt(At(50, 280)) is null && editor.SelectedId is null;
            bool taken = editor.BeginEdit(At(50, 280), any: true);
            editor.DragEdit(At(80, 290), false);
            editor.EndEdit();
            var moved = editor.Document.Find(stroke.Id)!;
            Check("with Ctrl a stroke is picked up and moved; a plain press with the pen still draws",
                notByPlainPress && taken && editor.SelectedId == stroke.Id && moved.Points[0] == new PointF2(stroke.Points[0].X + 30, stroke.Points[0].Y + 10) && moved.Points.Count == stroke.Points.Count);
            var (bl, bt, br, bb) = AnnotationGeometry.Bounds(moved);
            bool scaled = editor.ScaleSelected(2);
            var (sl, st, sr, sb) = AnnotationGeometry.Bounds(editor.Document.Find(stroke.Id)!);
            Check("the wheel with Shift makes the annotation picked up larger about its middle",
                scaled && MathF.Abs((sr - sl) - (br - bl) * 1.21f) < 0.5f && MathF.Abs((sl + sr) - (bl + br)) < 0.5f && MathF.Abs((st + sb) - (bt + bb)) < 0.5f, $"{br - bl} -> {sr - sl}");
            editor.Undo();
            editor.Undo();
            editor.Deselect();
            composed = editor.Compose(session.Frame!, selection, session.PrimaryScale);
            // The pen turned sharply at (60,300); the curve cuts that corner, so the corner itself is left bare.
            Check("a pen stroke is drawn as a smooth curve through its points",
                composed.AsSpan(In(60, 300), 3).SequenceEqual(plain.AsSpan(In(60, 300), 3)) && Is(composed, In(70, 280), 0x1E88E5) && Is(composed, In(90, 280), 0x1E88E5),
                $"corner {composed[In(60, 300) + 2]},{composed[In(60, 300) + 1]},{composed[In(60, 300)]}");

            // 22. Opacity, Alt+C.
            layout = session.ToolbarLayout!;
            int opacityCell = editor.Options.ToList().IndexOf(ToolOption.Opacity);
            var (trackLeft, trackRight) = CaptureSession.OpacityTrack(layout.Options[opacityCell]);
            var middle = new PointI((trackLeft + trackRight) / 2, layout.Options[opacityCell].Y + layout.Options[opacityCell].Height / 2);
            session.OnLeftDown(window, middle);
            bool half = MathF.Abs(editor.Style.Opacity - 0.5f) < 0.051f;
            session.OnMouseMove(new PointI(trackLeft - 50, middle.Y));
            bool least = editor.Style.Opacity == ToolStyle.MinOpacity;
            session.OnMouseMove(new PointI(trackRight + 50, middle.Y));
            session.OnLeftUp(new PointI(trackRight + 50, middle.Y));
            Check("the opacity slider is three cells wide and follows the pointer while it is held",
                layout.Options[opacityCell].Width == layout.Options[0].Width * 3 && half && least && editor.Style.Opacity == 1f, $"{editor.Style.Opacity}");
            session.OnMouseMove(At(305, 25));
            bool used = session.OnAltCombination(ScanC);
            Check("Alt+C gives the tool the colour under the pointer", used && editor.Color == session.ColorAt(At(305, 25)) && !session.OnAltCombination(0x2D), $"{editor.Color:X6}");

            // 23. Text styles.
            AnnotationEditor.Styles[AnnotationKind.Text] = ToolStyle.Default(AnnotationKind.Text) with { Color = 0x000000 };
            session.Press(ToolbarButton.Text);
            editor.AddText("Style", At(440, 30), 28);
            var regular = editor.Document.Items[^1];
            session.PressOption(ToolOption.Bold, window);
            session.PressOption(ToolOption.Italic, window);
            session.PressOption(ToolOption.Outline, window);
            var styled = editor.Document.Find(regular.Id)!;
            Dialogs.Shown.Clear();
            session.PressOption(ToolOption.Font, window);
            bool asked = Dialogs.Shown.Contains("font dialog");
            editor.SetFont("Consolas", true, false);
            var refonted = editor.Document.Find(regular.Id)!;
            Check("bold, italic and outline are options of the text tool, and the text picked up follows them",
                styled is { Bold: true, Italic: true, Outline: true } && !regular.Bold && AnnotationRenderer.MeasureText(styled).Width > AnnotationRenderer.MeasureText(regular).Width,
                $"{AnnotationRenderer.MeasureText(regular).Width} -> {AnnotationRenderer.MeasureText(styled).Width}");
            Check("the font comes from the system's font dialog",
                asked && refonted is { FontName: "Consolas", Bold: true, Italic: false } && AnnotationEditor.Styles[AnnotationKind.Text].FontName == "Consolas" &&
                AnnotationRenderer.MeasureText(refonted).Width != AnnotationRenderer.MeasureText(styled).Width);
            editor.Deselect();
            composed = editor.Compose(session.Frame!, selection, session.PrimaryScale);
            int dark = 0, light = 0;
            for (int y = 30; y < 70; y++)
            for (int x = 440; x < 540; x++)
            {
                if (Is(composed, In(x, y), 0x000000)) dark++;
                if (Is(composed, In(x, y), 0xFFFFFF)) light++;
            }
            Check("outlined text is drawn with a contrasting edge", dark > 40 && light > 40, $"{dark} black, {light} white pixels");
            Pump(100);
            SaveScreen(Path.Combine(directory, "capture-tools.png"), bounds, out _);
            session.OnRightClick();

            // 24. The selection's size and proportions.
            Check("a typed size is applied from the selection's corner", session.ApplyTypedSize("320 x 200") && session.Model.Selection == new RectI(selection.X, selection.Y, 320, 200), $"{session.Model.Selection}");
            Check("anything else is turned down with a notice", !session.ApplyTypedSize("wide") && session.Message == Strings.NoticeBadSize && session.Model.Selection!.Value.Width == 320);
            session.SetRatio(1);
            bool square = session.Model.Selection == new RectI(selection.X, selection.Y, 320, 320);
            session.Model.MoveEdge(HitZone.Right, -20);
            Check("fixed proportions reshape the selection and hold while it is resized", square && session.Model.Selection == new RectI(selection.X, selection.Y, 300, 300), $"{session.Model.Selection}");
            session.SetRatio(null);
            session.Model.Select(selection);

            // 25. Settings that used to be ignored.
            var settings = AppSettings.Current;
            settings.ShowKeyTips = false;
            settings.SelectionBorderWidth = 8;
            settings.ShowAnchors = false;
            session.InvalidateAll();
            Pump(100);
            SaveScreen(Path.Combine(directory, "border-wide.png"), bounds, out byte[] wide);
            int Screen(int x, int y) => ((y - bounds.Top) * bounds.Width + (x - bounds.Left)) * 4;
            int outer = Math.Max(2, (int)(8 * scale) - 2), midY = selection.Y + selection.Height / 3;
            bool wideBorder = Is(wide, Screen(selection.X - outer, midY), Theme.Accent) && Is(wide, Screen(selection.X - 1, midY), Theme.Accent);
            settings.SelectionBorderWidth = 1;
            session.InvalidateAll();
            Pump(100);
            SaveScreen(Path.Combine(directory, "border-thin.png"), bounds, out byte[] thin);
            Check("the border of the selection is as wide as the settings say",
                wideBorder && !Is(thin, Screen(selection.X - outer, midY), Theme.Accent), $"probe {outer} px out");
            settings.ShowAnchors = true;
            session.InvalidateAll();
            Pump(100);
            SaveScreen(Path.Combine(directory, "border-handles.png"), bounds, out byte[] handles);
            // The screen is frozen: around the selection's corner the two pictures differ by the handle alone.
            int changed = 0, reach = (int)(8 * scale);
            for (int y = selection.Y - reach; y < selection.Y + reach; y++)
            for (int x = selection.X - reach; x < selection.X + reach; x++)
                if (!thin.AsSpan(Screen(x, y), 3).SequenceEqual(handles.AsSpan(Screen(x, y), 3))) changed++;
            Check("the handles can be turned off", changed > 12, $"{changed} pixels of handle at the corner");

            settings.ColorFormats = ["hex", "hsl", "nonsense"];
            session.Model.Clear();
            session.OnMouseMove(At(11, 11));
            string first = session.FormatColor(0x336699);
            session.OnKeyDown(VIRTUAL_KEY.VK_SHIFT, 0);
            string second = session.FormatColor(0x336699);
            session.OnKeyDown(VIRTUAL_KEY.VK_SHIFT, 0);
            Check("Shift goes through the colour formats of the settings", session.MagnifierVisible && first == "#336699" && second == "hsl(210, 50, 40)" && session.FormatColor(0x336699) == first, $"{first}, {second}");
            session.Model.Select(selection);

            settings.ConfirmOnEscape = true;
            session.OnKeyDown(VIRTUAL_KEY.VK_ESCAPE, 0);
            bool waits = session.IsActive && session.Message == Strings.NoticeConfirmEscape;
            session.OnKeyDown(VIRTUAL_KEY.VK_ESCAPE, 0);
            Check("with annotations and the setting on, only a second Esc leaves", waits && !session.IsActive);
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(selection);
            session.OnKeyDown(VIRTUAL_KEY.VK_ESCAPE, 0);
            Check("without annotations one Esc is enough", !session.IsActive);
            settings.ConfirmOnEscape = false;
            Pump(50);

            // 26. The Windows key, and programs left out of detection.
            settings.BlockWinKey = true;
            bool idle = !WinKeyHook.Installed;
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            bool watching = WinKeyHook.Installed;
            session.Cancel("self-test");
            Check("the Windows key is watched only while a capture is open, and only when the setting asks for it", idle && watching && !WinKeyHook.Installed);
            settings.BlockWinKey = false;
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            bool unwatched = !WinKeyHook.Installed;
            string? own = ElementFinder.ProcessName(session.WindowAt(At(0, 0)).Handle);
            session.Cancel("self-test");
            Pump(50);
            Check("a window's program is known by its file name", unwatched && own is not null && own.Equals(Path.GetFileName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase), $"{own}");

            var card = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOPMOST, "STATIC", "ScreenShotX self-test",
                WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_BORDER, bounds.Left + 140, bounds.Top + 140, 300, 200, default, default, default, null);
            try
            {
                Pump(200);
                var all = WindowFinder.Snapshot();
                int count = all.Count;
                var probe = new PointI(bounds.Left + 200, bounds.Top + 200);
                bool there = all.HandleAt(probe) == card;
                int removed = all.Exclude([own ?? "?"]);
                Check("windows of the programs on the exclusion list are not offered",
                    there && removed >= 1 && all.Count == count - removed && all.HandleAt(probe) != card && WindowFinder.Snapshot().Exclude([]) == 0,
                    $"{removed} of {count} removed");
            }
            finally
            {
                if (!card.IsNull) PInvoke.DestroyWindow(card);
            }

            // 27. The whiteboard's options.
            var screen = session.MonitorAt(At(0, 0)).Bounds;
            PInvoke.GetCursorPos(out var pointer);
            PInvoke.SetCursorPos(selection.X + 5, selection.Y + 5);
            Check("the whiteboard opens", session.StartWhiteboard(new WhiteboardCommand { Color = 0x203040, CurrentScreen = true }));
            Pump(150);
            SaveScreen(Path.Combine(directory, "whiteboard-colour.png"), bounds, out byte[] board);
            Check("it takes a fill colour and can keep to the screen under the pointer",
                session.IsWhiteboard && session.Model!.Selection == screen && session.Frame!.Bounds == screen && Is(board, Screen(screen.X + 40, screen.Y + 40), 0x203040) &&
                Is(board, Screen(screen.Right - 40, screen.Bottom - 40), 0x203040), $"{session.Model?.Selection}");
            session.Cancel("self-test");
            PInvoke.SetCursorPos(pointer.X, pointer.Y);
            Pump(50);
        }
        finally
        {
            if (session.IsActive) session.Cancel("self-test");
            AppSettings.Replace(before);
            PinHint.Enabled = hints;
            Dialogs.Silent = silent;
            Dialogs.Shown.Clear();
            foreach (var kind in Enum.GetValues<AnnotationKind>()) AnnotationEditor.Styles[kind] = ToolStyle.Default(kind);
            AnnotationEditor.StylesFile = null;
            PinWindow.DestroyAll();
            Pump(50);
        }
    }

    /// <summary>True if every pixel of the region has the same colour: a mosaic of it changes nothing.</summary>
    private static bool IsFlat(byte[] image, RectI bounds, RectI region)
    {
        int first = ((region.Top - bounds.Top) * bounds.Width + (region.Left - bounds.Left)) * 4;
        for (int y = region.Top; y < region.Bottom; y++)
        {
            int offset = ((y - bounds.Top) * bounds.Width + (region.Left - bounds.Left)) * 4;
            for (int x = 0; x < region.Width; x++)
                if (!image.AsSpan(offset + x * 4, 3).SequenceEqual(image.AsSpan(first, 3))) return false;
        }
        return true;
    }

    private static PointF2 Plus(this PointF2 p, RectI origin) => new(p.X + origin.X, p.Y + origin.Y);
}
