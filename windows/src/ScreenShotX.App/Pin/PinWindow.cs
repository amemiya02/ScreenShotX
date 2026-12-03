using ScreenShotX.App.Capture;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Pin;

/// <summary>
/// A pin: a borderless, topmost little window kept out of the Alt-Tab list (spec 03).
///
/// Closing, hiding and destroying are three different things (spec 03 §3.4): a closed pin is
/// hidden and can be brought back with the paste key, up to a limit; "hide all" keeps every pin
/// and only stops showing them; destroying is final and removes the pin's file.
///
/// The frame around the image, the zoom and opacity steps and the thumbnail size are
/// provisional: the spec has no values for them yet.
/// </summary>
internal sealed unsafe partial class PinWindow : Win32Window
{
    private const string ClassName = "ScreenShotX.Pin";
    private const float FrameDip = 2f;
    private const float ThumbnailDip = 64f;
    private const float SnapDip = 20f;
    private const uint ActiveFrameRgb = 0x2D7FF9;
    private const uint InactiveFrameRgb = 0x8A8A8A;
    private const double ZoomStep = 0.1, MinZoom = PinRecord.MinZoom, MaxZoom = PinRecord.MaxZoom;
    private const double OpacityStep = 0.1, MinOpacity = 0.1;

    private const int ScanC = 0x2E, ScanS = 0x1F, ScanV = 0x2F, ScanW = 0x11;
    private const int Scan1 = 0x02, Scan2 = 0x03, Scan3 = 0x04, Scan4 = 0x05, Scan5 = 0x06, Scan6 = 0x07;

    private static readonly List<PinWindow> Open = new();
    private static readonly List<PinWindow> Closed = new();
    private static bool _allHidden;

    private readonly int _frame;
    private readonly float _scale;
    private Frame _image;
    private byte[] _pixels;
    private int _width, _height;
    private double _zoom = 1.0;
    private double _opacity = 1.0;
    private bool _active;
    private bool _clickThrough;
    // Thumbnail mode shows a small window onto the image; _thumbOffset is the window's
    // top-left corner within the zoomed image.
    private bool _thumbnail;
    private PointI _thumbOffset;
    private bool _dragging, _moved;
    private System.Drawing.Point _dragCursor;
    private PointI _dragOrigin;
    private List<RectI>? _snapTargets;
    // Set while the app is exiting: the window goes away but the pin stays on disk.
    private bool _keepFile;
    // Manifest fields Windows does not act on yet; kept so they survive a rewrite (spec 03 §3.10).
    private bool _shadow = true, _smoothScaling = true;

    private PinWindow(string id, byte[] bgra, int width, int height, PointI imageTopLeft, float scale)
    {
        Id = id;
        ImageFile = id + ".png";
        _pixels = bgra;
        _width = width;
        _height = height;
        _scale = scale;
        _image = ToFrame(bgra, width, height);
        _frame = Math.Max(1, (int)MathF.Round(FrameDip * scale));
        // The frame is drawn outside the image, so the image itself lands on the requested position.
        var bounds = new RectI(imageTopLeft.X - _frame, imageTopLeft.Y - _frame, width + _frame * 2, height + _frame * 2);
        // Layered so the whole window can be made translucent.
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_LAYERED,
            bounds, doubleClicks: true);
        DisableInputMethod();
        ApplyOpacity();
    }

    /// <summary>Opens the annotation tools on a pin; set by the app, which owns the editor.</summary>
    public static Action<PinWindow>? Annotate { get; set; }

    /// <summary>Pins that exist and are not closed, whether currently shown or hidden by "hide all". Back to front.</summary>
    public static IReadOnlyList<PinWindow> All => Open;

    public static int ClosedCount => Closed.Count;

    public static bool AllHidden => _allHidden;

    /// <summary>Stable name of the pin: an upper-case UUID (spec 03 §3.10).</summary>
    public string Id { get; }

    /// <summary>Name of the pin's image file inside the pins folder.</summary>
    public string ImageFile { get; private init; }

    /// <summary>The text this pin was made from, if any; it can be copied back out (spec 03 §3.3).</summary>
    public string? SourceText { get; private set; }

    /// <summary>What the pin was made from.</summary>
    public PinKind Kind { get; private set; }

    /// <summary>The group the pin belongs to. Windows has one group; the name is kept as it was read.</summary>
    public string Group { get; private set; } = PinManifest.DefaultGroup;

    public double Zoom => _zoom;
    public double Opacity => _opacity;
    public bool ClickThrough => _clickThrough;
    public bool IsThumbnail => _thumbnail;
    public (int Width, int Height) ImagePixels => (_width, _height);
    public byte[] Pixels => _pixels;

    // ---- Creating ----

    /// <summary>Creates a pin from a top-down BGRA image with its top-left corner at imageTopLeft (virtual screen coordinates).</summary>
    public static PinWindow Create(byte[] bgra, int width, int height, PointI imageTopLeft, float scale, string? sourceText = null,
        PinKind kind = PinKind.Image)
    {
        var pin = new PinWindow(PinRecord.NewId(), bgra, width, height, imageTopLeft, scale) { SourceText = sourceText, Kind = kind };
        pin.SetOpacity(AppSettings.Current.PinDefaultOpacity / 100.0, save: false);
        Open.Add(pin);
        // A new pin is something the user asked to see: end "hide all" rather than create it invisibly.
        if (_allHidden) ToggleAll();
        if (AppSettings.Current.PinActivateOnCreate)
        {
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOW);
            // A new pin becomes the active one, so Esc and the wheel work on it straight away.
            PInvoke.SetForegroundWindow(pin.Handle);
        }
        else
        {
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOWNA);
        }
        PinStore.SaveImage(pin);
        PinStore.SaveManifest();
        return pin;
    }

    /// <summary>
    /// Recreates a pin from its saved record, without stealing the focus. A record that asks for
    /// a turned or mirrored image has it applied to the pixels here, since Windows keeps the
    /// orientation in the image itself; the caller then writes the image again.
    /// </summary>
    /// <param name="screens">The monitors now: a pin entirely off all of them is moved back onto one.</param>
    public static PinWindow Restore(PinRecord record, byte[] bgra, int width, int height, IReadOnlyList<MonitorInfo> screens)
    {
        // baseSize is the size at 100 % in the writer's units; an image file of another size
        // (a Retina picture from macOS, say) keeps its look by folding the difference into the zoom.
        double zoom = record.Zoom * record.BaseWidth / width;
        if (record.IsOriented)
            bgra = ImageOps.Orient(bgra, ref width, ref height, record.QuarterTurns, record.FlippedHorizontally, record.FlippedVertically);
        zoom = Math.Clamp(Math.Round(zoom * 1000) / 1000, MinZoom, MaxZoom);

        var origin = record.Origin;
        var view = new RectI(origin.X, origin.Y, Math.Max(1, (int)Math.Round(width * zoom)), Math.Max(1, (int)Math.Round(height * zoom)));
        if (!screens.Any(m => !m.Bounds.Intersect(view).IsEmpty))
        {
            var primary = screens.FirstOrDefault(m => m.IsPrimary, screens[0]);
            origin = Centered(primary, view.Width, view.Height);
            Log.Info("A restored pin was off every screen and was moved back");
        }

        float scale = Monitors.ScaleAt(screens, origin);
        var pin = new PinWindow(record.Id, bgra, width, height, origin, scale)
        {
            ImageFile = record.ImageFile,
            SourceText = record.SourceText,
            Kind = record.Kind,
            Group = record.Group,
        };
        pin._shadow = record.Shadow;
        pin._smoothScaling = record.SmoothScaling;
        pin._zoom = zoom;
        pin._opacity = Math.Clamp(record.Opacity / 100.0, MinOpacity, 1.0);
        pin.ApplyOpacity();
        pin.ResizeToView();
        if (record.ClickThrough) pin.SetClickThrough(true, save: false);
        if (record.Thumbnail) pin.SetThumbnail(true, null, save: false);
        Open.Add(pin);
        if (!_allHidden) PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOWNA);
        return pin;
    }

    /// <summary>
    /// The paste key (spec 03 §3.1, §3.4): bring back the most recently closed pin if there is
    /// one, otherwise pin what is on the clipboard. Returns the pin shown, or null if there was
    /// nothing to do.
    /// </summary>
    public static PinWindow? PasteOrRestore(HWND clipboardOwner, PointI? at = null)
    {
        if (Closed.Count > 0)
        {
            var pin = Closed[^1];
            Closed.RemoveAt(Closed.Count - 1);
            Open.Add(pin);
            if (_allHidden) ToggleAll();
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOW);
            PInvoke.SetForegroundWindow(pin.Handle);
            PinStore.SaveManifest();
            Log.Info("Closed pin restored");
            return pin;
        }

        var monitor = CursorMonitor();
        var contents = PinContent.FromClipboard(clipboardOwner, monitor.Scale);
        if (contents.Count == 0)
        {
            Log.Info("Paste: nothing on the clipboard that can be pinned");
            return null;
        }
        return CreateAll(contents, monitor, at, "clipboard");
    }

    /// <summary>
    /// Pins the given text as an image. With detectColor a colour value becomes a colour card
    /// (spec 03 §3.2); the pin command never asks for that (spec 04 §4.7).
    /// </summary>
    public static PinWindow? CreateFromText(string text, PointI? at = null, bool detectColor = false)
    {
        var monitor = CursorMonitor();
        return PinContent.FromText(text, monitor.Scale, detectColor) is { } content ? CreateAll([content], monitor, at, "text") : null;
    }

    /// <summary>Pins image files. Several are laid out in a cascade so none hides another completely.</summary>
    public static void CreateFromFiles(IReadOnlyList<string> files, PointI? at = null)
    {
        var monitor = CursorMonitor();
        var contents = files.Select(f => PinContent.FromFile(f, monitor.Scale)).OfType<PinContent>().ToList();
        if (contents.Count > 0) CreateAll(contents, monitor, at, "files");
    }

    private static PinWindow? CreateAll(IReadOnlyList<PinContent> contents, MonitorInfo monitor, PointI? at, string source)
    {
        int step = (int)MathF.Round(24 * monitor.Scale);
        PinWindow? last = null;
        for (int i = 0; i < contents.Count; i++)
        {
            var c = contents[i];
            var origin = at ?? Centered(monitor, c.Width, c.Height);
            last = Create(c.Pixels, c.Width, c.Height, new PointI(origin.X + i * step, origin.Y + i * step), monitor.Scale, c.SourceText, c.Kind);
            Log.Info($"Pinned from {source} {c.Width}×{c.Height}{(c.SourceText is null ? "" : " (text)")}");
        }
        return last;
    }

    private static MonitorInfo CursorMonitor()
    {
        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        return monitors.FirstOrDefault(m => m.Bounds.Contains(new PointI(pt.X, pt.Y)), monitors[0]);
    }

    // Centred on the monitor, keeping the top-left corner on screen.
    private static PointI Centered(MonitorInfo monitor, int w, int h) => new(
        Math.Max(monitor.Bounds.Left, monitor.Bounds.Left + (monitor.Bounds.Width - w) / 2),
        Math.Max(monitor.Bounds.Top, monitor.Bounds.Top + (monitor.Bounds.Height - h) / 2));

    // ---- All pins ----

    /// <summary>Shows or hides all pins.</summary>
    public static void SetAllVisible(bool visible)
    {
        if (_allHidden == visible) ToggleAll();
    }

    /// <summary>Hides every pin, or shows them all again, without changing which window has focus (spec 03 §3.4).</summary>
    public static void ToggleAll()
    {
        _allHidden = !_allHidden;
        foreach (var pin in Open)
            PInvoke.ShowWindow(pin.Handle, _allHidden ? SHOW_WINDOW_CMD.SW_HIDE : SHOW_WINDOW_CMD.SW_SHOWNA);
        PinStore.SaveManifest();
    }

    /// <summary>Used when restoring: the pins were hidden when the app last exited.</summary>
    public static void RestoreAllHidden(bool hidden) => _allHidden = hidden;

    /// <summary>Destroys every pin for good, including closed ones and their files.</summary>
    public static void DestroyAll()
    {
        foreach (var pin in Open.Concat(Closed).ToArray()) pin.Discard();
    }

    /// <summary>
    /// The app is exiting: pins still closed are destroyed, the others stay on disk for the next
    /// start (spec 03 §3.4).
    /// </summary>
    public static void ShutDown()
    {
        foreach (var pin in Closed.ToArray()) pin.Discard();
        PinStore.SaveManifest();
        foreach (var pin in Open.ToArray())
        {
            pin._keepFile = true;
            pin.Destroy();
        }
        PinStore.Flush();
    }

    /// <summary>
    /// The click-through hotkey (spec 03 §3.3): toggles the pin under the pointer; with no pin
    /// there, makes every pin clickable again.
    /// </summary>
    public static void ToggleClickThroughAtCursor()
    {
        PInvoke.GetCursorPos(out var pt);
        var cursor = new PointI(pt.X, pt.Y);
        var target = _allHidden ? null : Open.LastOrDefault(p => p.WindowBounds.Contains(cursor));
        if (target is not null)
        {
            target.SetClickThrough(!target._clickThrough);
            return;
        }
        foreach (var pin in Open) pin.SetClickThrough(false, save: false);
        PinStore.SaveManifest();
    }

    // ---- One pin ----

    public RectI WindowBounds
    {
        get
        {
            PInvoke.GetWindowRect(Handle, out var r);
            return RectI.FromEdges(r.left, r.top, r.right, r.bottom);
        }
    }

    /// <summary>Screen position of the whole image's top-left corner, also while only a thumbnail of it shows.</summary>
    public PointI ImageOrigin
    {
        get
        {
            var b = WindowBounds;
            return new PointI(b.X + _frame - (_thumbnail ? _thumbOffset.X : 0), b.Y + _frame - (_thumbnail ? _thumbOffset.Y : 0));
        }
    }

    /// <summary>Closes the pin: it disappears but can still be brought back with the paste key.</summary>
    public void Close()
    {
        if (!Open.Remove(this)) return;
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_HIDE);
        Closed.Add(this);
        // Beyond the limit the oldest closed pins are gone for good.
        while (Closed.Count > Math.Max(0, AppSettings.Current.MaxRecoverableClosedPins)) Closed[0].Discard();
        PinStore.SaveManifest();
    }

    /// <summary>Destroys the pin for good, file included.</summary>
    public void Discard()
    {
        _keepFile = false;
        Destroy();
    }

    /// <summary>Zooms by wheel notches, positive to enlarge. The top-left corner stays put.</summary>
    public void ZoomBy(double notches) => SetZoom(_zoom + notches * ZoomStep);

    public void SetZoom(double zoom)
    {
        zoom = Math.Clamp(Math.Round(zoom * 1000) / 1000, MinZoom, MaxZoom);
        if (zoom == _zoom) return;
        if (_thumbnail) SetThumbnail(false, null, save: false);
        _zoom = zoom;
        ResizeToView();
        PinStore.SaveManifest();
    }

    public void SetOpacity(double opacity, bool save = true)
    {
        opacity = Math.Clamp(Math.Round(opacity * 100) / 100, MinOpacity, 1.0);
        if (opacity == _opacity) return;
        _opacity = opacity;
        ApplyOpacity();
        if (save) PinStore.SaveManifest();
    }

    /// <summary>Replaces the image with a transformed version of itself (rotated, mirrored, recoloured).</summary>
    public void Transform(byte[] pixels, int width, int height) => SetImage(pixels, width, height);

    /// <summary>A click-through pin ignores the mouse entirely; clicks reach whatever is underneath (spec 03 §3.3).</summary>
    public void SetClickThrough(bool on, bool save = true)
    {
        if (_clickThrough == on) return;
        _clickThrough = on;
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        style = on ? style | WINDOW_EX_STYLE.WS_EX_TRANSPARENT : style & ~WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        PInvoke.SetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)style);
        Invalidate();
        if (save) PinStore.SaveManifest();
    }

    /// <summary>
    /// Thumbnail mode: the pin shrinks to a small square showing the part of the image around
    /// around (a point in the window; the middle of the image when null). The picture does not move
    /// on screen; leaving the mode puts the window back where it was.
    /// </summary>
    public void SetThumbnail(bool on, PointI? around, bool save = true)
    {
        if (_thumbnail == on) return;
        var bounds = WindowBounds;
        var (iw, ih) = ImageSize;
        if (on)
        {
            int side = Math.Max(8, (int)MathF.Round(ThumbnailDip * _scale));
            int vw = Math.Min(side, iw), vh = Math.Min(side, ih);
            var centre = around is { } a ? new PointI(a.X - _frame, a.Y - _frame) : new PointI(iw / 2, ih / 2);
            _thumbOffset = new PointI(Math.Clamp(centre.X - vw / 2, 0, iw - vw), Math.Clamp(centre.Y - vh / 2, 0, ih - vh));
            _thumbnail = true;
            PInvoke.SetWindowPos(Handle, default, bounds.X + _thumbOffset.X, bounds.Y + _thumbOffset.Y, vw + _frame * 2, vh + _frame * 2,
                SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }
        else
        {
            _thumbnail = false;
            PInvoke.SetWindowPos(Handle, default, bounds.X - _thumbOffset.X, bounds.Y - _thumbOffset.Y, iw + _frame * 2, ih + _frame * 2,
                SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        }
        Invalidate();
        if (save) PinStore.SaveManifest();
    }

    /// <summary>The pin as the manifest records it. Turns and flips are already in the image, so they are written as 0 / false.</summary>
    public PinRecord ToRecord() => new()
    {
        Id = Id,
        Kind = Kind,
        ImageFile = ImageFile,
        Origin = ImageOrigin,
        BaseWidth = _width,
        BaseHeight = _height,
        Zoom = _zoom,
        Opacity = (int)Math.Round(_opacity * 100),
        Shadow = _shadow,
        SmoothScaling = _smoothScaling,
        ClickThrough = _clickThrough,
        Thumbnail = _thumbnail,
        SourceText = SourceText,
        Group = Group,
    };

    // ---- Messages ----

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_PAINT:
                Paint();
                return default;

            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;

            case PInvoke.WM_ACTIVATE:
                _active = (wParam.Value & 0xFFFF) != 0;
                Invalidate();
                return default;

            case PInvoke.WM_LBUTTONDOWN:
                _dragging = true;
                _moved = false;
                _snapTargets = null;
                PInvoke.GetCursorPos(out _dragCursor);
                var start = WindowBounds;
                _dragOrigin = new PointI(start.X, start.Y);
                PInvoke.SetCapture(Handle);
                return default;

            case PInvoke.WM_MOUSEMOVE:
                if (_dragging) DragTo();
                return default;

            case PInvoke.WM_LBUTTONUP:
                if (_dragging) PInvoke.ReleaseCapture();
                return default;

            case PInvoke.WM_CAPTURECHANGED:
                if (_dragging && _moved) PinStore.SaveManifest();
                _dragging = false;
                _snapTargets = null;
                return default;

            case PInvoke.WM_LBUTTONDBLCLK:
                // Shift + double-click toggles thumbnail mode; a plain double-click closes (spec 03 §3.3, §3.4).
                if (IsKeyDown(VIRTUAL_KEY.VK_SHIFT)) SetThumbnail(!_thumbnail, new PointI(LoInt16(lParam), HiInt16(lParam)));
                else Close();
                return default;

            case PInvoke.WM_MBUTTONUP:
                // Middle click: back to 100% size and fully opaque (spec 03 §3.3).
                Reset();
                return default;

            case PInvoke.WM_RBUTTONUP:
                ShowMenu();
                return default;

            case PInvoke.WM_MOUSEWHEEL:
                double notches = WheelDelta(wParam) / (double)PInvoke.WHEEL_DELTA;
                // The low word carries the modifier keys; 0x0008 is Ctrl.
                if ((wParam.Value & 0x0008) != 0) SetOpacity(_opacity + notches * OpacityStep);
                else ZoomBy(notches);
                return default;

            case PInvoke.WM_KEYDOWN:
                if (OnKeyDown((VIRTUAL_KEY)(ushort)wParam.Value, ScanCode(wParam, lParam))) return default;
                break;

            case PInvoke.WM_NCDESTROY:
                Open.Remove(this);
                Closed.Remove(this);
                _image.Dispose();
                if (!_keepFile)
                {
                    PinStore.DeleteImage(ImageFile);
                    PinStore.SaveManifest();
                }
                break;
        }
        return Default(msg, wParam, lParam);
    }

    private void DragTo()
    {
        PInvoke.GetCursorPos(out var now);
        int x = _dragOrigin.X + now.X - _dragCursor.X, y = _dragOrigin.Y + now.Y - _dragCursor.Y;

        // Shift while dragging lines the pin up with other pins and windows (spec 03 §3.3).
        if (IsKeyDown(VIRTUAL_KEY.VK_SHIFT))
        {
            var bounds = WindowBounds;
            _snapTargets ??= SnapTargets(new RectI(_dragOrigin.X, _dragOrigin.Y, bounds.Width, bounds.Height));
            // Snap the image itself, not the frame around it.
            var image = new RectI(x + _frame, y + _frame, bounds.Width - _frame * 2, bounds.Height - _frame * 2);
            var snapped = Snapping.Snap(image, _snapTargets, (int)MathF.Round(SnapDip * _scale));
            x = snapped.X - _frame;
            y = snapped.Y - _frame;
        }
        _moved = true;
        MoveTo(x, y);
    }

    private List<RectI> SnapTargets(RectI self)
    {
        var targets = new List<RectI>();
        foreach (var pin in Open)
        {
            if (ReferenceEquals(pin, this)) continue;
            var b = pin.WindowBounds;
            targets.Add(new RectI(b.X + pin._frame, b.Y + pin._frame, b.Width - pin._frame * 2, b.Height - pin._frame * 2));
        }
        // Other programs' windows, and the screens themselves. Pins show up in the window list
        // too, frame included; this one is dropped, the others only add a second, nearby edge.
        foreach (var r in WindowFinder.Snapshot().Rects)
            if (r != self) targets.Add(r);
        foreach (var m in Monitors.Enumerate()) targets.Add(m.Bounds);
        return targets;
    }

    private bool OnKeyDown(VIRTUAL_KEY key, int scan)
    {
        bool ctrl = IsKeyDown(VIRTUAL_KEY.VK_CONTROL), shift = IsKeyDown(VIRTUAL_KEY.VK_SHIFT);
        var bounds = WindowBounds;

        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE:
                if (shift) Discard(); else Close();
                return true;
            case VIRTUAL_KEY.VK_SPACE:
                // Space opens the annotation tools (spec 03 §3.3).
                Annotate?.Invoke(this);
                return true;
            case VIRTUAL_KEY.VK_LEFT: Nudge(bounds.X - 1, bounds.Y); return true;
            case VIRTUAL_KEY.VK_RIGHT: Nudge(bounds.X + 1, bounds.Y); return true;
            case VIRTUAL_KEY.VK_UP: Nudge(bounds.X, bounds.Y - 1); return true;
            case VIRTUAL_KEY.VK_DOWN: Nudge(bounds.X, bounds.Y + 1); return true;
            case VIRTUAL_KEY.VK_OEM_PLUS or VIRTUAL_KEY.VK_ADD:
                if (ctrl) SetOpacity(_opacity + OpacityStep); else ZoomBy(1);
                return true;
            case VIRTUAL_KEY.VK_OEM_MINUS or VIRTUAL_KEY.VK_SUBTRACT:
                if (ctrl) SetOpacity(_opacity - OpacityStep); else ZoomBy(-1);
                return true;
        }

        if (ctrl)
        {
            switch (scan)
            {
                case ScanW: Close(); return true;
                case ScanC when shift: CopyText(); return true;
                case ScanC: CopyImage(); return true;
                case ScanV: ReplaceFromClipboard(); return true;
                case ScanS when shift: ImageOutput.QuickSave(_pixels, _width, _height, null); return true;
                case ScanS: SaveAs(); return true;
            }
            return false;
        }

        switch (scan)
        {
            case Scan1: Transform(ImageOps.RotateClockwise(_pixels, _width, _height), _height, _width); return true;
            case Scan2: Transform(ImageOps.RotateCounterClockwise(_pixels, _width, _height), _height, _width); return true;
            case Scan3: Transform(ImageOps.FlipHorizontal(_pixels, _width, _height), _width, _height); return true;
            case Scan4: Transform(ImageOps.FlipVertical(_pixels, _width, _height), _width, _height); return true;
            case Scan5: Transform(ImageOps.Grayscale(_pixels), _width, _height); return true;
            case Scan6: Transform(ImageOps.Invert(_pixels), _width, _height); return true;
        }
        return false;
    }

    private void CopyImage() => ClipboardImage.Set(Handle, _pixels, _width, _height);

    private void CopyText()
    {
        if (SourceText is not null) ClipboardText.Set(Handle, SourceText);
    }

    private void SaveAs()
    {
        if (ImageOutput.AskSavePath(Handle, null) is { } path)
            ImageOutput.SaveInBackground(path, _pixels, _width, _height, "Pin saved");
    }

    private void Reset()
    {
        if (_thumbnail) SetThumbnail(false, null, save: false);
        SetZoom(1.0);
        SetOpacity(1.0);
    }

    private void Nudge(int x, int y)
    {
        MoveTo(x, y);
        PinStore.SaveManifest();
    }

    private void ReplaceFromClipboard()
    {
        // Ctrl+V on a pin swaps its content for what is on the clipboard (spec 03 §3.3).
        if (PinContent.FromClipboard(Handle, _scale) is not [var content, ..]) return;
        SourceText = content.SourceText;
        Kind = content.Kind;
        SetImage(content.Pixels, content.Width, content.Height);
    }

    private void SetImage(byte[] pixels, int width, int height)
    {
        if (_thumbnail) SetThumbnail(false, null, save: false);
        _image.Dispose();
        _pixels = pixels;
        _width = width;
        _height = height;
        _image = ToFrame(pixels, width, height);
        ResizeToView();
        PinStore.SaveImage(this);
        PinStore.SaveManifest();
    }

    private void ResizeToView()
    {
        var (w, h) = ImageSize;
        PInvoke.SetWindowPos(Handle, default, 0, 0, w + _frame * 2, h + _frame * 2,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        Invalidate();
    }

    private void MoveTo(int x, int y) => PInvoke.SetWindowPos(Handle, default, x, y, 0, 0,
        SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    private void ApplyOpacity() => PInvoke.SetLayeredWindowAttributes(Handle, default,
        (byte)Math.Round(_opacity * 255), LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);

    private void Invalidate() => PInvoke.InvalidateRect(Handle, (RECT*)null, false);

    /// <summary>Size of the whole image at the current zoom.</summary>
    private (int Width, int Height) ImageSize => (
        Math.Max(1, (int)Math.Round(_width * _zoom)),
        Math.Max(1, (int)Math.Round(_height * _zoom)));

    private static Frame ToFrame(byte[] bgra, int width, int height)
    {
        var image = Frame.Create(new RectI(0, 0, width, height));
        fixed (byte* src = bgra)
            Buffer.MemoryCopy(src, image.Pixels, (long)image.Stride * height, (long)width * height * 4);
        return image;
    }

    private void Paint()
    {
        var dc = PInvoke.BeginPaint(Handle, out var ps);
        try
        {
            var bounds = WindowBounds;
            int f = _frame, w = bounds.Width - f * 2, h = bounds.Height - f * 2;

            uint rgb = _active ? ActiveFrameRgb : InactiveFrameRgb;
            // COLORREF byte order is 0x00BBGGRR.
            var color = new COLORREF(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF));
            var brush = PInvoke.CreateSolidBrush(color);
            Fill(dc, brush, 0, 0, w + f * 2, f);
            Fill(dc, brush, 0, h + f, w + f * 2, f);
            Fill(dc, brush, 0, f, f, h);
            Fill(dc, brush, w + f, f, f, h);
            PInvoke.DeleteObject(brush);

            if (!_thumbnail && w == _width && h == _height)
            {
                PInvoke.BitBlt(dc, f, f, w, h, _image.DC, 0, 0, ROP_CODE.SRCCOPY);
                return;
            }

            // The part of the original image that is visible: all of it, or the thumbnail's window onto it.
            int sx = 0, sy = 0, sw = _width, sh = _height;
            if (_thumbnail)
            {
                sx = (int)Math.Round(_thumbOffset.X / _zoom);
                sy = (int)Math.Round(_thumbOffset.Y / _zoom);
                sw = Math.Clamp((int)Math.Round(w / _zoom), 1, _width - sx);
                sh = Math.Clamp((int)Math.Round(h / _zoom), 1, _height - sy);
            }
            PInvoke.SetStretchBltMode(dc, STRETCH_BLT_MODE.HALFTONE);
            PInvoke.SetBrushOrgEx(dc, 0, 0, null);
            PInvoke.StretchBlt(dc, f, f, w, h, _image.DC, sx, sy, sw, sh, ROP_CODE.SRCCOPY);
        }
        finally
        {
            PInvoke.EndPaint(Handle, in ps);
        }
    }

    private static void Fill(HDC dc, HBRUSH brush, int x, int y, int w, int h)
    {
        var r = new RECT { left = x, top = y, right = x + w, bottom = y + h };
        PInvoke.FillRect(dc, &r, brush);
    }
}
