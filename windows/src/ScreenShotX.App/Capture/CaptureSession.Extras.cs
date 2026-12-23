using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenShotX.App.Capture;

// Smaller capture features: earlier regions (R), the selection's size as text (V), the
// magnifier on demand (Alt) and the captured mouse pointer (` or !).
internal sealed partial class CaptureSession
{
    private const int ScanR = 0x13, ScanV = 0x2F, ScanGrave = 0x29, Scan1 = 0x02, ScanComma = 0x33, ScanPeriod = 0x34;

    // While an earlier capture is replayed (spec 01 §1.8): its record, and the frame just grabbed, which waits.
    private SnipHistory.Entry? _replayed;
    private Frame? _liveFrame;
    // The selection and the annotations of the views left behind, by the number of the record; 0 is the screen as it is now.
    private readonly Dictionary<int, (AnnotationEditor Editor, RectI? Selection)> _views = new();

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
            SafeFile.WriteText(file, Regions.ToText());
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
        if (CopyText($"{s.Width} × {s.Height}")) Log.Info("Selection size copied");
    }

    /// <summary>Alt held down shows the magnifier whatever the state (spec 01 §1.6).</summary>
    public void OnAltKey(bool down)
    {
        if (!IsActive || _altDown == down || IsWhiteboard) return;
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
    /// frozen screen it was taken from, with its selection and annotations; past the newest one
    /// is the screen as it is now. What was drawn on a view is still there on coming back to it.
    /// </summary>
    private void StepHistory(bool older)
    {
        if (Frame is not { } shown || _canvas is not { FixedRegion: false } canvas || (_replayed is null && !older)) return;
        var entry = SnipHistory.Next(_replayed, older);
        byte[]? pixels = null;
        // A record made with another arrangement of screens cannot stand in for this one.
        while (entry is not null && (entry.Bounds != shown.Bounds || (pixels = SnipHistory.Load(entry)) is null)) entry = SnipHistory.Next(entry, older);
        if (entry is null && older) return;

        Frame next;
        if (pixels is null) next = _liveFrame!;
        else
        {
            next = Capture.Frame.Create(shown.Bounds);
            next.Draw(pixels, shown.Bounds);
        }

        CommitText();
        canvas.Editor.FinishPending();
        _views[_replayed?.Number ?? 0] = (canvas.Editor, canvas.Model.Selection);
        if (_replayed is null) _liveFrame = shown;
        else shown.Dispose();
        if (entry is null) _liveFrame = null;
        Frame = next;
        _replayed = entry;
        if (!_views.TryGetValue(entry?.Number ?? 0, out var view))
        {
            // The annotations the capture was made with can be changed (spec 01 §1.13).
            view = (NewEditor(canvas.Gesture), entry!.Selection);
            if (SnipHistory.LoadAnnotations(entry) is { } stored && AnnotationJson.Read(stored, new PointF2(entry.Selection.Left, entry.Selection.Top)) is { } annotations)
                view.Editor.Document.Load(annotations);
        }
        ShowView(canvas, view);
        foreach (var w in _windows) w.Show(next);
    }

    private void ShowView(CaptureCanvas canvas, (AnnotationEditor Editor, RectI? Selection) view)
    {
        canvas.Cancel();
        canvas.Editor = view.Editor;
        _toolbarHidden = false;
        _elementRect = null;
        _elementAsked = null;
        if (view.Selection is { } s) canvas.Model.Select(s);
        else
        {
            canvas.Model.Clear();
            UpdateHover();
        }
    }

    /// <summary>
    /// The screen is frozen again: what is shown goes on with the new picture, unless something
    /// was drawn on the one before the replay; then that comes back.
    /// </summary>
    private void LeaveReplay(CaptureCanvas canvas)
    {
        if (_replayed is not { } record) return;
        if (_views.Remove(0, out var live) && live.Editor.HasContent)
        {
            _views[record.Number] = (canvas.Editor, canvas.Model.Selection);
            ShowView(canvas, live);
        }
        else _views.Remove(record.Number);
        _liveFrame?.Dispose();
        _liveFrame = null;
        _replayed = null;
    }

    private void ForgetReplays()
    {
        _liveFrame?.Dispose();
        _liveFrame = null;
        _replayed = null;
        _views.Clear();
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
        if (Frame is not { } frame || _pointer.IsNull || FixedRegion || _replayed is not null) return;
        if (!SwapPointer(frame)) return;
        foreach (var w in _windows) w.Show(frame);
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
