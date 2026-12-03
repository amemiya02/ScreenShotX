using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenShotX.App.Capture;

// Smaller capture features: earlier regions (R), the selection's size as text (V), the
// magnifier on demand (Alt) and the captured mouse pointer (` or !).
internal sealed partial class CaptureSession
{
    private const int ScanR = 0x13, ScanV = 0x2F, ScanGrave = 0x29, Scan1 = 0x02, ScanComma = 0x33, ScanPeriod = 0x34;

    // While an earlier capture is replayed (spec 01 §1.8) the frame just grabbed waits here.
    private Frame? _liveFrame;
    // Which record is on screen: 0 is the newest, -1 the screen as it is now.
    private int _historyIndex = -1;

    private RegionHistory? _regions;
    private bool _altDown;

    // The pointer as it was when the screen was frozen (spec 01 §1.7).
    private HICON _pointer;
    private RectI _pointerArea;
    // The frame's pixels under the pointer while it is drawn into the frame; null while it is not.
    private byte[]? _underPointer;

    /// <summary>Where earlier regions are kept between runs. Null keeps them in memory only.</summary>
    public string? RegionsFile { get; set; }

    /// <summary>True while the captured pointer is part of the picture.</summary>
    public bool PointerShown => _underPointer is not null;

    /// <summary>True if a pointer was visible when the screen was frozen.</summary>
    public bool HasPointer => !_pointer.IsNull;

    private RegionHistory Regions => _regions ??= LoadRegions();

    private RegionHistory LoadRegions()
    {
        int capacity = AppSettings.Current.MaxHistoryAreas;
        try
        {
            if (RegionsFile is { } file && File.Exists(file)) return RegionHistory.FromText(File.ReadAllText(file), capacity);
        }
        catch (Exception ex)
        {
            Log.Error("The list of earlier regions could not be read", ex);
        }
        return new RegionHistory(capacity);
    }

    /// <summary>The clear-history command: the capture record and the remembered regions are deleted.</summary>
    public void ClearHistory()
    {
        Cancel("clearing the history");
        SnipHistory.Clear();
        Regions.Clear();
        try
        {
            if (RegionsFile is { } file) File.Delete(file);
        }
        catch (Exception ex)
        {
            Log.Error("The list of earlier regions could not be deleted", ex);
        }
        Log.Info("Capture history cleared");
    }

    /// <summary>A capture succeeded: its region becomes the newest one for R.</summary>
    private void RememberRegion(RectI region)
    {
        Regions.Add(region);
        if (RegionsFile is not { } file) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Regions.ToText());
        }
        catch (Exception ex)
        {
            Log.Error("The list of earlier regions could not be written", ex);
        }
    }

    /// <summary>R / Shift+R: the region of an earlier successful capture (spec 01 §1.4).</summary>
    private void ReuseRegion(bool backward)
    {
        if (Model is not { } model || FixedRegion) return;
        if (Regions.Step(backward, model.Bounds) is not { } region) return;
        model.Select(region);
        InvalidateAll();
    }

    /// <summary>V: the selection's size as text; the capture goes on.</summary>
    private void CopySelectionSize()
    {
        if (Model?.Selection is not { } s) return;
        ClipboardText.Set(_windows[0].Handle, $"{s.Width} × {s.Height}");
        Log.Info("Selection size copied");
    }

    /// <summary>Alt held down shows the magnifier whatever the state (spec 01 §1.6).</summary>
    public void OnAltKey(bool down)
    {
        if (!IsActive || _altDown == down || _whiteboard) return;
        _altDown = down;
        if (down)
        {
            _altDownAt = System.Diagnostics.Stopwatch.GetTimestamp();
            _altTap = true;
        }
        else if (_altTap && System.Diagnostics.Stopwatch.GetElapsedTime(_altDownAt).TotalMilliseconds < AltTapMilliseconds)
        {
            // Pressed and let go on its own: the cross lines (spec 01 §1.6). Held, it is the magnifier.
            ToggleCrossLines();
        }
        InvalidateAll();
    }

    // ---- Earlier captures ----

    /// <summary>
    /// , and . : go back and forth through earlier successful captures. Each comes back as the
    /// frozen screen it was taken from, with its selection; past the newest one is the screen as
    /// it is now.
    /// </summary>
    private void StepHistory(bool older)
    {
        if (Frame is null || Model is not { } model || FixedRegion) return;
        CommitText();
        Editor?.FinishPending();
        if (PointerShown) TogglePointer();

        int index = _historyIndex;
        while (true)
        {
            index += older ? 1 : -1;
            if (index < -1 || index >= SnipHistory.Count) return;
            if (index == -1)
            {
                ShowFrame(_liveFrame!, null, -1);
                return;
            }
            // A record made with another arrangement of screens cannot stand in for this one.
            var entry = SnipHistory.At(index)!;
            if (entry.Bounds != model.Bounds || SnipHistory.Load(entry) is not { } pixels) continue;
            var frame = Capture.Frame.Create(entry.Bounds);
            frame.Draw(pixels, entry.Bounds);
            ShowFrame(frame, entry.Selection, index);
            // The annotations the capture was made with come back too and can be changed (spec 01 §1.13).
            if (SnipHistory.LoadAnnotations(entry) is { } stored &&
                AnnotationJson.Read(stored, new PointF2(entry.Selection.Left, entry.Selection.Top)) is { } annotations)
                Editor!.Document.Load(annotations);
            InvalidateAll();
            return;
        }
    }

    private void ShowFrame(Frame frame, RectI? selection, int index)
    {
        if (_historyIndex == -1) _liveFrame = Frame;
        else Frame?.Dispose();
        Frame = frame;
        if (index == -1) _liveFrame = null;
        _historyIndex = index;

        Editor = NewEditor();
        _toolbarHidden = false;
        _elementRect = null;
        _elementAsked = null;
        if (selection is { } s)
        {
            Model!.Select(s);
        }
        else
        {
            Model!.Clear();
            UpdateHover();
        }
        foreach (var w in _windows) w.Refresh(frame);
    }

    private void ForgetHistoryFrame()
    {
        _liveFrame?.Dispose();
        _liveFrame = null;
        _historyIndex = -1;
    }

    // ---- Captured pointer ----

    /// <summary>Remembers the pointer's picture and place. Called right when the screen is frozen.</summary>
    private unsafe void GrabPointer()
    {
        ReleasePointer();
        var info = new CURSORINFO { cbSize = (uint)sizeof(CURSORINFO) };
        if (!PInvoke.GetCursorInfo(&info) || (info.flags & CURSORINFO_FLAGS.CURSOR_SHOWING) == 0 || info.hCursor.IsNull) return;

        // Our own copy: the owner of the original may destroy it at any time.
        var copy = PInvoke.CopyIcon((HICON)info.hCursor.Value);
        if (copy.IsNull) return;
        ICONINFO icon;
        if (!PInvoke.GetIconInfo(copy, &icon))
        {
            PInvoke.DestroyIcon(copy);
            return;
        }
        // A pointer without a colour bitmap keeps both of its masks in one bitmap of double height.
        BITMAP bitmap;
        var source = icon.hbmColor.IsNull ? icon.hbmMask : icon.hbmColor;
        int got = PInvoke.GetObject(source, sizeof(BITMAP), &bitmap);
        int width = got != 0 ? bitmap.bmWidth : 32;
        int height = got != 0 ? (icon.hbmColor.IsNull ? bitmap.bmHeight / 2 : bitmap.bmHeight) : 32;
        if (!icon.hbmMask.IsNull) PInvoke.DeleteObject(icon.hbmMask);
        if (!icon.hbmColor.IsNull) PInvoke.DeleteObject(icon.hbmColor);

        _pointer = copy;
        _pointerArea = new RectI(info.ptScreenPos.X - (int)icon.xHotspot, info.ptScreenPos.Y - (int)icon.yHotspot, width, height);
    }

    private void ReleasePointer()
    {
        if (!_pointer.IsNull) PInvoke.DestroyIcon(_pointer);
        _pointer = default;
        _underPointer = null;
    }

    /// <summary>
    /// ` or !: puts the captured pointer into the picture or takes it out again. It is drawn into
    /// the frozen frame itself, so everything that reads the frame (output, magnifier, mosaic)
    /// sees the same thing.
    /// </summary>
    public void TogglePointer()
    {
        if (Frame is not { } frame || _pointer.IsNull || FixedRegion || _historyIndex != -1) return;
        if (!SwapPointer(frame)) return;
        Editor?.ForgetSources();
        foreach (var w in _windows) w.Refresh(frame);
    }

    /// <summary>Draws the captured pointer into the frame, or restores what was under it. Returns false if nothing changed.</summary>
    private unsafe bool SwapPointer(Frame frame)
    {
        if (_pointer.IsNull) return false;
        if (_underPointer is { } saved)
        {
            frame.Draw(saved, _pointerArea.Intersect(frame.Bounds));
            _underPointer = null;
            return true;
        }
        var visible = _pointerArea.Intersect(frame.Bounds);
        if (visible.IsEmpty) return false;
        _underPointer = frame.CopyOpaque(visible);
        PInvoke.DrawIconEx(frame.DC, _pointerArea.X - frame.Bounds.X, _pointerArea.Y - frame.Bounds.Y, _pointer, 0, 0, 0, default, DI_FLAGS.DI_NORMAL);
        PInvoke.GdiFlush();
        return true;
    }
}
