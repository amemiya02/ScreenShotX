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
    private OverlayWindow? _captureOwner;
    private OverlayWindow? _textOwner;
    private WindowFinder? _finder;
    // What to do as soon as a selection exists, when the capture was started with an output (spec 04 §4.7).
    private CaptureOutputs _pendingOutputs;
    private IReadOnlyList<string> _pendingFiles = [];
    // Title of the window that was active when the capture started, for %title% in file names (spec 05 §5.5).
    private string? _windowTitle;
    // The pin being annotated, when the capture UI is used as a pin's editor (spec 02).
    private PinWindow? _editingPin;

    public Frame? Frame { get; private set; }
    public SelectionModel? Model { get; private set; }
    public bool IsActive => Frame is not null;

    /// <summary>Annotation state of the capture in progress (spec 02).</summary>
    public AnnotationEditor? Editor { get; private set; }

    /// <summary>
    /// Where the toolbar is right now, or null while it is not shown. It appears once there is a
    /// selection and hides while the selection is being dragged.
    /// </summary>
    public ToolbarLayout? ToolbarLayout =>
        Editor is { } editor && !_toolbarHidden && Model is { Selection: { } s, Drag: DragKind.None }
            ? editor.Layout(s, MonitorAt(new PointI(s.Right - 1, s.Bottom - 1)))
            : null;

    /// <summary>Scale factor of the primary monitor; sizes that must be the same everywhere in one image use it.</summary>
    public float PrimaryScale => Monitors.Primary(_monitors).Scale;

    /// <summary>Pointer position in virtual-screen coordinates, as of the last mouse message.</summary>
    public PointI Cursor { get; private set; }

    /// <summary>
    /// The magnifier is shown while the selection is still being decided: before there is one,
    /// and while one is being drawn or resized (spec 01 §1.6).
    /// </summary>
    public bool MagnifierVisible =>
        Model is { } m && !_whiteboard && (_altDown || (_editingPin is null && (m.Selection is null || m.Drag is DragKind.Create or DragKind.Resize)));

    /// <summary>Recent trigger-to-ready times in milliseconds, for the log and the self-test.</summary>
    public List<double> ReadyTimes { get; } = new();

    /// <summary>
    /// Creates the capture windows for the current monitor layout. Called once at startup and
    /// again whenever a monitor is added, removed, or changes resolution or scale factor.
    /// </summary>
    public void Prepare()
    {
        if (IsBusy) Cancel("monitor configuration changed");
        var monitors = Monitors.Enumerate();
        if (monitors.SequenceEqual(_monitors) && _windows.Count == monitors.Count) return;

        foreach (var w in _windows) w.Dispose();
        _windows.Clear();
        _monitors = monitors;
        foreach (var m in monitors) _windows.Add(new OverlayWindow(this, m));

        Log.Info("Monitors: " + string.Join("; ", monitors.Select(m =>
            $"{m.Bounds.Width}×{m.Bounds.Height} @({m.Bounds.X},{m.Bounds.Y}) {m.Scale * 100:0}%{(m.IsPrimary ? " primary" : "")}")));
    }

    /// <summary>Starts a capture. triggerTimestamp is the Stopwatch timestamp taken when the trigger (hotkey message etc.) arrived.</summary>
    /// <param name="command">Preset region and outputs, when started from a command that carries them.</param>
    public bool Start(long triggerTimestamp, CaptureCommand? command = null)
    {
        if (IsBusy) return false;
        // Taken before our own windows can take the focus.
        _windowTitle = WindowFinder.ForegroundTitle();
        Regions.Capacity = AppSettings.Current.MaxHistoryAreas;
        if (command is { IsSilent: true }) return CaptureSilently(command);
        if (command is { Scroll: true, Region: not CaptureRegion.Interactive }) return ScrollPreset(command);

        // The change notification may not have arrived yet; check again so windows match monitors.
        Prepare();
        if (_monitors.Count == 0)
        {
            Log.Warn("No monitor available, cannot capture");
            return false;
        }

        var bounds = Monitors.VirtualBounds(_monitors);
        PInvoke.GetCursorPos(out var pt);
        Cursor = new PointI(pt.X, pt.Y);
        RectI? preset = null;
        if (command is { Region: not CaptureRegion.Interactive } && (preset = PresetRegion(command, bounds)) is null) return false;

        long t0 = Stopwatch.GetTimestamp();
        try
        {
            // Windows are listed before our own UI appears and covers them.
            _finder = WindowFinder.Snapshot();
            _finder.Exclude(AppSettings.Current.DetectExcludeProcesses);
            Frame = ScreenGrabber.Grab(bounds);
            GrabPointer();
            // The pointer layer starts shown when the settings say so (spec 01 §1.7).
            if (AppSettings.Current.CaptureCursor) SwapPointer(Frame);
        }
        catch (Exception ex)
        {
            Log.Error("Screen grab failed", ex);
            Frame?.Dispose();
            Frame = null;
            ReleasePointer();
            return false;
        }
        long t1 = Stopwatch.GetTimestamp();

        Model = new SelectionModel(bounds);
        Editor = NewEditor();
        Regions.Rewind();
        // Tab switches between the two during the capture; the setting says which it starts with (spec 01 §1.5).
        _elementMode = AppSettings.Current.DetectElements;
        CrossLines = AppSettings.Current.CrossLinesOnStart && !AppSettings.Current.CrossLinesDisabled;
        UpdateHover();
        _pendingOutputs = command?.Outputs ?? CaptureOutputs.None;
        _pendingFiles = command?.Files ?? [];
        _scrollPending = command is { Scroll: true };
        if (preset is { } region) Model.Select(region);

        try
        {
            foreach (var w in _windows) w.Show(Frame);
        }
        catch (Exception ex)
        {
            Log.Error("Showing the capture UI failed", ex);
            Finish();
            return false;
        }

        if (AppSettings.Current.BlockWinKey) WinKeyHook.Install();

        // Keyboard focus goes to the window on the monitor the pointer is on.
        var target = _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(Cursor)) ?? _windows[0];
        if (!PInvoke.SetForegroundWindow(target.Handle))
            Log.Warn("Capture window could not get foreground focus, keyboard input may not work");

        long t2 = Stopwatch.GetTimestamp();
        double ready = Stopwatch.GetElapsedTime(triggerTimestamp, t2).TotalMilliseconds;
        if (ReadyTimes.Count >= 1000) ReadyTimes.RemoveAt(0);
        ReadyTimes.Add(ready);
        Log.Info($"Capture UI ready {ready:0.0} ms (grab {Stopwatch.GetElapsedTime(t0, t1).TotalMilliseconds:0.0}, " +
                 $"show {Stopwatch.GetElapsedTime(t1, t2).TotalMilliseconds:0.0}, {bounds.Width}×{bounds.Height}, {_monitors.Count} screens, {_finder.Count} windows)");
        return true;
    }

    /// <summary>
    /// Opens the annotation tools on a pin. The capture UI is reused as the editor: the screen
    /// is frozen with the pin's image at full size as a fixed selection, and "pin" (or Enter)
    /// writes the annotated picture back into the pin.
    /// </summary>
    public bool StartForPin(PinWindow pin)
    {
        if (IsBusy) return false;
        Prepare();
        if (_monitors.Count == 0) return false;
        var bounds = Monitors.VirtualBounds(_monitors);
        PInvoke.GetCursorPos(out var pt);
        Cursor = new PointI(pt.X, pt.Y);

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
        try
        {
            Frame = ScreenGrabber.Grab(bounds);
            Frame.Draw(pin.Pixels, area);
        }
        catch (Exception ex)
        {
            Log.Error("Screen grab failed", ex);
            Frame?.Dispose();
            Frame = null;
            PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_SHOWNA);
            return false;
        }

        _editingPin = pin;
        Model = new SelectionModel(bounds);
        Model.Select(area);
        Editor = NewEditor();
        try
        {
            foreach (var w in _windows) w.Show(Frame);
        }
        catch (Exception ex)
        {
            Log.Error("Showing the capture UI failed", ex);
            Finish();
            return false;
        }
        PInvoke.SetForegroundWindow(WindowAt(new PointI(area.X, area.Y)).Handle);
        Log.Info($"Annotating a pin {width}×{height}");
        return true;
    }

    /// <summary>A preset region with an output: no user interface at all (spec 04 §4.7).</summary>
    private bool CaptureSilently(CaptureCommand command)
    {
        Prepare();
        if (_monitors.Count == 0) return false;
        PInvoke.GetCursorPos(out var pt);
        Cursor = new PointI(pt.X, pt.Y);
        if (PresetRegion(command, Monitors.VirtualBounds(_monitors)) is not { } region) return false;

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
        if (outputs.HasFlag(CaptureOutputs.Clipboard)) CopyImage(pixels, area.Width, area.Height);
        // After the picture: the text takes the clipboard over when both are asked for.
        if (outputs.HasFlag(CaptureOutputs.Ocr)) Recognize(pixels, area.Width, area.Height);
        if (outputs.HasFlag(CaptureOutputs.Pin))
        {
            PinWindow.CreateFromCapture(pixels, area.Width, area.Height, new PointI(area.Left, area.Top), scale);
            Log.Info($"Capture succeeded: pinned to screen {area.Width}×{area.Height} @({area.Left},{area.Top})");
        }
    }

    private bool CopyImage(byte[] pixels, int width, int height)
    {
        bool ok = ClipboardImage.Set(_windows[0].Handle, pixels, width, height);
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

    /// <summary>Delivers the selection to the outputs the capture was started with.</summary>
    private void DeliverPending()
    {
        if (Frame is null || Model?.Selection is not { } s) return;
        float scale = MonitorAt(new PointI(s.Left, s.Top)).Scale;
        var outputs = _pendingOutputs;
        var files = _pendingFiles;
        if (TakeSelection(out var pixels, out var sel)) Output(pixels, sel, scale, outputs, files);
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

    /// <summary>Copies the selection to the clipboard and ends the capture.</summary>
    public void CopySelection()
    {
        if (!TakeSelection(out var pixels, out var sel)) return;
        bool ok = ClipboardImage.Set(_windows[0].Handle, pixels, sel.Width, sel.Height);
        if (ok) Feedback.CaptureCopied();
        Log.Info(ok ? $"Capture succeeded: copied to clipboard {sel.Width}×{sel.Height}" : "Copy to clipboard failed: the clipboard is in use by another program");
    }

    /// <summary>Pins the selection at its original position on screen and ends the capture.</summary>
    public PinWindow? PinSelection()
    {
        if (Frame is null || Model?.Selection is not { } s) return null;
        if (_editingPin is { } edited)
        {
            // Finishing puts the pin back on screen; then it gets its new picture.
            if (!TakeSelection(out var annotated, out var size)) return null;
            edited.Transform(annotated, size.Width, size.Height);
            Log.Info("Pin annotated");
            return edited;
        }
        float scale = MonitorAt(new PointI(s.Left, s.Top)).Scale;
        if (!TakeSelection(out var pixels, out var sel)) return null;

        var pin = PinWindow.CreateFromCapture(pixels, sel.Width, sel.Height, new PointI(sel.Left, sel.Top), scale);
        Log.Info($"Capture succeeded: pinned to screen {sel.Width}×{sel.Height} @({sel.Left},{sel.Top})");
        return pin;
    }

    /// <summary>Saves the selection straight into the quick-save folder and ends the capture.</summary>
    public void QuickSaveSelection()
    {
        if (!TakeSelection(out var pixels, out var sel)) return;
        ImageOutput.QuickSave(pixels, sel.Width, sel.Height, _windowTitle);
    }

    /// <summary>Asks where to save. Cancelling the dialog returns to the capture (spec 01 §1.12).</summary>
    public void SaveSelectionAs()
    {
        if (Frame is null || Model?.Selection is not { } sel) return;
        var owner = _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(new PointI(sel.Left, sel.Top))) ?? _windows[0];
        string? path;
        _inDialog = true;
        try
        {
            path = ImageOutput.AskSavePath(owner.Handle, _windowTitle);
        }
        finally
        {
            _inDialog = false;
        }
        if (path is null || !TakeSelection(out var pixels, out sel)) return;
        ImageOutput.Save(path, pixels, sel.Width, sel.Height);
    }

    private bool TakeSelection(out byte[] pixels, out RectI selection)
    {
        pixels = [];
        selection = default;
        CommitText();
        Editor?.FinishPending();
        if (Frame is null || Model?.Selection is not { } sel) return false;
        pixels = Editor is { HasContent: true } editor ? editor.Compose(Frame, sel, PrimaryScale) : Frame.CopyOpaque(sel);
        selection = sel;
        // A pin being annotated and the whiteboard are not captures: no record, no remembered region.
        bool isCapture = _editingPin is null && !_whiteboard;
        // The record holds the picture without the annotations, and the annotations beside it
        // (spec 02 §2.8), so a replay can change them. A replayed capture that is used again
        // leaves a record of its own.
        if (isCapture)
            SnipHistory.Record(Frame, sel, Editor is { HasContent: true } drawn ? AnnotationJson.Write(drawn.Document.Items, new PointF2(sel.Left, sel.Top)) : null);
        Finish();
        if (isCapture)
        {
            RememberRegion(sel);
            ImageOutput.AutoSave(pixels, sel.Width, sel.Height, _windowTitle);
        }
        return true;
    }

    // ---- Input ----

    /// <summary>The capture window covering p.</summary>
    public OverlayWindow WindowAt(PointI p) =>
        _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(p)) ?? _windows[0];

    public void OnLeftDown(OverlayWindow window, PointI p)
    {
        if (Model is null || Editor is not { } editor) return;
        Cursor = p;
        _altTap = false;

        // A click anywhere else finishes the text being typed.
        if (CommitText()) return;

        if (ToolbarLayout is { } layout && layout.Bar.Contains(p))
        {
            int button = layout.ButtonAt(p), swatch = layout.SwatchAt(p), option = layout.OptionAt(p);
            // Shift + click on the save button saves straight into the quick-save folder (spec 02 §2.7).
            if (button >= 0 && AnnotationEditor.Buttons[button] == ToolbarButton.Save && Down(VIRTUAL_KEY.VK_SHIFT)) QuickSaveSelection();
            else if (button >= 0) Press(AnnotationEditor.Buttons[button]);
            else if (swatch >= 0) editor.SetColor(AnnotationEditor.Palette[swatch]);
            else if (option >= 0 && editor.Options[option] == ToolOption.Opacity)
            {
                // The slider follows the pointer until the button is let go.
                _opacityDrag = true;
                _captureOwner = window;
                PInvoke.SetCapture(window.Handle);
                SetOpacityAt(p);
            }
            else if (option >= 0) PressOption(editor.Options[option], window);
            InvalidateAll();
            return;
        }

        // With Ctrl held, a press takes hold of the annotation under the pointer whatever made
        // it, strokes and polylines included (spec 02 §2.2).
        if (Down(VIRTUAL_KEY.VK_CONTROL) && !editor.InPolyline && Model.Selection is { } within && within.Contains(p) && editor.BeginEdit(p, any: true))
        {
            _captureOwner = window;
            PInvoke.SetCapture(window.Handle);
            InvalidateAll();
            return;
        }

        // The size label opens the list of region presets (spec 01 §1.13).
        if (editor.Tool is null && !FixedRegion && Model.HasSelection && SizeLabel is { } label && label.Contains(p))
        {
            ShowPresetMenu(window);
            return;
        }

        // With a tool selected, a press inside the selection draws, or picks up an annotation
        // made with that tool, instead of moving the selection; its edges and corners still resize.
        if (editor.Tool is { } tool && Model.Selection is { } sel && (_whiteboard ? sel.Contains(p) : Model.HitTest(p, GrabRadius(p)) == HitZone.Inside))
        {
            bool held = false;
            if (editor.InPolyline) editor.AddPolylinePoint(p, Down(VIRTUAL_KEY.VK_SHIFT));
            else if (editor.BeginEdit(p)) held = true;
            else if (tool == AnnotationKind.Text)
            {
                editor.Deselect();
                OpenTextBox(window, p, null);
            }
            else if (tool == AnnotationKind.Number) editor.PlaceNumber(p);
            else
            {
                editor.BeginDraft(p);
                held = true;
            }
            if (held)
            {
                _captureOwner = window;
                PInvoke.SetCapture(window.Handle);
            }
            InvalidateAll();
            return;
        }

        // A pin being annotated and the whiteboard keep their place and size.
        if (FixedRegion) return;
        if (!Model.BeginDrag(p, GrabRadius(p))) return;
        _captureOwner = window;
        PInvoke.SetCapture(window.Handle);
        InvalidateAll();
    }

    public void OnMouseMove(PointI p)
    {
        if (Model is null || p == Cursor) return;
        Cursor = p;

        if (_opacityDrag)
        {
            SetOpacityAt(p);
            return;
        }
        UpdateToolbarHover(p);

        if (Editor is { IsDragging: true } moving)
        {
            moving.DragEdit(p, Down(VIRTUAL_KEY.VK_SHIFT));
            InvalidateAll();
            return;
        }
        if (Editor is { Draft: not null } editor)
        {
            editor.UpdateDraft(p, Down(VIRTUAL_KEY.VK_SHIFT));
            InvalidateAll();
            return;
        }

        bool magnifier = MagnifierVisible;
        var before = Model.Shown;
        // With Space held the pointer carries the selection being drawn or resized (spec 01 §1.4).
        if (Model.Drag != DragKind.None) Model.DragTo(p, _spaceDown, Down(VIRTUAL_KEY.VK_SHIFT));
        else UpdateHover();

        // The magnifier and the cross lines follow the pointer, so while one is up every move
        // needs a repaint; so does the pointer coming near the key hints, which then step aside.
        if (magnifier || MagnifierVisible || CrossLines || Model.Shown != before || NearKeyTips(p)) InvalidateAll();
    }

    public void OnLeftUp(PointI p)
    {
        if (_opacityDrag)
        {
            _opacityDrag = false;
            _captureOwner = null;
            PInvoke.ReleaseCapture();
            return;
        }
        if (Editor is { IsDragging: true } moving)
        {
            moving.DragEdit(p, Down(VIRTUAL_KEY.VK_SHIFT));
            moving.EndEdit();
            _captureOwner = null;
            PInvoke.ReleaseCapture();
            InvalidateAll();
            return;
        }
        if (Editor is { Draft: not null, InPolyline: false } editor)
        {
            editor.UpdateDraft(p, Down(VIRTUAL_KEY.VK_SHIFT));
            // A click without a drag with the line or arrow tool starts a polyline, which stays in the making.
            editor.EndDraftDrag();
            _captureOwner = null;
            PInvoke.ReleaseCapture();
            InvalidateAll();
            return;
        }
        if (Model is null || Model.Drag == DragKind.None) return;
        Cursor = p;
        bool chosen = Model.Drag == DragKind.Create;
        Model.DragTo(p, moveWhole: _spaceDown, square: Down(VIRTUAL_KEY.VK_SHIFT));
        Model.EndDrag();
        _captureOwner = null;
        PInvoke.ReleaseCapture();

        // A click without dragging takes the highlighted window (spec 01 §1.4).
        if (!Model.HasSelection) Model.AdoptHover();
        InvalidateAll();
        // Before a scrolling capture a region chosen by key can be adjusted (spec 01 §1.15).
        if (Model.HasSelection && (chosen || !_scrollPending)) OnRegionChosen();
    }

    /// <summary>Double-click inside the selection copies it (spec 01 §1.2).</summary>
    public void OnLeftDoubleClick(PointI p)
    {
        if (Editor is { } editor)
        {
            // The double click ends the polyline; its first click has placed the last point.
            if (editor.InPolyline)
            {
                editor.FinishPolyline();
                InvalidateAll();
                return;
            }
            // With the text tool, a double click on a text opens it for typing again.
            if (editor.Tool == AnnotationKind.Text && Model?.Selection is { } area && area.Contains(p) && editor.BeginRetype(p) is { } text)
            {
                OpenTextBox(WindowAt(p), new PointI((int)text.Points[0].X - OverlayWindow.EditInsetX, (int)text.Points[0].Y - OverlayWindow.EditInsetY), text);
                InvalidateAll();
                return;
            }
        }
        if (Model?.Selection is { } sel && sel.Contains(p)) Perform(AppSettings.Current.DoubleClickAction);
    }

    /// <summary>Middle-click inside the selection pins it (spec 01 §1.2).</summary>
    public void OnMiddleClick(PointI p)
    {
        if (Model?.Selection is { } sel && sel.Contains(p)) Perform(AppSettings.Current.MiddleClickAction);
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
        int fontPx = existing is null ? editor.FontPx(MonitorAt(p).Scale) : Math.Max(1, (int)MathF.Round(existing.FontSize));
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

    public void OnCaptureLost()
    {
        if (Editor is { } editor)
        {
            // A polyline is laid out click by click, without the mouse being held.
            if (!editor.InPolyline) editor.CancelDraft();
            editor.CancelEdit();
        }
        _captureOwner = null;
        _opacityDrag = false;
        Model?.EndDrag();
    }

    /// <summary>Right click: back to choosing when there is a selection, leave when there is none (spec 01 §1.3).</summary>
    public void OnRightClick()
    {
        _altTap = false;
        if (Model is null) return;
        if (Model.Drag != DragKind.None) return;
        // While annotating, a right click ends what is being edited, then the tool (spec 02 §2.1).
        if (CommitText()) return;
        if (Editor is { } editor)
        {
            // The shape in the making is finished first (spec 02 §2.1), a polyline above all.
            if (editor.Draft is not null || editor.IsDragging)
            {
                editor.FinishPending();
                InvalidateAll();
                return;
            }
            if (editor.Tool is not null)
            {
                // The whiteboard keeps its tool: there a right click only lets go of what was picked up.
                if (_whiteboard) editor.Deselect();
                else editor.SelectTool(null);
                InvalidateAll();
                return;
            }
        }
        // A right click does not leave the whiteboard (spec 01 §1.9).
        if (_whiteboard) return;
        if (_editingPin is not null)
        {
            Cancel("right click");
        }
        else if (Model.HasSelection)
        {
            Model.Clear();
            UpdateHover();
            InvalidateAll();
        }
        else
        {
            Cancel("right click");
        }
    }

    public void OnKeyDown(VIRTUAL_KEY key, int scanCode, bool isRepeat = false)
    {
        if (!IsActive || Model is not { } model) return;
        bool ctrl = Down(VIRTUAL_KEY.VK_CONTROL), shift = Down(VIRTUAL_KEY.VK_SHIFT);
        // Alt pressed and let go on its own toggles the cross lines; with another key it does not.
        _altTap = false;

        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE:
                if (!EscapeLeaves()) return;
                Cancel("Esc");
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
            case VIRTUAL_KEY.VK_LEFT: Arrow(HitZone.Left, -1, 0, ctrl, shift); return;
            case VIRTUAL_KEY.VK_RIGHT: Arrow(HitZone.Right, 1, 0, ctrl, shift); return;
            case VIRTUAL_KEY.VK_UP: Arrow(HitZone.Top, 0, -1, ctrl, shift); return;
            case VIRTUAL_KEY.VK_DOWN: Arrow(HitZone.Bottom, 0, 1, ctrl, shift); return;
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
            // W A S D move the pointer one pixel (spec 01 §1.4).
            case ScanW: MovePointer(0, -1); break;
            case ScanA: MovePointer(-1, 0); break;
            case ScanS: MovePointer(0, 1); break;
            case ScanD: MovePointer(1, 0); break;
            case ScanT when model.HasSelection: Press(ToolbarButton.Text); break;
            case ScanB when model.HasSelection: Press(ToolbarButton.Pen); break;
            case ScanE when model.HasSelection: Press(ToolbarButton.Eraser); break;
            case ScanL when model.HasSelection: Press(ToolbarButton.Scroll); break;
            case ScanP: ShowPresetMenu(WindowAt(Cursor)); break;
            case ScanR: ReuseRegion(backward: shift); break;
            case ScanV: CopySelectionSize(); break;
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
                string text = FormatColor(ColorAt(Cursor));
                Finish();
                ClipboardText.Set(_windows[0].Handle, text);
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
        if (!IsActive || _refreshing || _inDialog || _singleScreenWhiteboard) return;
        if (AppSettings.Current.CancelOnDeactivate) Cancel("another program was activated");
    }

    public unsafe HCURSOR CursorAt(PointI p)
    {
        PCWSTR id = PInvoke.IDC_CROSS;
        if (ToolbarLayout is { } layout && layout.Bar.Contains(p))
        {
            id = PInvoke.IDC_ARROW;
        }
        else if (Editor is { Tool: null } && !FixedRegion && Model is { HasSelection: true, Drag: DragKind.None } && SizeLabel is { } label && label.Contains(p))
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
                _ when _whiteboard => PInvoke.IDC_CROSS,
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

    /// <summary>Repaints every monitor. The self-test also uses it after changing the selection.</summary>
    /// <summary>The interface language changed: every laid-out text is measured again (spec 05 §5.7).</summary>
    public void InvalidateTexts()
    {
        foreach (var w in _windows) w.InvalidateTexts();
        Scroll?.Invalidate();
    }

    public void InvalidateAll()
    {
        foreach (var w in _windows) w.Invalidate();
        Scroll?.Invalidate();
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
        if (ctrl) model.MoveEdge(edge, 1);
        else if (shift) model.MoveEdge(edge, -1);
        else model.Nudge(dx, dy);
        InvalidateAll();
    }

    private void MovePointer(int dx, int dy)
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

    private AnnotationEditor NewEditor() => new() { ScaleAt = p => MonitorAt(p).Scale };

    private int GrabRadius(PointI p) => OverlayStyle.Px(OverlayStyle.GrabDip, Monitors.ScaleAt(_monitors, p));

    private void Finish()
    {
        if (_captureOwner is not null)
        {
            _captureOwner = null;
            PInvoke.ReleaseCapture();
        }
        // Clear the state before hiding the windows: hiding raises a deactivation notice, and by
        // then the capture must no longer count as in progress.
        var frame = Frame;
        Frame = null;
        Model = null;
        Editor = null;
        _textOwner = null;
        _pendingOutputs = CaptureOutputs.None;
        _pendingFiles = [];
        _finder = null;
        _altDown = false;
        ResetExtras();
        ResetTools();
        AnnotationEditor.SaveStyles();
        ReleasePointer();
        ForgetHistoryFrame();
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
