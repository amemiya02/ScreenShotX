using System.Diagnostics.CodeAnalysis;
using ScreenShotX.App.Capture;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Pin;

/// <summary>
/// A pin: a borderless, topmost little window kept out of the Alt-Tab list (spec 03).
///
/// Closing, hiding and destroying are three different things (spec 03 §3.4): a closed pin is
/// hidden and can be brought back with the paste key, up to a limit; "hide all" keeps every pin
/// and only stops showing them; destroying is final. Everything that changes a pin ends with
/// <see cref="PinStore.Save"/>, which brings the files up to date a moment later.
///
/// Every pin belongs to a group and only the current group's pins are shown (spec 03 §3.5);
/// the windows of the other groups exist, hidden. The parts of this class: groups, selection
/// and the commands on several pins in <c>PinWindow.Groups.cs</c>, drawing in
/// <c>PinWindow.Drawing.cs</c>, the context menu in <c>PinWindow.Menu.cs</c>.
///
/// The frame around the image and the zoom and opacity steps are provisional: the spec has no
/// values for them yet.
/// </summary>
internal sealed unsafe partial class PinWindow : Win32Window
{
    private const string ClassName = "ScreenShotX.Pin";
    private const float FrameDip = 2f;
    private const float ShadowDip = 8f;
    private const float EdgeDip = 6f;
    // The active pin's frame is the system accent colour (Theme); selected pins stay orange so the two never look alike.
    private static uint ActiveFrameRgb => Theme.Accent;
    private const uint InactiveFrameRgb = 0x8A8A8A;
    private const uint SelectedFrameRgb = 0xFF8A00;
    private const double ZoomStep = 0.1;
    private const double OpacityStep = 0.1, MinOpacity = 0.1;
    private const nuint FlashTimer = 1, AnimationTimer = 2, DesktopTimer = 3;
    private const uint FlashMilliseconds = 350;
    private const uint DropMessage = PInvoke.WM_APP + 1, ScaleMessage = PInvoke.WM_APP + 2;
    // Bit 30 of a key message: the key was down already.
    private const nint HeldKey = 1 << 30;
    // More files than this at once are pinned only after a question (spec 03 §3.2).
    private const int FilesWithoutAsking = 10;

    private const int ScanC = 0x2E, ScanS = 0x1F, ScanV = 0x2F, ScanW = 0x11, ScanA = 0x1E, ScanD = 0x20, ScanP = 0x19;
    private const int Scan1 = 0x02, Scan2 = 0x03, Scan3 = 0x04, Scan4 = 0x05, Scan5 = 0x06, Scan6 = 0x07;

    // Every pin that exists and is not closed, of every group, back to front: the last is on top.
    private static readonly List<PinWindow> Open = new();
    private static readonly List<PinWindow> Closed = new();
    private static bool _allHidden;

    // The scale factor of the screen the pin is on, the width of the thin frame there, and how far
    // the window reaches beyond the picture: the thin frame, or the shadow when the pin has one.
    private float _scale;
    private int _line, _frame;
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
    private RectI _dragStart;
    private Edges _resizing;
    private List<RectI>? _snapTargets;
    // A soft shadow around the pin instead of the thin frame (spec 03 §3.3 "shadow switch").
    private bool _shadow;
    private bool _smoothScaling = true;
    // The zoom a reset replaced, so that a second reset right after it brings it back (spec 03 §3.3).
    private double? _zoomBeforeReset;
    // What the pin was made from, to recognise the same content pinned again (spec 03 §3.2).
    private ulong _fingerprint;
    // Restored and not brought to the front since. These are the first in Open, in their saved
    // order, and the rest of the restored pins belong right on top of them.
    private bool _inPlace;

    [Flags]
    private enum Edges
    {
        None = 0,
        Left = 1,
        Top = 2,
        Right = 4,
        Bottom = 8,
    }

    private PinWindow(string id, PinContent content, PointI origin, float scale, double zoom, bool shadow)
    {
        Id = id;
        _zoom = zoom;
        Take(content);
        _shadow = shadow;
        Measure(scale);
        // Layered so the shadow, the opacity and a picture with transparency show what is behind.
        // The window has no bitmap until it is drawn for the first time.
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_LAYERED,
            BoundsAt(origin), doubleClicks: true);
        DisableInputMethod();
        PinDrop.Register(this);
        Play();
    }

    /// <summary>Opens the annotation tools on a pin; set by the app, which owns the editor. False when that is not possible.</summary>
    public static Func<PinWindow, bool>? Annotate { get; set; }

    /// <summary>
    /// The pins of the current group that are not closed, whether shown or hidden by "hide all".
    /// Back to front.
    /// </summary>
    public static IReadOnlyList<PinWindow> All => Open.Where(p => p.Group == CurrentGroup).ToList();

    /// <summary>The same for every group.</summary>
    public static IReadOnlyList<PinWindow> Everything => Open;

    /// <summary>How many pins, at the start of <see cref="Everything"/>, were restored and are still in their saved order.</summary>
    public static int RestoredInPlace => Open.FindLastIndex(p => p._inPlace) + 1;

    public static int ClosedCount => Closed.Count;

    public static bool AllHidden => _allHidden;

    /// <summary>Stable name of the pin: an upper-case UUID (spec 03 §3.10).</summary>
    public string Id { get; }

    /// <summary>
    /// Names of the pin's files inside the pins folder: the picture and, for an animated pin, the
    /// animation (spec 03 §3.10). A changed picture gets a new name, so that the file the manifest
    /// on the disk names is there and whole until the next manifest is.
    /// </summary>
    public string ImageFile { get; private set; } = "";
    private string? _animationFile;

    /// <summary>The pin's files by name, and how each is written.</summary>
    public IEnumerable<KeyValuePair<string, Action<string>>> Files
    {
        get
        {
            // The picture of an animated pin is its first frame, as it is in the animation's file.
            var (pixels, width, height) = _animation is { } a ? (a.FirstFrame, a.BaseWidth, a.BaseHeight) : (_pixels, _width, _height);
            yield return new(ImageFile, path => ImageCodec.Save(path, pixels, width, height, keepAlpha: true));
            if (_animation is { } animation) yield return new(_animationFile!, path => SafeFile.WriteBytes(path, animation.File));
        }
    }

    /// <summary>The text this pin was made from, if any; it can be copied back out (spec 03 §3.3).</summary>
    public string? SourceText { get; private set; }

    /// <summary>What the pin was made from.</summary>
    public PinKind Kind { get; private set; }

    /// <summary>The group the pin belongs to (spec 03 §3.5).</summary>
    public string Group { get; private set; } = PinManifest.DefaultGroup;

    public double Zoom => _zoom;
    public double Opacity => _opacity;
    public bool ClickThrough => _clickThrough;
    public bool IsThumbnail => _thumbnail;
    public bool SmoothScaling => _smoothScaling;
    public bool Shadow => _shadow;

    /// <summary>How far the window reaches beyond the picture on each side: the frame or the shadow.</summary>
    public int FrameMargin => _frame;
    public (int Width, int Height) ImagePixels => (_width, _height);

    /// <summary>
    /// The pin's picture as an opaque image: where it has transparency, over white. This is what
    /// the annotation editor works on.
    /// </summary>
    public byte[] Pixels => _alpha ? AlphaImage.Flatten(_pixels) : _pixels;

    // ---- Creating ----

    /// <summary>Creates a pin from a top-down BGRA image with its top-left corner at imageTopLeft (virtual screen coordinates).</summary>
    public static PinWindow Create(byte[] bgra, int width, int height, PointI imageTopLeft, float scale) =>
        Create(new PinContent(bgra, width, height, null), imageTopLeft, scale);

    public static PinWindow Create(PinContent content, PointI imageTopLeft, float scale)
    {
        var settings = AppSettings.Current;
        var pin = new PinWindow(PinRecord.NewId(), content, imageTopLeft, scale, 1, settings.PinShadow)
        {
            Group = CurrentGroup,
            _background = settings.PinBackgroundMode,
            _smoothScaling = settings.PinSmoothScaling,
            _opacity = Math.Clamp(settings.PinDefaultOpacity / 100.0, MinOpacity, 1.0),
        };
        pin.NameFiles(pin.Id);
        if (!pin.DrawFirst())
        {
            pin.Destroy();
            throw new InsufficientMemoryException("There is no memory to show another pin");
        }
        Open.Add(pin);
        // While only some pins are shown, a new one is one of them.
        _solo?.Add(pin);
        // A new pin is something the user asked to see: end "hide all" rather than create it invisibly.
        if (_allHidden) ToggleAll();
        if (settings.PinActivateOnCreate)
        {
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOW);
            // A new pin becomes the active one, so Esc and the wheel work on it straight away.
            PInvoke.SetForegroundWindow(pin.Handle);
        }
        else
        {
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOWNA);
        }
        // Unless pins are to show on every virtual desktop, the pin stays on the one it was made on.
        if (!settings.PinOnAllSpaces) pin.SetOneDesktop(true);
        PinStore.Save();
        return pin;
    }

    /// <summary>
    /// Makes the window of a saved pin again, on top of those restored before and below any made
    /// or used since, without taking the focus. It is shown only if the pin belongs to the
    /// current group and the pins are not hidden.
    /// </summary>
    /// <param name="content">What <see cref="PinContent.Stored"/> read for the record.</param>
    /// <param name="screens">The monitors now: a pin entirely off all of them is moved back onto one.</param>
    public static PinWindow Restore(PinRecord record, PinContent content, IReadOnlyList<MonitorInfo> screens)
    {
        // baseSize is the size at 100 % in the writer's units; an image file of another size
        // (a Retina picture from macOS, say) keeps its look by folding the difference into the zoom.
        int fileWidth = record.QuarterTurns % 2 == 0 ? content.Width : content.Height;
        double zoom = PinRecord.FitZoom(record.Zoom * record.BaseWidth / fileWidth, content.Width, content.Height);

        var origin = record.Origin;
        var view = new RectI(origin.X, origin.Y, Math.Max(1, (int)Math.Round(content.Width * zoom)), Math.Max(1, (int)Math.Round(content.Height * zoom)));
        if (!screens.Any(m => !m.Bounds.Intersect(view).IsEmpty))
        {
            var primary = Monitors.Primary(screens);
            origin = PinPlacement.Centered(primary.Bounds, view.Width, view.Height);
            Log.Info("A restored pin was off every screen and was moved back");
        }

        var pin = new PinWindow(record.Id, content, origin, Monitors.ScaleAt(screens, origin), zoom, record.Shadow)
        {
            Group = record.Group,
            ImageFile = record.ImageFile,
            _animationFile = content.Animation is null ? null : record.AnimationFile,
            _smoothScaling = record.SmoothScaling,
            _background = record.Background ?? AppSettings.Current.PinBackgroundMode,
            _opacity = Math.Clamp(record.Opacity / 100.0, MinOpacity, 1.0),
            _inPlace = true,
        };
        // A still picture was turned for good: that is another picture than the file has.
        if (record.IsOriented && content.Animation is null) pin.NameFiles(NewName(record.Id));
        if (record.ClickThrough) pin.SetClickThrough(true);
        if (record.Thumbnail)
        {
            // The anchor is the point of the zoomed image the thumbnail is centred on.
            PointI? around = record.ThumbnailAnchor is { } anchor ? new PointI(anchor.X + pin._frame, anchor.Y + pin._frame) : null;
            pin.SetThumbnail(true, around);
        }
        if (record.Desktop is { } desktop) pin.SetOneDesktop(true, desktop);

        int place = RestoredInPlace;
        Open.Insert(place, pin);
        if (pin.ShouldShow) pin.ShowOnTop(below: place + 1 < Open.Count ? Open[place + 1].Handle : default);
        return pin;
    }

    /// <summary>
    /// The paste key (spec 03 §3.1, §3.4): bring back the most recently closed pin if there is
    /// one, otherwise pin what is on the clipboard. Returns the pin shown, or null if there was
    /// nothing to do.
    /// </summary>
    public static PinWindow? PasteOrRestore(HWND clipboardOwner, PointI? at = null) => WithMemory(() => Paste(clipboardOwner, at));

    private static PinWindow? Paste(HWND clipboardOwner, PointI? at)
    {
        if (Closed.Count > 0)
        {
            var pin = Closed[^1];
            Closed.RemoveAt(Closed.Count - 1);
            // A group that was closed in the meantime cannot take the pin back.
            if (!GroupNames.Contains(pin.Group)) pin.Group = CurrentGroup;
            Open.Add(pin);
            // The pin comes back where it belongs, and the user asked to see it.
            if (pin.Group != CurrentGroup) SwitchGroup(pin.Group, flash: false);
            _solo?.Add(pin);
            if (_allHidden) ToggleAll();
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOW);
            PInvoke.SetForegroundWindow(pin.Handle);
            pin.SyncDesktop(shownAgain: true);
            PinStore.Save();
            Log.Info("Closed pin restored");
            return pin;
        }

        var monitor = Monitors.At();
        var offered = OfferedContent.OnClipboard(clipboardOwner);
        var contents = PinContent.From(offered, monitor.Scale);
        if (offered.Files.Count > 1) return MayPin(offered.Files.Count) ? CreateAll(contents, monitor, at, "clipboard") : null;

        if (contents.FirstOrDefault() is not { } content)
        {
            Log.Info("Paste: nothing on the clipboard that can be pinned");
            return null;
        }
        if (DuplicateOf(content) is { } shown)
        {
            // A copied image file that is pinned already: the second pin is its path, where
            // paths may be pinned at all (spec 03 §3.2).
            if (content.FilePath is { } path && ClipboardRules.PinsFilePaths(AppSettings.Current)
                && PinContent.FromPath(path, monitor.Scale) is { } asPath && DuplicateOf(asPath) is null)
                return CreateAll([asPath], monitor, at, "clipboard (file path)");
            // The same content is on screen already: point at it instead of piling up copies.
            Log.Info("Paste: the clipboard content is already pinned");
            shown.ShowOnTop();
            shown.Flash();
            PinHint.Show(Strings.HintAlreadyPinned);
            return shown;
        }
        return CreateAll([content], monitor, at, "clipboard");
    }

    /// <summary>
    /// Pins the given text as an image. With detectColor a colour value becomes a colour card
    /// (spec 03 §3.2); the pin command never asks for that (spec 04 §4.7).
    /// </summary>
    public static PinWindow? CreateFromText(string text, PointI? at = null, bool detectColor = false) => WithMemory(() =>
    {
        var monitor = Monitors.At();
        return PinContent.FromText(text, monitor.Scale, detectColor) is { } content ? CreateAll([content], monitor, at, "text") : null;
    });

    /// <summary>Pins image files. Several are laid out in a cascade so none hides another completely.</summary>
    public static void CreateFromFiles(IReadOnlyList<string> files, PointI? at = null)
    {
        var monitor = Monitors.At();
        if (MayPin(files.Count)) CreateAll(PinContent.FromFiles(files, monitor.Scale, pathAsText: true), monitor, at, "files");
    }

    private static bool MayPin(int files) => files <= FilesWithoutAsking || Ask(string.Format(Strings.ConfirmPinMany, files));

    // Files are read one by one as their turn comes: each picture is on the screen before the next is in memory.
    private static PinWindow? CreateAll(IEnumerable<PinContent> contents, MonitorInfo monitor, PointI? at, string source)
    {
        int step = (int)MathF.Round(24 * monitor.Scale);
        PinWindow? last = null;
        int count = 0;
        try
        {
            foreach (var content in contents)
            {
                var origin = at ?? PinPlacement.Centered(monitor.Bounds, content.Width, content.Height);
                last = Create(content, new PointI(origin.X + count * step, origin.Y + count * step), monitor.Scale);
                count++;
            }
        }
        catch (OutOfMemoryException ex)
        {
            NoMemory(ex);
        }
        Log.Info($"{count} pins made from {source}");
        return last;
    }

    /// <summary>Does something with a picture from outside, which can be of any size: when it is too large for the memory the user is told.</summary>
    private static T? WithMemory<T>(Func<T?> work)
    {
        try
        {
            return work();
        }
        catch (OutOfMemoryException ex)
        {
            NoMemory(ex);
            return default;
        }
    }

    private static void NoMemory(OutOfMemoryException ex)
    {
        Log.Error("There is no memory for a pin", ex);
        PinHint.Show(Strings.HintNoMemory);
    }

    // ---- All pins ----

    /// <summary>Shows or hides all pins.</summary>
    public static void SetAllVisible(bool visible)
    {
        if (_allHidden == visible) ToggleAll();
    }

    /// <summary>
    /// Hides every pin, or shows the current group's again in their stacking order, without
    /// changing which window has focus (spec 03 §3.4).
    /// </summary>
    public static void ToggleAll()
    {
        // "Show all" means all: it also ends showing only some of them.
        _solo = null;
        _allHidden = !_allHidden;
        ApplyVisibility();
        PinStore.Save();
    }

    /// <summary>Used when restoring: the pins were hidden when the app last exited.</summary>
    public static void RestoreAllHidden(bool hidden) => _allHidden = hidden;

    /// <summary>Destroys every pin of every group for good, including closed ones and their files.</summary>
    public static void DestroyAll()
    {
        Selection.Clear();
        _solo = null;
        foreach (var pin in Open.Concat(Closed).ToArray()) pin.Destroy();
    }

    /// <summary>
    /// The app is exiting: pins still closed are destroyed, the others stay on disk for the next
    /// start (spec 03 §3.4).
    /// </summary>
    public static void ShutDown()
    {
        // What the windows do while they go away is no change to the pins.
        PinStore.Close();
        DestroyAll();
    }

    /// <summary>
    /// The click-through hotkey (spec 03 §3.3): toggles the pin under the pointer; with no pin
    /// there, makes every pin clickable again.
    /// </summary>
    public static void ToggleClickThroughAtCursor()
    {
        PInvoke.GetCursorPos(out var pt);
        var cursor = new PointI(pt.X, pt.Y);
        var target = All.LastOrDefault(p => p.ShouldShow && p.WindowBounds.Contains(cursor));
        if (target is not null)
        {
            target.SetClickThrough(!target._clickThrough);
            // A one-line hint, since nothing else shows the change (spec 03 §3.3).
            PinHint.Show(target._clickThrough ? Strings.HintClickThroughOn : Strings.HintClickThroughOff);
            return;
        }
        ClickThroughOffAll();
    }

    /// <summary>True if any pin, of any group, lets the mouse through.</summary>
    public static bool AnyClickThrough => Open.Any(p => p._clickThrough);

    /// <summary>Makes every pin clickable again (spec 03 §3.3). Returns whether any was not.</summary>
    public static bool ClickThroughOffAll()
    {
        bool any = AnyClickThrough;
        foreach (var pin in Open) pin.SetClickThrough(false);
        if (any) PinHint.Show(Strings.HintClickThroughAllOff);
        return any;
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

    // The image area on screen, without the frame.
    private RectI ImageBounds
    {
        get
        {
            var b = WindowBounds;
            return new RectI(b.X + _frame, b.Y + _frame, b.Width - _frame * 2, b.Height - _frame * 2);
        }
    }

    private bool ShouldShow => !_allHidden && Group == CurrentGroup && (_solo is null || _solo.Contains(this));

    /// <summary>Closes the pin: it disappears but can still be brought back with the paste key.</summary>
    public void Close()
    {
        if (!Open.Remove(this)) return;
        Selection.Remove(this);
        _inPlace = false;
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_HIDE);
        LeaveSolo();
        Closed.Add(this);
        // Beyond the limit the oldest closed pins are gone for good.
        while (Closed.Count > Math.Max(0, AppSettings.Current.MaxRecoverableClosedPins)) Closed[0].Destroy();
        PinStore.Save();
    }

    /// <param name="anchor">
    /// A point of the window that stays where it is on screen while the size changes; null
    /// keeps the top-left corner in place (spec 03 §3.3 "zoom at the mouse pointer").
    /// </param>
    public void SetZoom(double zoom, PointI? anchor = null)
    {
        zoom = PinRecord.FitZoom(zoom, _width, _height);
        if (zoom == _zoom && !_thumbnail) return;
        var origin = ImageOrigin;
        var (oldWidth, oldHeight) = ImageSize;
        var before = (_zoom, _thumbnail);
        // The point within the whole picture, also when the window shows only a part of it.
        PointI? point = anchor is { } a ? new PointI(a.X - _frame + (_thumbnail ? _thumbOffset.X : 0), a.Y - _frame + (_thumbnail ? _thumbOffset.Y : 0)) : null;
        (_zoom, _thumbnail) = (zoom, false);
        var (width, height) = ImageSize;
        if (!Place(point is { } p ? PinPlacement.KeepAnchor(origin, p, oldWidth, oldHeight, width, height) : origin))
        {
            (_zoom, _thumbnail) = before;
            return;
        }
        _zoomBeforeReset = null;
        PinStore.Save();
    }

    public void SetOpacity(double opacity)
    {
        // The smallest steps of a touchpad add up, and ten steps of a tenth are a whole.
        opacity = Math.Clamp(Math.Round(opacity, 6), MinOpacity, 1.0);
        if (opacity == _opacity) return;
        _opacity = opacity;
        ShowOpacity();
        PinStore.Save();
    }

    /// <summary>
    /// Replaces the image with a changed version of itself (recoloured, annotated). An animated
    /// pin becomes a still picture by this: the change was made to the frame that was showing.
    /// </summary>
    public void Transform(byte[] pixels, int width, int height)
    {
        SetContent(new PinContent(pixels, width, height, SourceText, Kind));
        // No longer what was pinned: the same clipboard content may be pinned again.
        _fingerprint = 0;
    }

    /// <summary>A click-through pin ignores the mouse entirely; clicks reach whatever is underneath (spec 03 §3.3).</summary>
    public void SetClickThrough(bool on)
    {
        if (_clickThrough == on) return;
        _clickThrough = on;
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        style = on ? style | WINDOW_EX_STYLE.WS_EX_TRANSPARENT : style & ~WINDOW_EX_STYLE.WS_EX_TRANSPARENT;
        PInvoke.SetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)style);
        PinStore.Save();
    }

    /// <summary>When off, an enlarged pin shows its pixels as blocks, which keeps text sharp (spec 03 §3.3).</summary>
    public void SetSmoothScaling(bool on)
    {
        if (_smoothScaling == on) return;
        _smoothScaling = on;
        Refresh();
        PinStore.Save();
    }

    /// <summary>
    /// Thumbnail mode: the pin shrinks to a small square showing the part of the image around
    /// around (a point in the window; the middle of the image when null). The picture does not move
    /// on screen; leaving the mode puts the window back where it was.
    /// </summary>
    public void SetThumbnail(bool on, PointI? around)
    {
        if (_thumbnail == on) return;
        var origin = ImageOrigin;
        _thumbnail = on;
        if (on)
        {
            var (width, height) = ImageSize;
            var (viewWidth, viewHeight) = ViewSize;
            var centre = around is { } a ? new PointI(a.X - _frame, a.Y - _frame) : new PointI(width / 2, height / 2);
            _thumbOffset = new PointI(centre.X - viewWidth / 2, centre.Y - viewHeight / 2);
        }
        PlaceOrShrink(origin);
        PinStore.Save();
    }

    /// <summary>The pin as the manifest records it. Turns and flips of a still picture are already in it, so they are written as 0 / false.</summary>
    public PinRecord ToRecord()
    {
        var view = ImageBounds;
        return new PinRecord
        {
            Id = Id,
            Kind = Kind,
            ImageFile = ImageFile,
            Origin = ImageOrigin,
            // An animated pin's files are stored as they came; its turns and flips are in the record.
            BaseWidth = _animation?.BaseWidth ?? _width,
            BaseHeight = _animation?.BaseHeight ?? _height,
            QuarterTurns = _animation?.Orientation.QuarterTurns ?? 0,
            FlippedHorizontally = _animation?.Orientation.FlippedHorizontally ?? false,
            AnimationFile = _animationFile,
            Desktop = DesktopForRecord(),
            Zoom = _zoom,
            Opacity = (int)Math.Round(_opacity * 100),
            Shadow = _shadow,
            SmoothScaling = _smoothScaling,
            ClickThrough = _clickThrough,
            Thumbnail = _thumbnail,
            // The middle of the thumbnail, from the top-left corner of the zoomed image (spec 03 §3.9).
            ThumbnailAnchor = _thumbnail ? new PointI(_thumbOffset.X + view.Width / 2, _thumbOffset.Y + view.Height / 2) : null,
            // Only an image with transparency has a background mode worth keeping.
            Background = _alpha ? _background : null,
            SourceText = SourceText,
            Group = Group,
        };
    }

    // ---- Messages ----

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_CLOSE:
                // Alt+F4, or the taskbar button a pin has while it is fixed to one desktop.
                Close();
                return default;

            case PInvoke.WM_DPICHANGED:
                // Drawing the pin can be what brought it to the other screen: first let that end.
                PInvoke.PostMessage(Handle, ScaleMessage, default, default);
                return default;

            case ScaleMessage:
                Rescale();
                return default;

            case DropMessage:
                TakeDrop();
                return default;

            case PInvoke.WM_ACTIVATE:
                OnActivate((wParam.Value & 0xFFFF) != 0);
                return default;

            case PInvoke.WM_SETCURSOR:
                if ((lParam.Value & 0xFFFF) == PInvoke.HTCLIENT)
                {
                    PInvoke.SetCursor(PInvoke.LoadCursor(default, CursorShape()));
                    return (LRESULT)1;
                }
                break;

            case PInvoke.WM_LBUTTONDOWN:
                // The low word carries the modifier keys; 0x0008 is Ctrl.
                OnLeftDown(new PointI(LoInt16(lParam), HiInt16(lParam)), (wParam.Value & 0x0008) != 0);
                return default;

            case PInvoke.WM_MOUSEMOVE:
                if (_dragging) DragTo();
                return default;

            case PInvoke.WM_LBUTTONUP:
                if (_dragging) PInvoke.ReleaseCapture();
                return default;

            case PInvoke.WM_CAPTURECHANGED:
                if (_dragging && _moved) PinStore.Save();
                _dragging = false;
                _resizing = Edges.None;
                _snapTargets = null;
                return default;

            case PInvoke.WM_LBUTTONDBLCLK:
                // Shift + double-click toggles thumbnail mode; a plain double-click closes (spec 03 §3.3, §3.4).
                // With Ctrl it is just two clicks (spec 03 §3.6).
                if ((wParam.Value & 0x0008) != 0) ToggleSelected(this);
                else if (IsKeyDown(VIRTUAL_KEY.VK_SHIFT)) SetThumbnail(!_thumbnail, new PointI(LoInt16(lParam), HiInt16(lParam)));
                else CloseTargets();
                return default;

            case PInvoke.WM_MBUTTONUP:
                // Middle click: back to 100% size and fully opaque (spec 03 §3.3).
                foreach (var pin in Targets()) pin.Reset();
                return default;

            case PInvoke.WM_RBUTTONUP:
                // Shift + right click copies the text the pin was made from (spec 03 §3.3).
                if (IsKeyDown(VIRTUAL_KEY.VK_SHIFT) && SourceText is not null) CopyText();
                else ShowMenu();
                return default;

            case PInvoke.WM_MOUSEWHEEL:
                double notches = WheelDelta(wParam) / (double)PInvoke.WHEEL_DELTA;
                OnWheel(notches, (wParam.Value & 0x0008) != 0);
                return default;

            case PInvoke.WM_KEYDOWN:
                var key = (VIRTUAL_KEY)(ushort)wParam.Value;
                int scan = ScanCode(wParam, lParam);
                // Held down, a key that moves or scales goes on. Any other acts once: a held Esc
                // must not close the next pin and the one after it.
                if ((lParam.Value & HeldKey) != 0 && !ActsWhileHeld(key, scan)) return default;
                if (HandleKey(key, scan, IsKeyDown(VIRTUAL_KEY.VK_CONTROL), IsKeyDown(VIRTUAL_KEY.VK_SHIFT))) return default;
                break;

            case PInvoke.WM_TIMER:
                if (wParam.Value == FlashTimer)
                {
                    PInvoke.KillTimer(Handle, FlashTimer);
                    _flashing = false;
                    ShowOpacity();
                }
                else if (wParam.Value == AnimationTimer) NextFrame();
                else if (wParam.Value == DesktopTimer)
                {
                    PInvoke.KillTimer(Handle, DesktopTimer);
                    SyncDesktop(again: false);
                }
                return default;

            case PInvoke.WM_DESTROY:
                PinDrop.Revoke(this);
                break;

            case PInvoke.WM_NCDESTROY:
                Open.Remove(this);
                Closed.Remove(this);
                Selection.Remove(this);
                LeaveSolo();
                _surface?.Dispose();
                _surface = null;
                PinStore.Save();
                break;
        }
        return Default(msg, wParam, lParam);
    }

    private void OnActivate(bool active)
    {
        _active = active;
        if (active)
        {
            // The pin that last took the keyboard is in front: that is also the order in which
            // the pins are saved and come back (spec 03 §3.9).
            int index = Open.IndexOf(this);
            if (!_arranging && index >= 0 && index != Open.Count - 1)
            {
                Open.RemoveAt(index);
                Open.Add(this);
                _inPlace = false;
                PinStore.Save();
            }
        }
        Refresh();
    }

    private void OnLeftDown(PointI at, bool ctrl)
    {
        if (ctrl)
        {
            // Mod + click adds the pin to the selection or takes it out (spec 03 §3.6).
            ToggleSelected(this);
            return;
        }
        // A plain click on a pin outside the selection ends the selection.
        if (!IsSelected) ClearSelection();

        _dragging = true;
        _moved = false;
        _snapTargets = null;
        _resizing = EdgeAt(at);
        PInvoke.GetCursorPos(out _dragCursor);
        foreach (var pin in Targets())
        {
            pin._dragStart = pin.WindowBounds;
            pin._dragOrigin = new PointI(pin._dragStart.X, pin._dragStart.Y);
        }
        PInvoke.SetCapture(Handle);
    }

    private void OnWheel(double notches, bool ctrl)
    {
        if (ctrl)
        {
            foreach (var pin in Targets()) pin.SetOpacity(pin._opacity + notches * OpacityStep);
            return;
        }
        foreach (var pin in Targets()) pin.SetZoom(pin._zoom + notches * ZoomStep, pin.PointerAnchor());
    }

    /// <summary>
    /// Where the pointer is in this window, if it is over it and "zoom at the pointer" is on;
    /// otherwise null, and zooming keeps the top-left corner (spec 03 §3.3).
    /// </summary>
    private PointI? PointerAnchor()
    {
        if (!AppSettings.Current.PinZoomAtPointer) return null;
        PInvoke.GetCursorPos(out var pt);
        var bounds = WindowBounds;
        return bounds.Contains(new PointI(pt.X, pt.Y)) ? new PointI(pt.X - bounds.X, pt.Y - bounds.Y) : null;
    }

    // The edges a point of the window is on, for resizing by dragging (spec 03 §3.3). The band
    // is thin and never more than a quarter of the pin, so a small pin can still be dragged.
    private Edges EdgeAt(PointI at)
    {
        if (_thumbnail) return Edges.None;
        var bounds = WindowBounds;
        // The frame or shadow around the picture, and a little of the picture's own edge.
        int inside = Math.Min((int)MathF.Round(EdgeDip * _scale) - _line, Math.Min(bounds.Width - _frame * 2, bounds.Height - _frame * 2) / 4);
        int band = _frame + Math.Max(0, inside);
        var edges = Edges.None;
        if (at.X < band) edges |= Edges.Left;
        else if (at.X >= bounds.Width - band) edges |= Edges.Right;
        if (at.Y < band) edges |= Edges.Top;
        else if (at.Y >= bounds.Height - band) edges |= Edges.Bottom;
        return edges;
    }

    private PCWSTR CursorShape()
    {
        PInvoke.GetCursorPos(out var pt);
        var bounds = WindowBounds;
        var edges = _dragging ? _resizing : EdgeAt(new PointI(pt.X - bounds.X, pt.Y - bounds.Y));
        return edges switch
        {
            Edges.Left or Edges.Right => PInvoke.IDC_SIZEWE,
            Edges.Top or Edges.Bottom => PInvoke.IDC_SIZENS,
            (Edges.Left | Edges.Top) or (Edges.Right | Edges.Bottom) => PInvoke.IDC_SIZENWSE,
            (Edges.Right | Edges.Top) or (Edges.Left | Edges.Bottom) => PInvoke.IDC_SIZENESW,
            _ => PInvoke.IDC_ARROW,
        };
    }

    private void DragTo()
    {
        PInvoke.GetCursorPos(out var now);
        int dx = now.X - _dragCursor.X, dy = now.Y - _dragCursor.Y;
        if (_resizing != Edges.None)
        {
            ResizeBy(dx, dy);
            return;
        }
        int x = _dragOrigin.X + dx, y = _dragOrigin.Y + dy;

        // Shift while dragging lines the pin up with other pins and windows (spec 03 §3.3).
        int distance = (int)MathF.Round(AppSettings.Current.PinSnapDistance * _scale);
        if (IsKeyDown(VIRTUAL_KEY.VK_SHIFT) && distance > 0)
        {
            var bounds = WindowBounds;
            _snapTargets ??= SnapTargets();
            // Snap the image itself, not the frame around it.
            var image = new RectI(x + _frame, y + _frame, bounds.Width - _frame * 2, bounds.Height - _frame * 2);
            var snapped = Snapping.Snap(image, _snapTargets, distance);
            x = snapped.X - _frame;
            y = snapped.Y - _frame;
        }
        // Every selected pin moves by what this one moved (spec 03 §3.6).
        int movedX = x - _dragOrigin.X, movedY = y - _dragOrigin.Y;
        if (!_moved && movedX == 0 && movedY == 0) return;
        _moved = true;
        foreach (var pin in Targets()) pin.MoveTo(pin._dragOrigin.X + movedX, pin._dragOrigin.Y + movedY);
    }

    // Dragging an edge or a corner zooms the pin; the opposite side stays where it is.
    private void ResizeBy(int dx, int dy)
    {
        int startWidth = _dragStart.Width - _frame * 2, startHeight = _dragStart.Height - _frame * 2;
        double byWidth = _resizing.HasFlag(Edges.Left) ? startWidth - dx : _resizing.HasFlag(Edges.Right) ? startWidth + dx : double.NaN;
        double byHeight = _resizing.HasFlag(Edges.Top) ? startHeight - dy : _resizing.HasFlag(Edges.Bottom) ? startHeight + dy : double.NaN;
        // The shape is kept; on a corner the direction that moved further decides.
        double zoomX = byWidth / _width, zoomY = byHeight / _height;
        double zoom = double.IsNaN(zoomX) ? zoomY : double.IsNaN(zoomY) ? zoomX : Math.Abs(zoomX - _zoom) >= Math.Abs(zoomY - _zoom) ? zoomX : zoomY;
        zoom = PinRecord.FitZoom(zoom, _width, _height);
        if (zoom == _zoom) return;

        double before = _zoom;
        _zoom = zoom;
        var (w, h) = ImageSize;
        var origin = new PointI(
            _resizing.HasFlag(Edges.Left) ? _dragStart.Right - _frame - w : _dragStart.X + _frame,
            _resizing.HasFlag(Edges.Top) ? _dragStart.Bottom - _frame - h : _dragStart.Y + _frame);
        if (!Place(origin))
        {
            _zoom = before;
            return;
        }
        _zoomBeforeReset = null;
        _moved = true;
    }

    private List<RectI> SnapTargets()
    {
        // The pins that move along are no targets, and neither are their window rectangles.
        var moving = Targets();
        // Pins show up in the window list too, with their frame or shadow: they are left out
        // there, since a pin lines up with another pin's picture.
        var own = moving.Select(p => p._dragStart).Concat(Open.Select(p => p.WindowBounds)).ToHashSet();
        var targets = new List<RectI>();
        foreach (var pin in All)
            if (!moving.Contains(pin) && pin.ShouldShow) targets.Add(pin.ImageBounds);
        // Other programs' windows, and the screens themselves.
        foreach (var r in WindowFinder.Snapshot().Rects)
            if (!own.Contains(r)) targets.Add(r);
        foreach (var m in Monitors.Enumerate()) targets.Add(m.Bounds);
        return targets;
    }

    private bool ActsWhileHeld(VIRTUAL_KEY key, int scan) =>
        key is VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_DOWN
            or VIRTUAL_KEY.VK_OEM_PLUS or VIRTUAL_KEY.VK_ADD or VIRTUAL_KEY.VK_OEM_MINUS or VIRTUAL_KEY.VK_SUBTRACT
        || (_dragging && scan is ScanW or ScanA or ScanS or ScanD);

    /// <summary>A key pressed on the pin. Returns false for a key the pin has no use for.</summary>
    internal bool HandleKey(VIRTUAL_KEY key, int scan, bool ctrl, bool shift)
    {
        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE:
                if (shift) DiscardTargets(); else CloseTargets();
                return true;
            case VIRTUAL_KEY.VK_SPACE:
                // Space opens the annotation tools (spec 03 §3.3).
                OpenAnnotation();
                return true;
            case VIRTUAL_KEY.VK_LEFT: NudgeTargets(-1, 0); return true;
            case VIRTUAL_KEY.VK_RIGHT: NudgeTargets(1, 0); return true;
            case VIRTUAL_KEY.VK_UP: NudgeTargets(0, -1); return true;
            case VIRTUAL_KEY.VK_DOWN: NudgeTargets(0, 1); return true;
            case VIRTUAL_KEY.VK_OEM_PLUS or VIRTUAL_KEY.VK_ADD:
                OnWheel(1, ctrl);
                return true;
            case VIRTUAL_KEY.VK_OEM_MINUS or VIRTUAL_KEY.VK_SUBTRACT:
                OnWheel(-1, ctrl);
                return true;
        }

        if (ctrl)
        {
            switch (scan)
            {
                case ScanW: CloseTargets(); return true;
                case ScanA: SelectAll(); return true;
                case ScanC when shift: CopyText(); return true;
                case ScanC: CopyImage(); return true;
                case ScanV: ReplaceFromClipboard(); return true;
                case ScanS when shift: QuickSave(); return true;
                case ScanS: SaveAs(); return true;
                case ScanP when !shift: Print(); return true;
            }
            return false;
        }

        // With the left button held, W A S D move the pin a pixel at a time (spec 03 §3.3).
        if (_dragging && _resizing == Edges.None && scan is ScanW or ScanA or ScanS or ScanD)
        {
            int stepX = scan == ScanA ? -1 : scan == ScanD ? 1 : 0, stepY = scan == ScanW ? -1 : scan == ScanS ? 1 : 0;
            foreach (var pin in Targets()) pin._dragOrigin = new PointI(pin._dragOrigin.X + stepX, pin._dragOrigin.Y + stepY);
            DragTo();
            return true;
        }

        ImageChange? change = scan switch
        {
            Scan1 => (p, w, h) => (ImageOps.RotateClockwise(p, w, h), h, w),
            Scan2 => (p, w, h) => (ImageOps.RotateCounterClockwise(p, w, h), h, w),
            Scan3 => (p, w, h) => (ImageOps.FlipHorizontal(p, w, h), w, h),
            Scan4 => (p, w, h) => (ImageOps.FlipVertical(p, w, h), w, h),
            Scan5 => (p, w, h) => (ImageOps.Grayscale(p), w, h),
            Scan6 => (p, w, h) => (ImageOps.Invert(p), w, h),
            _ => null,
        };
        if (change is null) return false;
        foreach (var pin in Targets())
        {
            // Turning and mirroring keep an animation running; recolouring makes it a still picture.
            if (pin._animation is { } animation && scan is Scan1 or Scan2 or Scan3 or Scan4)
            {
                pin.Turn(animation.Changed(change, scan switch
                {
                    Scan1 => animation.Orientation.RotatedClockwise(),
                    Scan2 => animation.Orientation.RotatedCounterClockwise(),
                    Scan3 => animation.Orientation.FlippedLeftToRight(),
                    _ => animation.Orientation.FlippedTopToBottom(),
                }));
                continue;
            }
            var (pixels, width, height) = change(pin._pixels, pin._width, pin._height);
            pin.Transform(pixels, width, height);
        }
        return true;
    }

    private void OpenAnnotation()
    {
        if (Annotate is { } open && !open(this)) PinHint.Show(Strings.HintCannotAnnotate);
    }

    private void CopyImage()
    {
        // Our own copy of this pin: pasting it makes a second pin, not a "duplicate" (spec 05 §5.4).
        if (Clipboard.SetImage(Handle, _pixels, _width, _height, _alpha)) _ownCopySequence = PInvoke.GetClipboardSequenceNumber();
        else Feedback.NotCopied();
    }

    private void CopyText()
    {
        if (SourceText is not null && !Clipboard.SetText(Handle, SourceText)) Feedback.NotCopied();
    }

    private void SaveAs()
    {
        if (ImageOutput.AskSavePath(Handle, null) is not { } path) return;
        ImageOutput.Save(path, _pixels, _width, _height, "Pin saved", _alpha);
    }

    private void QuickSave() => ImageOutput.QuickSave(_pixels, _width, _height, null, _alpha);

    private void Reset()
    {
        double full = PinRecord.FitZoom(1, _width, _height), zoom = _zoom;
        // Reset twice in a row goes back to the zoom before the first (spec 03 §3.3).
        if (zoom == full && _opacity == 1.0 && _zoomBeforeReset is { } before)
        {
            SetZoom(before);
            return;
        }
        SetZoom(full);
        SetOpacity(1.0);
        _zoomBeforeReset = zoom != full ? zoom : null;
    }

    private void ReplaceFromClipboard()
    {
        // Ctrl+V on a pin swaps its content for what is on the clipboard (spec 03 §3.3).
        if (WithMemory(() => PinContent.From(OfferedContent.OnClipboard(Handle), _scale).FirstOrDefault()) is { } content) SetContent(content);
    }

    /// <summary>Gives the pin new content; it keeps its place, zoom and opacity.</summary>
    internal void SetContent(PinContent content)
    {
        var origin = ImageOrigin;
        _thumbnail = false;
        Take(content);
        NameFiles(NewName(Id));
        PlaceOrShrink(origin);
        Play();
        PinStore.Save();
    }

    [MemberNotNull(nameof(_pixels))]
    private void Take(PinContent content)
    {
        (_pixels, _width, _height) = (content.Pixels, content.Width, content.Height);
        (SourceText, Kind) = (content.SourceText, content.Kind);
        _animation = content.Animation;
        _frameIndex = 0;
        // All frames are drawn the same way, with transparency if any of them has some.
        _alpha = _animation?.HasAlpha ?? AlphaImage.HasTransparency(_pixels);
        _fingerprint = AlphaImage.Fingerprint(_pixels, _width, _height, SourceText);
        _zoom = PinRecord.FitZoom(_zoom, _width, _height);
    }

    private void NameFiles(string name)
    {
        ImageFile = name + ".png";
        _animationFile = _animation is null ? null : name + PinAnimation.Extension;
    }

    private static string NewName(string id) => $"{id}-{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

    // ---- Place and size ----

    /// <summary>Size of the whole image at the current zoom.</summary>
    private (int Width, int Height) ImageSize => (
        Math.Max(1, (int)Math.Round(_width * _zoom)),
        Math.Max(1, (int)Math.Round(_height * _zoom)));

    // The part of it that shows: all, or the thumbnail's small square.
    private (int Width, int Height) ViewSize
    {
        get
        {
            var (width, height) = ImageSize;
            if (!_thumbnail) return (width, height);
            int side = Math.Max(1, (int)MathF.Round(AppSettings.Current.ThumbnailSize * _scale));
            return (Math.Min(side, width), Math.Min(side, height));
        }
    }

    // The window for a picture whose top-left corner is at origin.
    private RectI BoundsAt(PointI origin)
    {
        var (width, height) = ImageSize;
        var (viewWidth, viewHeight) = ViewSize;
        // A thumbnail never looks beyond the picture.
        _thumbOffset = _thumbnail ? new PointI(Math.Clamp(_thumbOffset.X, 0, width - viewWidth), Math.Clamp(_thumbOffset.Y, 0, height - viewHeight)) : default;
        return new RectI(origin.X + _thumbOffset.X - _frame, origin.Y + _thumbOffset.Y - _frame, viewWidth + _frame * 2, viewHeight + _frame * 2);
    }

    // Puts the picture's top-left corner at origin, at the size its zoom and mode ask for.
    // False when there is no memory for a picture that large; the window then stays as it was.
    private bool Place(PointI origin)
    {
        var bounds = BoundsAt(origin);
        if (_drawn) return Draw(bounds);
        PInvoke.SetWindowPos(Handle, default, bounds.X, bounds.Y, bounds.Width, bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        return true;
    }

    // The same for a picture that cannot stay as it was: it becomes smaller until there is
    // memory for it, so that it can always be seen, moved, resized and closed.
    private bool PlaceOrShrink(PointI origin)
    {
        while (!Place(origin))
        {
            if (_zoom <= PinRecord.MinZoom) return false;
            _zoom = PinRecord.FitZoom(_zoom / 2, _width, _height);
        }
        return true;
    }

    // Pins of other groups are drawn when they are first shown; until then they cost no bitmap.
    private bool DrawFirst()
    {
        if (_drawn) return true;
        _drawn = true;
        return _drawn = PlaceOrShrink(ImageOrigin);
    }

    // The widths of what is around the picture, on a screen with this scale factor.
    private void Measure(float scale)
    {
        _scale = scale;
        _line = Math.Max(1, (int)MathF.Round(FrameDip * scale));
        _frame = _shadow ? Math.Max(_line + 1, (int)MathF.Round(ShadowDip * scale)) : _line;
    }

    // The same for a pin that exists: the picture stays where it is, also in the middle of a drag.
    private void MeasureAgain(float scale)
    {
        var origin = ImageOrigin;
        int change = -_frame;
        Measure(scale);
        change += _frame;
        _dragOrigin = new PointI(_dragOrigin.X - change, _dragOrigin.Y - change);
        _dragStart = new RectI(_dragStart.X - change, _dragStart.Y - change, _dragStart.Width + change * 2, _dragStart.Height + change * 2);
        Place(origin);
    }

    // The pin has come to a screen with another scale factor (spec 06 §6.2): what is around the
    // picture is as wide as on any pin there. The picture keeps its pixels.
    private void Rescale()
    {
        float scale = PInvoke.GetDpiForWindow(Handle) / 96f;
        if (scale > 0 && scale != _scale) MeasureAgain(scale);
    }

    private void MoveTo(int x, int y) => PInvoke.SetWindowPos(Handle, default, x, y, 0, 0,
        SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);

    // In front of the other pins, or right below one of them, without taking the focus.
    private void ShowOnTop(HWND below = default)
    {
        if (!DrawFirst()) return;
        bool wasHidden = _oneDesktop && !PInvoke.IsWindowVisible(Handle);
        PInvoke.SetWindowPos(Handle, below, 0, 0, 0, 0,
            SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW);
        if (_oneDesktop) SyncDesktop(shownAgain: wasHidden);
    }
}
