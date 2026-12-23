using System.Diagnostics;
using ScreenShotX.App.Pin;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

/// <summary>
/// One capture from start to finish (spec 01): freeze the screen, one window per monitor,
/// selection interaction, then output or cancel.
/// The object lives for the whole run of the app and its windows are created ahead of time
/// while idle; at most one capture is in progress at any moment.
/// </summary>
internal sealed partial class CaptureSession
{
    // Scan codes of physical key positions, independent of the keyboard layout (spec 04 §4.2).
    private const int ScanA = 0x1E, ScanC = 0x2E, ScanD = 0x20, ScanS = 0x1F, ScanT = 0x14, ScanW = 0x11, ScanB = 0x30, ScanY = 0x15, ScanZ = 0x2C;

    private readonly List<OverlayWindow> _windows = new();
    private List<MonitorInfo> _monitors = new();
    private OverlayWindow? _textOwner;
    private WindowFinder? _finder;
    // The capture in progress: its selection, its annotations and the mouse.
    private CaptureCanvas? _canvas;
    // What to do as soon as a selection exists, when the capture was started with an output (spec 04 §4.7).
    private CaptureOutputs _pendingOutputs;
    private IReadOnlyList<string> _pendingFiles = [];
    // Title of the window that was active when the capture started, for %title% in file names (spec 05 §5.5).
    private string? _windowTitle;
    // The pin being annotated, when the capture UI is used as a pin's editor (spec 02).
    private PinWindow? _editingPin;
    /// <summary>What is annotated is a pin, not a capture (spec 02 §2.1).</summary>
    public bool IsPinEditing => _editingPin is not null;

    // The window a dialog of this capture belongs to, while one is open.
    private HWND _dialogOwner;
    private readonly WheelSteps _wheel = new();
    // How often the key held down has repeated.
    private int _repeats;

    public Frame? Frame { get; private set; }
    public SelectionModel? Model => _canvas?.Model;
    public bool IsActive => Frame is not null;

    /// <summary>Annotation state of the capture in progress (spec 02).</summary>
    public AnnotationEditor? Editor => _canvas?.Editor;

    /// <summary>
    /// Where the toolbar is right now, or null while it is not shown. It appears once there is a
    /// selection and hides while the selection is being dragged.
    /// </summary>
    public ToolbarLayout? ToolbarLayout
    {
        get
        {
            if (_toolbarHidden || _canvas is not { Model: { Selection: { } s, Drag: DragKind.None } } canvas) return null;
            var screen = MonitorAt(new PointI(s.Right - 1, s.Bottom - 1));
            return canvas.Editor.Layout(s, screen.Bounds, screen.Scale);
        }
    }

    /// <summary>Scale factor of the primary monitor; sizes that must be the same everywhere in one image use it.</summary>
    public float PrimaryScale => Monitors.Primary(_monitors).Scale;

    /// <summary>Pointer position in virtual-screen coordinates, as of the last mouse message.</summary>
    public PointI Cursor { get; private set; }

    /// <summary>
    /// The magnifier is shown while the selection is still being decided: before there is one,
    /// and while one is being drawn or resized (spec 01 §1.6).
    /// </summary>
    public bool MagnifierVisible =>
        Model is { } m && !IsWhiteboard && (_altDown || (_editingPin is null && (m.Selection is null || m.Drag is DragKind.Create or DragKind.Resize)));

    /// <summary>Recent trigger-to-ready times in milliseconds, for the log and the self-test.</summary>
    public List<double> ReadyTimes { get; } = new();

    /// <summary>
    /// Creates the capture windows for the current monitor layout. Called once at startup and
    /// again whenever the system says that something about the monitors has changed. It says so
    /// also when nothing has: then a capture in progress goes on.
    /// </summary>
    public void Prepare()
    {
        var monitors = Monitors.Enumerate();
        // A capture goes on as long as its picture fits the screens; anything else can wait until it is over.
        if (_windows.Count == monitors.Count && (IsBusy ? SameScreens(monitors, _monitors) : monitors.SequenceEqual(_monitors))) return;
        if (IsBusy)
        {
            OfferUnfinished();
            Cancel("monitor configuration changed");
        }
        // A dialog must not lose the window it belongs to; Ask comes back here when it has closed.
        if (!_dialogOwner.IsNull) return;

        foreach (var w in _windows) w.Dispose();
        _windows.Clear();
        _monitors = monitors;
        foreach (var m in monitors) _windows.Add(new OverlayWindow(this, m));

        Log.Info("Monitors: " + string.Join("; ", monitors.Select(m =>
            $"{m.Bounds.Width}×{m.Bounds.Height} @({m.Bounds.X},{m.Bounds.Y}) {m.Scale * 100:0}%{(m.IsPrimary ? " primary" : "")}")));
    }

    /// <summary>Whether two lists hold the same screens: the system may name them anew, or in another order.</summary>
    internal static bool SameScreens(IReadOnlyList<MonitorInfo> a, IReadOnlyList<MonitorInfo> b) =>
        a.Count == b.Count && a.All(m => b.Any(o => (o.Bounds, o.Scale, o.IsPrimary) == (m.Bounds, m.Scale, m.IsPrimary)));

    /// <summary>The capture has to end because its picture no longer fits the screens: what was drawn on it can still be saved.</summary>
    private void OfferUnfinished()
    {
        if (Frame is not { } frame || _canvas is not { Model.Selection: { } s } canvas) return;
        try
        {
            CommitText();
            canvas.Editor.FinishPending();
            if (!canvas.Editor.HasContent) return;
            byte[] pixels = CapturePicture.Compose(frame, s, canvas.Editor.Document.Items);
            Feedback.Notifier?.Invoke(Strings.ScreensChangedTitle, Strings.ScreensChanged, true, () => ImageOutput.SaveElsewhere(pixels, s.Width, s.Height));
        }
        catch (Exception ex)
        {
            Log.Error("An unfinished capture could not be offered", ex);
        }
    }

    /// <summary>Before anything that needs the screens: false when there are none, or when something is in progress.</summary>
    private bool GetReady()
    {
        if (IsBusy || !_dialogOwner.IsNull) return false;
        // The change notification may not have arrived yet; check again so windows match monitors.
        Prepare();
        if (_monitors.Count == 0)
        {
            Log.Warn("No monitor available, cannot capture");
            return false;
        }
        PInvoke.GetCursorPos(out var pt);
        Cursor = new PointI(pt.X, pt.Y);
        return true;
    }

    /// <summary>Starts a capture. triggerTimestamp is the Stopwatch timestamp taken when the trigger (hotkey message etc.) arrived.</summary>
    /// <param name="command">Preset region and outputs, when started from a command that carries them.</param>
    public bool Start(long triggerTimestamp, CaptureCommand? command = null)
    {
        if (IsBusy || !_dialogOwner.IsNull) return false;
        // Taken before our own windows can take the focus.
        _windowTitle = WindowFinder.ForegroundTitle();
        Regions.Capacity = AppSettings.Current.MaxHistoryAreas;
        if (command is { IsSilent: true }) return CaptureSilently(command);
        if (command is { Scroll: true, Region: not CaptureRegion.Interactive }) return ScrollPreset(command);

        if (!GetReady()) return false;
        var bounds = Monitors.VirtualBounds(_monitors);
        RectI? preset = null;
        if (command is { Region: not CaptureRegion.Interactive } && (preset = PresetRegion(command, bounds)) is null) return false;

        long t0 = Stopwatch.GetTimestamp();
        if (GrabScreen(bounds) is not { } frame) return false;
        // The pointer layer starts shown when the settings say so (spec 01 §1.7).
        if (AppSettings.Current.CaptureCursor) SwapPointer(frame);
        long t1 = Stopwatch.GetTimestamp();

        var canvas = NewCanvas(bounds);
        if (preset is { } region) canvas.Model.Select(region);
        Regions.Rewind();
        // Tab switches between the two during the capture; the setting says which it starts with (spec 01 §1.5).
        _elementMode = AppSettings.Current.DetectElements;
        CrossLines = AppSettings.Current.CrossLinesOnStart;
        _pendingOutputs = command?.Outputs ?? CaptureOutputs.None;
        _pendingFiles = command?.Files ?? [];
        _scrollPending = command is { Scroll: true };
        if (!Open(frame, canvas)) return false;

        long t2 = Stopwatch.GetTimestamp();
        double ready = Stopwatch.GetElapsedTime(triggerTimestamp, t2).TotalMilliseconds;
        if (ReadyTimes.Count >= 1000) ReadyTimes.RemoveAt(0);
        ReadyTimes.Add(ready);
        Log.Info($"Capture UI ready {ready:0.0} ms (grab {Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds:0.0}, " +
                 $"show {Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds:0.0}, {bounds.Width}×{bounds.Height}, {_monitors.Count} screens, {_finder?.Count} windows)");
        return true;
    }

    /// <summary>Freezes the screen, with the pointer and the list of windows as they are at that moment. Null when it fails.</summary>
    private Frame? GrabScreen(RectI bounds)
    {
        Frame? frame = null;
        try
        {
            // The picture first: listing the windows takes time, in which the screen goes on changing.
            frame = ScreenGrabber.Grab(bounds);
            GrabPointer();
            _finder = WindowFinder.Snapshot();
            _finder.Exclude(AppSettings.Current.DetectExcludeProcesses);
            return frame;
        }
        catch (Exception ex)
        {
            Log.Error("Screen grab failed", ex);
            frame?.Dispose();
            return null;
        }
    }

    private CaptureCanvas NewCanvas(RectI bounds, bool fixedRegion = false, bool whiteboard = false)
    {
        var gesture = new PointerGesture(HoldMouse);
        return new CaptureCanvas(new SelectionModel(bounds), gesture) { Editor = NewEditor(gesture), FixedRegion = fixedRegion, Whiteboard = whiteboard };
    }

    private AnnotationEditor NewEditor(PointerGesture gesture) =>
        new(gesture, SavedStyles.Current) { ScaleAt = p => MonitorAt(p).Scale, MeasureText = AnnotationRenderer.MeasureText };

    /// <summary>Puts the capture screen up. The frame belongs to it from here on.</summary>
    private bool Open(Frame frame, CaptureCanvas canvas)
    {
        Frame = frame;
        _canvas = canvas;
        UpdateHover();
        try
        {
            // A whiteboard on one screen leaves the others as they are.
            foreach (var w in _windows)
                if (w.Monitor.Bounds.Intersect(frame.Bounds) == w.Monitor.Bounds) w.Show(frame);
        }
        catch (Exception ex)
        {
            Log.Error("Showing the capture UI failed", ex);
            Finish();
            return false;
        }
        TakeFocus();
        return true;
    }

    /// <summary>Keyboard focus goes to the window on the monitor the pointer is on.</summary>
    private void TakeFocus()
    {
        if (!PInvoke.SetForegroundWindow(WindowAt(Cursor).Handle))
            Log.Warn("Capture window could not get foreground focus, keyboard input may not work");
    }

    /// <summary>
    /// Opens the annotation tools on a pin. The capture UI is reused as the editor: the screen
    /// is frozen with the pin's image at full size as a fixed selection, and "pin" (or Enter)
    /// writes the annotated picture back into the pin.
    /// </summary>
    public bool StartForPin(PinWindow pin)
    {
        if (!GetReady()) return false;
        var bounds = Monitors.VirtualBounds(_monitors);

        // Edit where the pin is; if part of it is off screen, in the middle of the pointer's screen.
        var (width, height) = pin.ImagePixels;
        var origin = pin.ImageOrigin;
        var area = new RectI(origin.X, origin.Y, width, height);
        if (area.Intersect(bounds) != area)
        {
            var screen = MonitorAt(Cursor).Bounds;
            area = new RectI(screen.X + (screen.Width - width) / 2, screen.Y + (screen.Height - height) / 2, width, height);
            if (area.Intersect(bounds) != area)
            {
                Log.Warn("The pin is larger than the screen and cannot be annotated");
                return false;
            }
        }

        // The pin itself steps aside; its picture is drawn into the frozen frame instead, so the
        // editor works on the exact pixels whatever the pin's zoom and opacity are.
        PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_HIDE);
        PInvoke.DwmFlush();
        PInvoke.DwmFlush();
        if (GrabScreen(bounds) is not { } frame)
        {
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOWNA);
            return false;
        }
        frame.Draw(pin.Pixels, area);
        _editingPin = pin;
        var canvas = NewCanvas(bounds, fixedRegion: true);
        canvas.Model.Select(area);
        if (!Open(frame, canvas)) return false;
        Log.Info($"Annotating a pin {width}×{height}");
        return true;
    }

    /// <summary>A preset region with an output: no user interface at all (spec 04 §4.7).</summary>
    private bool CaptureSilently(CaptureCommand command)
    {
        if (!GetReady() || PresetRegion(command, Monitors.VirtualBounds(_monitors)) is not { } region) return false;

        byte[] pixels;
        try
        {
            using var frame = ScreenGrabber.Grab(region);
            pixels = frame.CopyOpaque(region);
        }
        catch (Exception ex)
        {
            Log.Error("Screen grab failed", ex);
            return false;
        }
        ImageOutput.AutoSave(pixels, region.Width, region.Height, _windowTitle);
        RememberRegion(region);
        Output(pixels, region, MonitorAt(new PointI(region.Left, region.Top)).Scale, command.Outputs, command.Files);
        return true;
    }

    /// <summary>The region a command asks for, clipped to the screens; null (and a log line) if there is none.</summary>
    private RectI? PresetRegion(CaptureCommand command, RectI bounds)
    {
        RectI? region = command.Region switch
        {
            CaptureRegion.Full => bounds,
            CaptureRegion.Screen => MonitorAt(Cursor).Bounds,
            CaptureRegion.Window => WindowFinder.ForegroundWindowBounds() ?? MonitorAt(Cursor).Bounds,
            CaptureRegion.Area => command.Area,
            // Centred on the pointer.
            CaptureRegion.Size => new RectI(Cursor.X - command.Area.Width / 2, Cursor.Y - command.Area.Height / 2, command.Area.Width, command.Area.Height),
            CaptureRegion.Last => Regions.Regions.Count > 0 ? Regions.Regions[0] : null,
            _ => null,
        };
        if (region is null && command.Region == CaptureRegion.Last)
        {
            Log.Warn("Capture --last: no earlier capture is recorded");
            return null;
        }
        if (region?.Intersect(bounds) is { IsEmpty: false } visible) return visible;
        Log.Warn("Capture: the requested region is not on any screen");
        return null;
    }

    /// <summary>Sends an image to every requested destination, always in the order of spec 01 §1.11.</summary>
    private void Output(byte[] pixels, RectI area, float scale, CaptureOutputs outputs, IReadOnlyList<string> files)
    {
        if (outputs.HasFlag(CaptureOutputs.File))
            foreach (string file in files)
                ImageOutput.Save(file, pixels, area.Width, area.Height);
        if (outputs.HasFlag(CaptureOutputs.FileDialog) && ImageOutput.AskSavePath(default, _windowTitle) is { } chosen)
            ImageOutput.Save(chosen, pixels, area.Width, area.Height);
        if (outputs.HasFlag(CaptureOutputs.Print))
        {
            // Cancelling the print dialog skips this target only; the others still get the picture.
            var printer = Printing.AskPrinter(default);
            if (!printer.IsNull) Printing.PrintInBackground(printer, pixels, area.Width, area.Height, scale);
        }
        if (outputs.HasFlag(CaptureOutputs.QuickSave))
            ImageOutput.QuickSave(pixels, area.Width, area.Height, _windowTitle);
        void SaveElsewhere() => ImageOutput.SaveElsewhere(pixels, area.Width, area.Height);
        if (outputs.HasFlag(CaptureOutputs.Clipboard) && !CopyImage(pixels, area.Width, area.Height)) Feedback.NotCopied(SaveElsewhere);
        // After the picture: the text takes the clipboard over when both are asked for.
        if (outputs.HasFlag(CaptureOutputs.Ocr)) TextCopier.Start(pixels, area.Width, area.Height);
        if (outputs.HasFlag(CaptureOutputs.Pin))
        {
            try
            {
                Pin(pixels, area, scale);
            }
            catch (Exception ex)
            {
                Log.Error("The capture could not be pinned", ex);
                Feedback.Notifier?.Invoke(Strings.NotSavedTitle, Strings.ScrollNotDelivered, true, SaveElsewhere);
            }
        }
    }

    private static PinWindow Pin(byte[] pixels, RectI area, float scale)
    {
        var pin = PinWindow.CreateFromCapture(pixels, area.Width, area.Height, new PointI(area.Left, area.Top), scale);
        Log.Info($"Capture succeeded: pinned to screen {area.Width}×{area.Height} @({area.Left},{area.Top})");
        return pin;
    }

    private bool CopyImage(byte[] pixels, int width, int height)
    {
        bool ok = Clipboard.SetImage(_windows[0].Handle, pixels, width, height);
        if (ok) Feedback.CaptureCopied();
        Log.Info(ok ? $"Capture succeeded: copied to clipboard {width}×{height}" : "Copy to clipboard failed: the clipboard is in use by another program");
        return ok;
    }

    /// <summary>A region was just chosen: does at once what the capture was started for, if anything (spec 04 §4.7).</summary>
    private void OnRegionChosen()
    {
        if (_scrollPending) StartScroll();
        else if (_pendingOutputs != CaptureOutputs.None) DeliverPending();
    }

    /// <summary>
    /// Delivers the selection to the outputs the capture was started with, once its windows are
    /// out of the way of the dialogs. Each output says itself when it fails.
    /// </summary>
    private void DeliverPending()
    {
        var (outputs, files) = (_pendingOutputs, _pendingFiles);
        byte[] picture = [];
        RectI area = default;
        if (Deliver((pixels, s) =>
            {
                (picture, area) = (pixels, s);
                return true;
            }))
            Output(picture, area, MonitorAt(new PointI(area.Left, area.Top)).Scale, outputs, files);
    }

    /// <summary>Runs the action bound to Enter, a double click or a middle click (spec 05 §5.1).</summary>
    public void Perform(CaptureAction action)
    {
        // While annotating a pin, confirming always means "put it back into the pin".
        if (_editingPin is not null)
        {
            PinSelection();
            return;
        }
        // Started for scrolling, with a region taken by key (R, Mod+A, a preset): confirming it begins.
        if (_scrollPending)
        {
            StartScroll();
            return;
        }
        switch (action)
        {
            case CaptureAction.Copy: CopySelection(); break;
            case CaptureAction.Pin: PinSelection(); break;
            case CaptureAction.Save: SaveSelectionAs(); break;
            case CaptureAction.QuickSave: QuickSaveSelection(); break;
        }
    }

    public void Cancel(string reason)
    {
        if (!IsBusy) return;
        Log.Info($"Capture cancelled: {reason}");
        if (Scroll is not null) CloseScroll();
        else Finish();
    }

    public MonitorInfo MonitorAt(PointI p)
    {
        foreach (var m in _monitors)
            if (m.Bounds.Contains(p)) return m;
        return Monitors.Primary(_monitors);
    }

    // ---- Colour under the pointer ----

    /// <summary>Colour of a frozen-frame pixel as 0xRRGGBB.</summary>
    public unsafe uint ColorAt(PointI p)
    {
        if (Frame is not { } frame || !frame.Bounds.Contains(p)) return 0;
        byte* px = frame.PixelsAt(new RectI(p.X, p.Y, 1, 1));
        return (uint)((px[2] << 16) | (px[1] << 8) | px[0]);
    }

    public string FormatColor(uint rgb) =>
        ColorFormats.Format(rgb, ColorFormatNow, AppSettings.Current.UppercaseHex, AppSettings.Current.OmitHexHash);

    // ---- Output ----

    /// <summary>
    /// The one way a picture leaves the capture: it is drawn, handed over, and only then the
    /// capture ends. When one of the two fails, the capture stays open with everything in it.
    /// </summary>
    /// <param name="send">Hands the picture over. False when it failed and the user has been told.</param>
    internal bool Deliver(Func<byte[], RectI, bool> send)
    {
        CommitText();
        Editor?.FinishPending();
        if (Frame is not { } frame || _canvas is not { Model.Selection: { } selection } canvas) return false;
        var annotations = canvas.Editor.Document.Items;
        byte[] pixels;
        try
        {
            pixels = CapturePicture.Compose(frame, selection, annotations);
            if (!send(pixels, selection)) return false;
        }
        catch (Exception ex)
        {
            Log.Error("The picture could not be made or handed over", ex);
            ShowMessage(Strings.NoticeNotDelivered, 3000);
            return false;
        }
        // A pin being annotated and the whiteboard are not captures: no record, no remembered region.
        bool isCapture = !canvas.FixedRegion;
        // The record holds the picture without the annotations, and the annotations beside it
        // (spec 02 §2.8), so a replay can change them. A replayed capture that is used again
        // leaves a record of its own.
        if (isCapture) SnipHistory.Record(frame, selection, annotations.Count > 0 ? AnnotationJson.Write(annotations, new PointF2(selection.Left, selection.Top)) : null);
        Finish();
        if (isCapture)
        {
            RememberRegion(selection);
            ImageOutput.AutoSave(pixels, selection.Width, selection.Height, _windowTitle);
        }
        return true;
    }

    /// <summary>
    /// Shows a dialog that belongs to this capture; its other windows take no part meanwhile.
    /// Returns nothing when the user gave up, or when the capture ended while the dialog was open.
    /// </summary>
    internal T? Ask<T>(PointI at, Func<HWND, T?> dialog)
    {
        var canvas = _canvas;
        var owner = WindowAt(at);
        _dialogOwner = owner.Handle;
        _inDialog = true;
        void Block(bool on)
        {
            foreach (var w in _windows)
                if (w != owner) PInvoke.EnableWindow(w.Handle, !on);
        }
        T? answer;
        Block(true);
        try
        {
            answer = dialog(owner.Handle);
        }
        finally
        {
            Block(false);
            _dialogOwner = default;
            _inDialog = false;
        }
        if (canvas is not null && ReferenceEquals(canvas, _canvas))
        {
            PInvoke.SetForegroundWindow(owner.Handle);
            return answer;
        }
        // The screens may have changed as well.
        Prepare();
        return default;
    }

    /// <summary>Copies the selection to the clipboard and ends the capture.</summary>
    public void CopySelection() => Deliver((pixels, s) => CopyImage(pixels, s.Width, s.Height) || NotCopied());

    private bool NotCopied()
    {
        Feedback.NotCopied();
        // The notification may be held back while a window covers the screen.
        ShowMessage(Strings.NotCopied, 3000);
        return false;
    }

    /// <summary>Copies a short text during the capture. False, after saying so, when that failed.</summary>
    private bool CopyText(string text) => Clipboard.SetText(_windows[0].Handle, text) || NotCopied();

    /// <summary>Pins the selection at its original position on screen and ends the capture. A pin being annotated gets its new picture.</summary>
    public PinWindow? PinSelection()
    {
        PinWindow? pin = _editingPin;
        bool done = Deliver((pixels, s) =>
        {
            if (pin is null) pin = Pin(pixels, s, MonitorAt(new PointI(s.Left, s.Top)).Scale);
            else pin.Transform(pixels, s.Width, s.Height);
            return true;
        });
        return done ? pin : null;
    }

    /// <summary>Saves the selection straight into the quick-save folder and ends the capture.</summary>
    public void QuickSaveSelection() => Deliver((pixels, s) =>
    {
        ImageOutput.QuickSave(pixels, s.Width, s.Height, _windowTitle);
        return true;
    });

    /// <summary>Asks where to save. Cancelling the dialog returns to the capture (spec 01 §1.12).</summary>
    public void SaveSelectionAs()
    {
        if (Model?.Selection is not { } sel) return;
        if (Ask(new PointI(sel.Left, sel.Top), owner => ImageOutput.AskSavePath(owner, _windowTitle)) is { } path)
            Deliver((pixels, s) =>
            {
                ImageOutput.Save(path, pixels, s.Width, s.Height);
                return true;
            });
    }

    // ---- Input ----

    /// <summary>The capture window covering p.</summary>
    public OverlayWindow WindowAt(PointI p) =>
        _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(p)) ?? _windows[0];

    /// <summary>What is held that changes a drag.</summary>
    private PointerKeys Keys =>
        (Down(VIRTUAL_KEY.VK_SHIFT) ? PointerKeys.Shift : 0) | (Down(VIRTUAL_KEY.VK_CONTROL) ? PointerKeys.Ctrl : 0) | (_spaceDown ? PointerKeys.Space : 0);

    /// <summary>Keeps the mouse while something is being dragged, wherever the pointer goes.</summary>
    private void HoldMouse(bool on)
    {
        if (on) PInvoke.SetCapture(WindowAt(Cursor).Handle);
        // Another window may have taken it; then it is not ours to let go of.
        else if (PInvoke.GetCapture() is { IsNull: false } holder && _windows.Any(w => w.Handle == holder)) PInvoke.ReleaseCapture();
    }

    /// <param name="second">The second press of a double click.</param>
    public void OnLeftDown(OverlayWindow window, PointI p, bool second = false)
    {
        if (_canvas is not { } canvas) return;
        Cursor = p;
        _altTap = false;

        // A click anywhere else finishes the text being typed, and does nothing else.
        bool spent = CommitText();
        var pressed = canvas.Press(p, Keys, second, ToolbarLayout, HasPresetLabel ? SizeLabel : null, GrabRadius(p), spent);
        InvalidateAll();
        switch (pressed.Kind)
        {
            // Shift + click on the save button saves straight into the quick-save folder (spec 02 §2.7).
            case PressKind.Button when pressed.Button == ToolbarButton.Save && Down(VIRTUAL_KEY.VK_SHIFT): QuickSaveSelection(); break;
            case PressKind.Button: Press(pressed.Button); break;
            case PressKind.Option: PressOption(pressed.Option, window); break;
            case PressKind.SizeLabel: ShowPresetMenu(window); break;
            case PressKind.NewText: OpenTextBox(window, p, null); break;
            case PressKind.Retype when pressed.Text is { } text:
                OpenTextBox(window, new PointI((int)text.Points[0].X - OverlayWindow.EditInsetX, (int)text.Points[0].Y - OverlayWindow.EditInsetY), text);
                break;
            case PressKind.DoubleClick: Perform(AppSettings.Current.DoubleClickAction); break;
        }
    }

    /// <summary>The size label opens the list of region presets (spec 01 §1.13).</summary>
    private bool HasPresetLabel => _canvas is { FixedRegion: false, Editor.Tool: null, Model: { HasSelection: true, Drag: DragKind.None } };

    public void OnMouseMove(PointI p)
    {
        if (_canvas is not { } canvas || p == Cursor) return;
        var from = Cursor;
        Cursor = p;
        bool magnifier = MagnifierVisible;
        var before = canvas.Model.Shown;

        bool followed = canvas.Move(p, Keys);
        if (!canvas.Gesture.IsHeld) UpdateToolbarHover(p);
        if (!followed) UpdateHover();

        // The magnifier and the cross lines follow the pointer, so while one is up every move
        // needs a repaint; so does the pointer coming near the key hints, which then step aside.
        if (followed || magnifier || MagnifierVisible || CrossLines || canvas.Model.Shown != before || NearKeyTips(p)) InvalidateAround(from, before);
    }

    public void OnLeftUp(PointI p)
    {
        if (_canvas is not { } canvas) return;
        Cursor = p;
        var drag = canvas.Release(p, Keys);
        InvalidateAll();
        // Before a scrolling capture a region chosen by key can be adjusted (spec 01 §1.15).
        if (drag != DragKind.None && canvas.Model.HasSelection && (drag == DragKind.Create || !_scrollPending)) OnRegionChosen();
    }

    /// <summary>Middle-click inside the selection pins it (spec 01 §1.2).</summary>
    public void OnMiddleClick(PointI p)
    {
        if (_canvas is not { } canvas) return;
        if (canvas.Interrupt()) InvalidateAll();
        else if (canvas.Model.Selection is { } sel && sel.Contains(p)) Perform(AppSettings.Current.MiddleClickAction);
    }

    /// <summary>Turns the text being typed into an annotation. Returns false if nothing was being typed.</summary>
    public bool CommitText()
    {
        if (_textOwner is not { } owner) return false;
        _textOwner = null;
        bool naming = owner.IsNameInput, size = _sizeInput;
        _sizeInput = false;
        if (owner.EndTextInput() is { } typed)
        {
            if (naming && size) ApplyTypedSize(typed.Text);
            else if (naming) SavePreset(typed.Text);
            else Editor?.AddText(typed.Text, typed.TopLeft, typed.FontPx);
        }
        InvalidateAll();
        return true;
    }

    /// <summary>Esc in the box that asks for a preset's name: nothing is saved.</summary>
    public void CancelTextInput()
    {
        if (_textOwner is not { IsNameInput: true } owner)
        {
            CommitText();
            return;
        }
        _textOwner = null;
        _sizeInput = false;
        owner.EndTextInput();
        InvalidateAll();
    }

    /// <summary>Opens the edit box for a new text at p, or for typing an existing text annotation again.</summary>
    private void OpenTextBox(OverlayWindow window, PointI p, Annotation? existing)
    {
        if (Editor is not { } editor || Model?.Selection is not { } sel) return;
        int fontPx = existing is null ? editor.Style.FontPx(MonitorAt(p).Scale) : Math.Max(1, (int)MathF.Round(existing.FontSize));
        var style = editor.Style;
        window.StartTextInput(p, fontPx, existing?.Color ?? editor.Color, sel.Intersect(window.Monitor.Bounds), existing?.Text,
            existing is null ? style.FontName : existing.FontName, existing?.Bold ?? style.Bold, existing?.Italic ?? style.Italic);
        _textOwner = window;
        _spaceDown = false;
    }

    /// <summary>A toolbar button was pressed, or its keyboard shortcut was used.</summary>
    public void Press(ToolbarButton button)
    {
        if (Editor is not { } editor) return;
        CommitText();
        switch (button)
        {
            case ToolbarButton.Undo: editor.Undo(); break;
            case ToolbarButton.Redo: editor.Redo(); break;
            case ToolbarButton.Cancel: Cancel("toolbar"); return;
            case ToolbarButton.Ocr: RecognizeSelection(); return;
            case ToolbarButton.Scroll: StartScroll(); return;
            case ToolbarButton.Pin: PinSelection(); return;
            case ToolbarButton.Save: SaveSelectionAs(); return;
            case ToolbarButton.Copy: CopySelection(); return;
            default:
                // Pressing the selected tool again leaves annotating.
                var tool = AnnotationEditor.ToolOf(button);
                editor.SelectTool(editor.Tool == tool ? null : tool);
                break;
        }
        InvalidateAll();
    }

    /// <summary>Another window took the mouse: the drag cannot go on.</summary>
    public void OnCaptureLost()
    {
        _canvas?.Cancel();
        InvalidateAll();
    }

    /// <summary>Right click: back to choosing when there is a selection, leave when there is none (spec 01 §1.3).</summary>
    public void OnRightClick()
    {
        _altTap = false;
        // While annotating, a right click ends what is being edited, then the tool (spec 02 §2.1).
        if (_canvas is not { } canvas || CommitText()) return;
        var editor = canvas.Editor;
        InvalidateAll();
        if (canvas.Interrupt()) return;
        if (editor.InPolyline) editor.FinishPending();
        // The whiteboard keeps its tool: there a right click only lets go of what was picked up.
        else if (canvas.Whiteboard) editor.Deselect();
        else if (editor.Tool is not null) editor.SelectTool(null);
        else if (canvas.FixedRegion || !canvas.Model.HasSelection) Cancel("right click");
        else
        {
            canvas.Model.Clear();
            UpdateHover();
        }
    }

    public void OnKeyDown(VIRTUAL_KEY key, int scanCode, bool isRepeat = false)
    {
        if (!IsActive || Model is not { } model) return;
        bool ctrl = Down(VIRTUAL_KEY.VK_CONTROL), shift = Down(VIRTUAL_KEY.VK_SHIFT);
        // Alt pressed and let go on its own toggles the cross lines; with another key it does not.
        _altTap = false;
        _repeats = isRepeat ? _repeats + 1 : 0;
        // Held down, the keys that move something get faster (spec 01 §1.4).
        int step = KeyRepeat.Step(_repeats);

        switch (key)
        {
            // Held a little too long, the press that ended typing or a polyline must not end the capture too.
            case VIRTUAL_KEY.VK_ESCAPE or VIRTUAL_KEY.VK_RETURN when isRepeat: return;
            case VIRTUAL_KEY.VK_ESCAPE:
                _canvas?.Cancel();
                if (EscapeLeaves()) Cancel("Esc");
                return;
            case VIRTUAL_KEY.VK_RETURN:
                // Enter first ends a polyline being laid out (spec 02 §2.7); only then is it the output key.
                if (Editor is { InPolyline: true } laying)
                {
                    laying.FinishPolyline();
                    InvalidateAll();
                    return;
                }
                Perform(AppSettings.Current.EnterAction);
                return;
            case VIRTUAL_KEY.VK_INSERT when ctrl: CopySelection(); return;
            case VIRTUAL_KEY.VK_SPACE:
                if (!isRepeat) OnSpace();
                return;
            case VIRTUAL_KEY.VK_TAB:
                if (!isRepeat) OnTab();
                return;
            case VIRTUAL_KEY.VK_F5: Refresh(); return;
            case VIRTUAL_KEY.VK_DELETE:
                if (Editor?.DeleteSelected() == true) InvalidateAll();
                return;
            case VIRTUAL_KEY.VK_SHIFT:
                // While the magnifier is up, Shift switches the colour format (spec 01 §1.6).
                if (MagnifierVisible && !isRepeat)
                {
                    _colorFormat++;
                    InvalidateAll();
                }
                return;
            case VIRTUAL_KEY.VK_LEFT: Arrow(HitZone.Left, -step, 0, ctrl, shift); return;
            case VIRTUAL_KEY.VK_RIGHT: Arrow(HitZone.Right, step, 0, ctrl, shift); return;
            case VIRTUAL_KEY.VK_UP: Arrow(HitZone.Top, 0, -step, ctrl, shift); return;
            case VIRTUAL_KEY.VK_DOWN: Arrow(HitZone.Bottom, 0, step, ctrl, shift); return;
        }

        if (ctrl)
        {
            switch (scanCode)
            {
                // Mod+Z undo, Ctrl+Y redo, Ctrl+Shift+Z clear all annotations (spec 02 §2.5).
                case ScanZ when shift: Editor?.ClearAll(); InvalidateAll(); break;
                case ScanZ: Editor?.Undo(); InvalidateAll(); break;
                case ScanY: Editor?.Redo(); InvalidateAll(); break;
                case ScanC: CopySelection(); break;
                case ScanT: PinSelection(); break;
                case ScanS when shift: QuickSaveSelection(); break;
                case ScanS: SaveSelectionAs(); break;
                case ScanP: PrintSelection(); break;
                case ScanA: SelectScreen(); break;
            }
            return;
        }

        switch (scanCode)
        {
            // W A S D move the pointer (spec 01 §1.4).
            case ScanW: MovePointer(0, -step); break;
            case ScanA: MovePointer(-step, 0); break;
            case ScanS: MovePointer(0, step); break;
            case ScanD: MovePointer(step, 0); break;
            case ScanT when model.HasSelection: Press(ToolbarButton.Text); break;
            case ScanB when model.HasSelection: Press(ToolbarButton.Pen); break;
            case ScanE when model.HasSelection: Press(ToolbarButton.Eraser); break;
            case ScanL when model.HasSelection: Press(ToolbarButton.Scroll); break;
            case ScanP: ShowPresetMenu(WindowAt(Cursor)); break;
            case ScanR: ReuseRegion(backward: shift); break;
            case ScanV: CopySelectionSize(); break;
            case ScanH when !isRepeat:
                _allKeys = !_allKeys;
                InvalidateAll();
                break;
            case ScanComma: StepHistory(older: true); break;
            case ScanPeriod: StepHistory(older: false); break;
            // ` and ! (Shift+1) show or hide the captured pointer (spec 01 §1.7).
            case ScanGrave:
            case Scan1 when shift:
                TogglePointer();
                break;
            // 1 / 2 and [ / ] change the size while a tool is selected (spec 02 §2.3).
            case Scan1 or ScanLeftBracket when Editor is { Tool: not null }:
                Editor.StepSize(-1);
                InvalidateAll();
                break;
            case Scan2 or ScanRightBracket when Editor is { Tool: not null }:
                Editor.StepSize(1);
                InvalidateAll();
                break;
            case ScanC when MagnifierVisible:
                // C copies the colour under the pointer as text (spec 01 §1.6).
                if (!CopyText(FormatColor(ColorAt(Cursor)))) break;
                Finish();
                Log.Info("Colour value copied");
                break;
        }
    }

    /// <summary>Another program's window was activated: cancel the capture (spec 01 §1.3).</summary>
    public void OnAppDeactivated()
    {
        // F5 takes the capture windows away for a moment, modal dialogs steal focus temporarily,
        // and a single-screen whiteboard leaves the other monitors usable.
        // A scrolling capture is meant to have another program in front.
        if (!IsActive || _refreshing) return;
        // Keys let go of from here on are reported to the other program.
        _altDown = _altTap = _spaceDown = false;
        InvalidateAll();
        if (_inDialog || _singleScreenWhiteboard) return;
        if (AppSettings.Current.CancelOnDeactivate) Cancel("another program was activated");
    }

    public unsafe HCURSOR CursorAt(PointI p)
    {
        PCWSTR id = PInvoke.IDC_CROSS;
        if (ToolbarLayout is { } layout && layout.Bar.Contains(p))
        {
            id = PInvoke.IDC_ARROW;
        }
        else if (HasPresetLabel && SizeLabel is { } label && label.Contains(p))
        {
            id = PInvoke.IDC_HAND;
        }
        else if (Model is { HasSelection: true, Drag: DragKind.None } && Editor is { IsDragging: false } annotating && annotating.GripAt(p, Down(VIRTUAL_KEY.VK_CONTROL)) is { } hit)
        {
            // Over an annotation that a press would pick up, or one of its handles.
            id = hit.Grip switch
            {
                AnnotationGrip.Body => PInvoke.IDC_SIZEALL,
                AnnotationGrip.Left or AnnotationGrip.Right => PInvoke.IDC_SIZEWE,
                AnnotationGrip.Top or AnnotationGrip.Bottom => PInvoke.IDC_SIZENS,
                AnnotationGrip.TopLeft or AnnotationGrip.BottomRight => PInvoke.IDC_SIZENWSE,
                AnnotationGrip.TopRight or AnnotationGrip.BottomLeft => PInvoke.IDC_SIZENESW,
                _ => PInvoke.IDC_CROSS,
            };
        }
        else if (Model is { HasSelection: true } model)
        {
            id = model.HitTest(p, GrabRadius(p)) switch
            {
                _ when IsWhiteboard => PInvoke.IDC_CROSS,
                _ when _editingPin is not null => Editor?.Tool is null ? PInvoke.IDC_ARROW : PInvoke.IDC_CROSS,
                // The text tool shows where typing would start (spec 01 §1.13).
                HitZone.Inside => Editor?.Tool is null ? PInvoke.IDC_SIZEALL : Editor.Tool == AnnotationKind.Text ? PInvoke.IDC_IBEAM : PInvoke.IDC_CROSS,
                HitZone.Left or HitZone.Right => PInvoke.IDC_SIZEWE,
                HitZone.Top or HitZone.Bottom => PInvoke.IDC_SIZENS,
                HitZone.TopLeft or HitZone.BottomRight => PInvoke.IDC_SIZENWSE,
                HitZone.TopRight or HitZone.BottomLeft => PInvoke.IDC_SIZENESW,
                _ => PInvoke.IDC_ARROW,
            };
        }
        return PInvoke.LoadCursor(default, id);
    }

    /// <summary>The interface language changed: every laid-out text is measured again (spec 05 §5.7).</summary>
    public void InvalidateTexts()
    {
        foreach (var w in _windows) w.InvalidateTexts();
        Scroll?.Invalidate();
    }

    /// <summary>Repaints every monitor. The self-test also uses it after changing the selection.</summary>
    public void InvalidateAll()
    {
        foreach (var w in _windows) w.Invalidate();
        Scroll?.Invalidate();
    }

    /// <summary>
    /// The pointer moved: repaints the monitors it left and reached, and those with a part of the
    /// selection as it was or is, or of what stands around it.
    /// </summary>
    private void InvalidateAround(PointI from, RectI? before)
    {
        foreach (var w in _windows)
        {
            var b = w.Monitor.Bounds;
            int around = OverlayStyle.Px(100f, w.Monitor.Scale);
            var reach = RectI.FromEdges(b.Left - around, b.Top - around, b.Right + around, b.Bottom + around);
            bool Near(RectI? selection) => selection is { } s && !s.Intersect(reach).IsEmpty;
            if (CrossLines || b.Contains(from) || b.Contains(Cursor) || Near(before) || Near(Model?.Shown)) w.Invalidate();
        }
    }

    private static bool Down(VIRTUAL_KEY key) => (PInvoke.GetKeyState((int)key) & 0x8000) != 0;

    /// <summary>Arrow keys: move the selection; with Mod grow that edge, with Shift shrink it (spec 01 §1.4).</summary>
    private void Arrow(HitZone edge, int dx, int dy, bool ctrl, bool shift)
    {
        // An annotation that is picked up takes the plain arrow keys (spec 02 §2.2).
        if (!ctrl && !shift && Editor?.NudgeSelected(dx, dy) == true)
        {
            InvalidateAll();
            return;
        }
        if (Model is not { HasSelection: true } model || FixedRegion) return;
        int step = Math.Abs(dx + dy);
        if (ctrl) model.MoveEdge(edge, step);
        else if (shift) model.MoveEdge(edge, -step);
        else model.Nudge(dx, dy);
        InvalidateAll();
    }

    private static void MovePointer(int dx, int dy)
    {
        PInvoke.GetCursorPos(out var pt);
        // Moving the real pointer raises a normal mouse message, which updates everything else.
        PInvoke.SetCursorPos(pt.X + dx, pt.Y + dy);
    }

    /// <summary>Mod+A: the screen the pointer is on, then all screens, alternating (spec 01 §1.4).</summary>
    private void SelectScreen()
    {
        if (Model is not { } model || FixedRegion) return;
        var screen = MonitorAt(Cursor).Bounds;
        model.Select(model.Selection == screen ? model.Bounds : screen);
        InvalidateAll();
    }

    /// <param name="ask">Whether to ask again for the interface element under the pointer; false when its answer has just come in.</param>
    private void UpdateHover(bool ask = true)
    {
        if (Model is not { } model) return;
        var window = AppSettings.Current.DetectWindows ? _finder?.WindowAt(Cursor, MonitorAt(Cursor).Bounds) : null;
        model.SetHover(_elementMode && model is { HasSelection: false, Drag: DragKind.None } ? ElementUnderPointer(window, ask) : window);
    }

    private int GrabRadius(PointI p) => OverlayStyle.Px(OverlayStyle.GrabDip, Monitors.ScaleAt(_monitors, p));

    private void Finish()
    {
        _canvas?.Cancel();
        // A dialog that is still open belongs to nothing any more.
        if (!_dialogOwner.IsNull && PInvoke.GetLastActivePopup(_dialogOwner) is { IsNull: false } dialog && dialog != _dialogOwner)
            PInvoke.PostMessage(dialog, PInvoke.WM_CLOSE, default, default);
        // Clear the state before hiding the windows: hiding raises a deactivation notice, and by
        // then the capture must no longer count as in progress.
        var frame = Frame;
        Frame = null;
        _canvas = null;
        _textOwner = null;
        _pendingOutputs = CaptureOutputs.None;
        _pendingFiles = [];
        _finder = null;
        ResetExtras();
        ResetTools();
        SavedStyles.Save();
        ReleasePointer();
        ForgetReplays();
        foreach (var w in _windows) w.Hide();
        frame?.Dispose();
        if (_editingPin is { } pin)
        {
            _editingPin = null;
            if (!pin.Handle.IsNull && PinWindow.All.Contains(pin) && !PinWindow.AllHidden)
            {
                PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOW);
                PInvoke.SetForegroundWindow(pin.Handle);
            }
        }
    }
}
