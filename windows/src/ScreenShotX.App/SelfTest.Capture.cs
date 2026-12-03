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
            session.OnAltCombination();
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
