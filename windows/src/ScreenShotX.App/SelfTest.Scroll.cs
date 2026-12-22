using System.Diagnostics;
using System.Text;
using ScreenShotX.App.Capture;
using ScreenShotX.App.Pin;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App;

// Scrolling capture (spec 01 §1.15), over a scrollable window of the test's own: what the picture
// must be is known to the pixel.
internal static unsafe partial class SelfTest
{
    /// <summary>A window that shows part of a tall page and scrolls it with the wheel, gliding as browsers do.</summary>
    private sealed class PageWindow : Win32Window
    {
        private const nuint GlideTimer = 1;
        private readonly RectI _bounds;
        private readonly Frame _surface;
        private double _at;
        private int _target;

        public PageWindow(RectI bounds, int pageHeight, int header)
        {
            _bounds = bounds;
            Header = header;
            PageHeight = pageHeight;
            Page = MakePage(bounds.Width, pageHeight);
            _surface = Frame.Create(new RectI(0, 0, bounds.Width, bounds.Height));
            Create("ScreenShotX.TestPage", "ScreenShotX self-test page", WINDOW_STYLE.WS_POPUP,
                WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE, bounds);
            PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            ScrollTo(0);
        }

        public byte[] Page { get; }
        public int PageHeight { get; }
        /// <summary>A bar at the top that stays where it is, in one colour.</summary>
        public int Header { get; }
        /// <summary>How many pixels a notch of the wheel moves.</summary>
        public int PerNotch { get; set; } = 100;
        public int WheelMessages { get; private set; }

        private int View => _bounds.Height - Header;

        /// <summary>The last row the page can be scrolled to.</summary>
        public int End => PageHeight - View;

        /// <summary>Shows the page from a row on, at once; with a blank strip below when that is past its end.</summary>
        public void ScrollTo(int row)
        {
            _target = Math.Clamp(row, 0, PageHeight - 1);
            _at = _target;
            Draw();
        }

        // Lines of "text" of random lengths and colours on white, no two alike.
        private static byte[] MakePage(int width, int height)
        {
            var random = new Random(20261222);
            var page = new uint[width * height];
            Array.Fill(page, 0xFFFFFFFF);
            for (int top = 8; top + 14 < height; top += 22)
            {
                uint ink = 0xFF000000 | (uint)random.Next(0x808080);
                for (int x = 16, end = random.Next(width / 3, width - 16); x < end; )
                {
                    int word = random.Next(4, 40);
                    for (int y = top + random.Next(3); y < top + 14; y++)
                    for (int i = x; i < Math.Min(x + word, end); i++)
                        if ((i * 7 + y * 3 + word) % 5 != 0) page[y * width + i] = ink;
                    x += word + 6;
                }
            }
            return System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(page).ToArray();
        }

        private void Draw()
        {
            int stride = _bounds.Width * 4;
            new Span<byte>(_surface.Pixels, stride * Header).Fill(0x40);
            var view = new Span<byte>(_surface.Pixels + (long)Header * stride, View * stride);
            view.Fill(0xFF);
            Page.AsSpan((int)_at * stride, Math.Min(View, PageHeight - (int)_at) * stride).CopyTo(view);
            PInvoke.InvalidateRect(Handle, (RECT*)null, false);
        }

        protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
        {
            switch (msg)
            {
                case PInvoke.WM_PAINT:
                    var dc = PInvoke.BeginPaint(Handle, out var ps);
                    PInvoke.BitBlt(dc, 0, 0, _bounds.Width, _bounds.Height, _surface.DC, 0, 0, ROP_CODE.SRCCOPY);
                    PInvoke.EndPaint(Handle, in ps);
                    return default;
                case PInvoke.WM_ERASEBKGND:
                    return (LRESULT)1;
                case PInvoke.WM_MOUSEWHEEL:
                    WheelMessages++;
                    _target = Math.Clamp(_target - WheelDelta(wParam) * PerNotch / 120, 0, PageHeight - View);
                    PInvoke.SetTimer(Handle, GlideTimer, 15, null);
                    return default;
                case PInvoke.WM_TIMER:
                    _at += (_target - _at) * 0.35;
                    if (Math.Abs(_target - _at) < 1)
                    {
                        _at = _target;
                        PInvoke.KillTimer(Handle, GlideTimer);
                    }
                    Draw();
                    return default;
                case PInvoke.WM_NCDESTROY:
                    _surface.Dispose();
                    break;
            }
            return Default(msg, wParam, lParam);
        }
    }

    /// <summary>22. Scrolling capture: starting it, joining, the panel and the frame, the wheel turning by itself, and every way out.</summary>
    private static void RunScrollCapture(string directory, RectI bounds, RectI primary, bool testClipboard, StringBuilder report, Action<string, bool, string> check)
    {
        void Check(string name, bool ok, string detail = "") => check(name, ok, detail);
        const int width = 640, height = 420, header = 40, pageHeight = 5000;
        var area = new RectI(primary.X + primary.Width / 2 - width / 2, primary.Y + primary.Height / 2 - height / 2, width, height);
        var session = new CaptureSession();
        session.Prepare();
        Pump(100);
        PInvoke.GetCursorPos(out var pointerBefore);
        var before = AppSettings.Current.Clone();
        bool hints = PinHint.Enabled, silent = Dialogs.Silent;
        PinHint.Enabled = false;
        Dialogs.Silent = true;
        PageWindow? page = null;

        // Every row of a picture against the page it was made of: the header once, then the page from its top.
        string? Differs(byte[] picture, int rows)
        {
            int stride = width * 4;
            if (picture.Length != rows * stride) return $"{picture.Length / stride} rows for {rows}";
            for (int y = header; y < rows; y++)
                if (!picture.AsSpan(y * stride, stride).SequenceEqual(page!.Page.AsSpan((y - header) * stride, stride))) return $"row {y} of {rows}";
            return picture[0] == 0x40 && picture[(header - 1) * stride] == 0x40 ? null : "the bar at the top";
        }
        // The panel is left out of every copy of the screen; for its photograph that is turned off,
        // while the scrolling capture is not looking.
        byte[] Photograph(ScrollCapture running, string name)
        {
            PInvoke.SetWindowDisplayAffinity(running.Handle, WINDOW_DISPLAY_AFFINITY.WDA_NONE);
            for (int i = 0; i < 4; i++) PInvoke.DwmFlush();
            SaveScreen(Path.Combine(directory, name), bounds, out byte[] photograph);
            PInvoke.SetWindowDisplayAffinity(running.Handle, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE);
            for (int i = 0; i < 4; i++) PInvoke.DwmFlush();
            return photograph;
        }
        ScrollCapture? Begin(CaptureCommand? command = null, int from = 0)
        {
            page!.ScrollTo(from);
            Pump(50);
            if (command is not null) return session.Start(Stopwatch.GetTimestamp(), command) ? session.Scroll : null;
            session.Start(Stopwatch.GetTimestamp());
            session.Model!.Select(area);
            session.InvalidateAll();
            Pump(50);
            session.OnKeyDown((VIRTUAL_KEY)'L', 0x26);
            return session.Scroll;
        }

        try
        {
            page = new PageWindow(area, pageHeight, header);
            Pump(100);

            // Starting.
            Check("capture starts", session.Start(Stopwatch.GetTimestamp()));
            session.Model!.Select(area);
            session.InvalidateAll();
            Pump(80);
            SaveScreen(Path.Combine(directory, "scroll-toolbar.png"), bounds, out _);
            int index = Array.IndexOf(AnnotationEditor.Buttons, ToolbarButton.Scroll);
            Check("the toolbar has a scrolling capture button between text recognition and pin",
                index == Array.IndexOf(AnnotationEditor.Buttons, ToolbarButton.Ocr) + 1 && index == Array.IndexOf(AnnotationEditor.Buttons, ToolbarButton.Pin) - 1);
            session.Editor!.AddText("x", new PointI(area.X + 50, area.Y + 80), 20);
            session.Press(ToolbarButton.Scroll);
            Check("with annotations it only says why it does not start", session.IsActive && session.Scroll is null && session.Message == Strings.NoticeScrollAnnotations, $"{session.Message}");
            session.Editor!.ClearAll();
            session.Model!.Select(new RectI(area.X, area.Y, 40, 200));
            session.Press(ToolbarButton.Scroll);
            Check("a region too small to follow is refused with a notice", session.IsActive && session.Scroll is null && session.Message == string.Format(Strings.NoticeScrollTooSmall, 64), $"{session.Message}");
            session.Cancel("self-test");
            Pump(50);

            // Joining, with the panel and the frame in the way of nothing.
            var scroll = Begin();
            Check("L leaves the frozen screen and starts scrolling", scroll is not null && !session.IsActive && session.IsBusy);
            if (scroll is null) return;
            Pump(200);
            var panel = scroll.Panel.Bounds;
            Check("the panel is on the screen beside the region", panel.Intersect(primary) == panel && panel.Intersect(area).IsEmpty, $"{panel}");
            Check("nothing scrolled yet: the picture is the region", scroll.Height == height && scroll.Status.Text == Strings.ScrollStart, $"{scroll.Height}, {scroll.Status.Text}");
            Check("a second capture does not start meanwhile", !session.Start(Stopwatch.GetTimestamp()) && !session.StartWhiteboard() && ReferenceEquals(session.Scroll, scroll));
            byte[] started = Photograph(scroll, "scroll-start.png");
            // The frame: its line is outside the region on all four sides.
            var accent = Capture.Theme.Accent;
            bool Accent(int x, int y)
            {
                int i = ((y - bounds.Top) * bounds.Width + (x - bounds.Left)) * 4;
                // The panel's soft shadow reaches the side it stands on.
                return Math.Abs(started[i] - (byte)accent) < 16 && Math.Abs(started[i + 1] - (byte)(accent >> 8)) < 16 && Math.Abs(started[i + 2] - (byte)(accent >> 16)) < 16;
            }
            Check("a frame in the accent colour marks the region from the outside",
                Accent(area.X + 100, area.Y - 1) && Accent(area.X + 100, area.Bottom) && Accent(area.X - 1, area.Y + 100) && Accent(area.Right, area.Y + 100) && !Accent(area.X + 100, area.Y));

            for (int row = 0; row <= 900; row += 90)
            {
                page.ScrollTo(row);
                Pump(100);
            }
            Check("what scrolls into view is added", scroll.Height == height + 900 && Differs(scroll.Picture().Pixels, height + 900) is null, $"{scroll.Height}, {Differs(scroll.Picture().Pixels, scroll.Height)}");
            Check("the panel says how to go on", scroll.Status.Text == Strings.ScrollGoOn, scroll.Status.Text);
            page.ScrollTo(300);
            Pump(150);
            page.ScrollTo(850);
            Pump(150);
            Check("scrolling back up and down again changes nothing", scroll.Height == height + 900 && Differs(scroll.Picture().Pixels, height + 900) is null);
            Photograph(scroll, "scroll-running.png");

            page.ScrollTo(2400);
            Pump(150);
            Check("a jump too far adds nothing, and panel and frame say so", scroll.Height == height + 900 && scroll.Status == (Strings.ScrollLost, true) && scroll.Border.Alert, $"{scroll.Height}, {scroll.Status}");
            Photograph(scroll, "scroll-lost.png");
            page.ScrollTo(980);
            Pump(150);
            Check("back at the end of the picture it goes on", scroll.Height == height + 980 && !scroll.Border.Alert && Differs(scroll.Picture().Pixels, height + 980) is null, $"{scroll.Height}");

            // Esc: once to be told, twice to leave.
            scroll.OnEscape();
            Check("the first Esc only says that a second one leaves", session.Scroll is not null && scroll.Status == (Strings.ScrollEscapeAgain, true));
            scroll.OnEscape();
            Check("the second Esc leaves without a picture", session.Scroll is null && !session.IsBusy && PinWindow.All.Count == 0);
            Pump(50);

            // The panel over the region, as with a region as wide as the screen: it must not be in the picture.
            scroll = Begin();
            if (scroll is not null)
            {
                var over = new RectI(area.X + 200, area.Y + 20, panel.Width, panel.Height);
                PInvoke.SetWindowPos(scroll.Panel.Handle, default, over.X, over.Y, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
                Pump(100);
                for (int row = 0; row <= 600; row += 100)
                {
                    page.ScrollTo(row);
                    Pump(100);
                }
                Check("a panel lying over the region is not in the picture", scroll.Height == height + 600 && Differs(scroll.Picture().Pixels, height + 600) is null, $"{scroll.Height}, {Differs(scroll.Picture().Pixels, scroll.Height)}");
                AppSettings.Current.CancelOnDeactivate = true;
                session.OnAppDeactivated();
                Check("another program in front does not end it, whatever the settings say of a capture", ReferenceEquals(session.Scroll, scroll));
                AppSettings.Current.CancelOnDeactivate = before.CancelOnDeactivate;
                scroll.Press(ScrollButton.Cancel, shift: false);
                Check("the cancel button leaves at once", session.Scroll is null);
            }
            else Check("scrolling starts again", false);

            // The wheel turned by itself, to the end of the page.
            scroll = Begin();
            if (scroll is not null)
            {
                scroll.Press(ScrollButton.Auto, shift: false);
                PInvoke.GetCursorPos(out var aimed);
                Check("the pointer is put over the region to turn the wheel there", area.Contains(new PointI(aimed.X, aimed.Y)), $"({aimed.X}, {aimed.Y})");
                long start = Stopwatch.GetTimestamp();
                while (scroll.AutoRunning && Stopwatch.GetElapsedTime(start).TotalSeconds < 40) Pump(50);
                double seconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
                report.AppendLine($"Scrolling by itself through {pageHeight} rows in a region of {height}: {seconds:0.0} s, {page.WheelMessages} steps");
                Check("scrolling by itself reaches the end and stops there", scroll.Height == pageHeight + header && scroll.Status.Text == Strings.ScrollAutoEnd, $"{scroll.Height}, {scroll.Status.Text}");
                Check("every row of the page is in the picture", Differs(scroll.Picture().Pixels, pageHeight + header) is null, $"{Differs(scroll.Picture().Pixels, scroll.Height)}");

                scroll.Press(ScrollButton.Auto, shift: false);
                Pump(80);
                PInvoke.SetCursorPos(area.X - 30, area.Y - 30);
                Pump(200);
                Check("moving the pointer out of the region stops it", !scroll.AutoRunning);

                // Enter does what the settings say it does in a capture.
                AppSettings.Current.EnterAction = CaptureAction.Pin;
                scroll.OnEnter();
                Pump(200);
                var pin = PinWindow.All.Count == 1 ? PinWindow.All[0] : null;
                Check("Enter delivers the picture as in any capture: here it is pinned where the region was",
                    session.Scroll is null && pin is not null && pin.ImagePixels == (width, pageHeight + header) && pin.ImageOrigin == new PointI(area.X, area.Y), $"{pin?.ImagePixels}, {pin?.ImageOrigin}");
                SaveScreen(Path.Combine(directory, "scroll-pinned.png"), bounds, out _);
                if (pin is not null) ImageCodec.Save(Path.Combine(directory, "scroll-result.png"), pin.Pixels, width, pageHeight + header, 90);
                PinWindow.DestroyAll();
                AppSettings.Current.EnterAction = CaptureAction.Copy;
            }
            else Check("scrolling starts a third time", false);

            // The end of the page pulled up too far, as with a touchpad, and springing back.
            int begun = page.End - 300;
            scroll = Begin(from: begun);
            if (scroll is not null)
            {
                Pump(100);
                foreach (int row in new[] { begun + 150, page.End, page.End + 45, page.End + 20, page.End })
                {
                    page.ScrollTo(row);
                    Pump(120);
                }
                int pulled = scroll.Height;
                AppSettings.Current.EnterAction = CaptureAction.Pin;
                scroll.OnEnter();
                Pump(200);
                var pin = PinWindow.All.Count == 1 ? PinWindow.All[0] : null;
                Check("the blank strip past the end of the page is not in the picture", pulled == height + 345 && pin?.ImagePixels == (width, height + 300)
                    && pin!.Pixels.AsSpan((header + 200) * width * 4).SequenceEqual(page.Page.AsSpan((begun + 200) * width * 4)), $"{pulled}, {pin?.ImagePixels}");
                PinWindow.DestroyAll();
                AppSettings.Current.EnterAction = CaptureAction.Copy;
            }
            else Check("scrolling starts near the end", false);

            // From the command line: a preset region and targets.
            string file = Path.Combine(directory, "scroll-file.png");
            File.Delete(file);
            var command = CommandLine.Parse(["capture", "--scroll", "--area", $"{area.X}", $"{area.Y}", $"{area.Width}", $"{area.Height}", "-o", $"file:{file}"], directory, out _)?.Command as CaptureCommand;
            scroll = command is null ? null : Begin(command);
            Check("capture --scroll with a preset region scrolls at once, without the frozen screen", scroll is not null && !session.IsActive && scroll.Region == area);
            if (scroll is not null)
            {
                Pump(100);
                page.ScrollTo(150);
                Pump(150);
                scroll.Press(ScrollButton.Copy, shift: false);
                for (int i = 0; i < 60 && !File.Exists(file); i++) Pump(50);
                Pump(200);
                var saved = ImageCodec.Load(file, out int w, out int h);
                Check("the targets of the command get the picture", session.Scroll is null && saved is not null && (w, h) == (width, height + 150) && Differs(saved, height + 150) is null, $"{w}x{h}");
            }

            // A target that cannot be written must not cost the picture.
            page.ScrollTo(0);
            Pump(50);
            var refused = CommandLine.Parse(["capture", "--scroll", "--area", $"{area.X}", $"{area.Y}", $"{area.Width}", $"{area.Height}", "-o", $"file:{Path.Combine(file, "below-a-file.png")}"], directory, out _)?.Command as CaptureCommand;
            scroll = refused is null ? null : Begin(refused);
            if (scroll is not null)
            {
                Pump(100);
                page.ScrollTo(150);
                Pump(150);
                var notifier = Feedback.Notifier;
                string? notice = null;
                Feedback.Notifier = (title, _, _, _) => notice = title;
                scroll.Press(ScrollButton.Copy, shift: false);
                Feedback.Notifier = notifier;
                Check("a target that cannot be written keeps the scrolling capture open, with a message", ReferenceEquals(session.Scroll, scroll) && scroll.Height == height + 150 && notice == Strings.NotSavedTitle, $"{notice}");
                session.Cancel("self-test");
            }
            else Check("scrolling starts for a target that cannot be written", false);

            // Started for scrolling, with a region chosen on the capture screen.
            page.ScrollTo(0);
            Pump(50);
            session.Start(Stopwatch.GetTimestamp(), new CaptureCommand { Scroll = true });
            var window = session.WindowAt(new PointI(area.X, area.Y));
            Pump(50);
            session.OnLeftDown(window, new PointI(area.X + 20, area.Y + 60));
            session.OnMouseMove(new PointI(area.X + 200, area.Y + 200));
            session.OnMouseMove(new PointI(area.X + 420, area.Y + 380));
            session.OnLeftUp(new PointI(area.X + 420, area.Y + 380));
            Check("capture --scroll starts scrolling when a region has been drawn", !session.IsActive && session.Scroll?.Region == new RectI(area.X + 20, area.Y + 60, 401, 321), $"{session.Scroll?.Region}");
            session.Prepare();
            Check("a change of the screens ends it", session.Scroll is null);

            if (testClipboard && Begin() is { } copied)
            {
                Pump(100);
                page.ScrollTo(200);
                Pump(150);
                byte[] picture = copied.Picture().Pixels;
                copied.Press(ScrollButton.Copy, shift: false);
                Pump(100);
                Check("the copy button puts the whole picture on the clipboard", session.Scroll is null && ClipboardMatches(picture, width, height + 200));
            }

            TallPins(directory, bounds, primary, Check);
        }
        finally
        {
            session.Cancel("self-test over");
            page?.Destroy();
            PinWindow.DestroyAll();
            AppSettings.Replace(before);
            PinHint.Enabled = hints;
            Dialogs.Silent = silent;
            PInvoke.SetCursorPos(pointerBefore.X, pointerBefore.Y);
            Pump(50);
        }
    }

    // A pinned scrolling capture can be far taller than any screen: both of its ends must show the right pixels.
    private static void TallPins(string directory, RectI bounds, RectI primary, Action<string, bool, string> check)
    {
        foreach (int rows in new[] { 9_000, 20_000, 60_000 })
        {
            const int columns = 400;
            var picture = new uint[columns * rows];
            // Bands of fifty rows, each in a colour of its own.
            for (int y = 0; y < rows; y++) Array.Fill(picture, 0xFF000000 | (uint)(y / 50 * 2654435761L + 0x3040 & 0xFFFFFF), y * columns, columns);
            var pixels = System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(picture).ToArray();
            long start = Stopwatch.GetTimestamp();
            var pin = PinWindow.CreateFromCapture(pixels, columns, rows, new PointI(primary.X + 100, primary.Y + 50), 1f);
            double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Pump(200);
            SaveScreen(Path.Combine(directory, $"tall-pin-{rows}.png"), bounds, out byte[] shown);
            uint At(int x, int y)
            {
                int i = ((y - bounds.Top) * bounds.Width + (x - bounds.Left)) * 4;
                return 0xFF000000 | (uint)(shown[i] | shown[i + 1] << 8 | shown[i + 2] << 16);
            }
            var view = pin.WindowBounds;
            int margin = (view.Width - (int)Math.Round(columns * pin.Zoom)) / 2;
            bool top = At(primary.X + 150, primary.Y + 60) == picture[0];
            // Now its other end.
            PInvoke.SetWindowPos(pin.Handle, default, view.X, primary.Y + 400 - view.Height, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            Pump(200);
            SaveScreen(Path.Combine(directory, $"tall-pin-{rows}-end.png"), bounds, out shown);
            bool end = At(primary.X + 150, primary.Y + 400 - margin - 11) == picture[(rows - 1) * columns];
            check($"a pin of {rows} rows shows both of its ends", top && end && Math.Max(view.Width, view.Height) <= short.MaxValue && (pin.Zoom == 1) == (rows <= 32_000), $"zoom {pin.Zoom:0.###}, window {view.Width}x{view.Height}, made in {ms:0} ms, top {top}, end {end}");
            PinWindow.DestroyAll();
            Pump(50);
        }
    }
}
