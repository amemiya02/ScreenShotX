namespace ScreenShotX.App.Capture;

// Scrolling capture (spec 01 §1.15): the capture screen hands its region over to a ScrollCapture,
// and the picture that comes back goes the way of any other capture.
internal sealed partial class CaptureSession
{
    private const int ScanL = 0x26;
    // Below this there is nothing to recognise a movement by.
    private const int MinScrollSide = 64;

    // The capture was started for this: it begins as soon as a region exists.
    private bool _scrollPending;
    private CaptureOutputs _scrollOutputs;
    private IReadOnlyList<string> _scrollFiles = [];
    // Its save dialog is open. After a cancel from the tray another capture may run meanwhile.
    private ScrollCapture? _scrollInDialog;

    /// <summary>The scrolling capture that is running, or null.</summary>
    public ScrollCapture? Scroll { get; private set; }

    /// <summary>True while a capture of either kind is open: the app's other commands then do nothing (spec 01 §1.12).</summary>
    public bool IsBusy => IsActive || Scroll is not null;

    /// <summary>The toolbar button or L: leaves the frozen screen and begins to scroll. False, with a notice, when it cannot.</summary>
    public bool StartScroll()
    {
        if (Frame is null || FixedRegion || Model?.Selection is not { } region) return false;
        CommitText();
        Editor?.FinishPending();
        // Annotations have their place on a picture that does not exist yet.
        if (Editor is { HasContent: true })
        {
            ShowMessage(Strings.NoticeScrollAnnotations, 2500);
            return false;
        }
        if (region.Width < MinScrollSide || region.Height < MinScrollSide)
        {
            ShowMessage(string.Format(Strings.NoticeScrollTooSmall, MinScrollSide), 2500);
            return false;
        }
        var (outputs, files) = (_pendingOutputs, _pendingFiles);
        Finish();
        return BeginScroll(region, outputs, files);
    }

    private bool BeginScroll(RectI region, CaptureOutputs outputs, IReadOnlyList<string> files)
    {
        // Twice: the first pass of the compositor may still hold the picture with our windows in it.
        PInvoke.DwmFlush();
        PInvoke.DwmFlush();
        _scrollOutputs = outputs;
        _scrollFiles = files;
        try
        {
            var screen = MonitorAt(new PointI(region.Left + region.Width / 2, region.Top + region.Height / 2));
            Scroll = new ScrollCapture(region, screen, outputs != CaptureOutputs.None, FinishScroll);
        }
        catch (Exception ex)
        {
            Log.Error("The scrolling capture could not start", ex);
            Feedback.Notifier?.Invoke(Strings.MenuScrollCapture, Strings.ScrollFailed, true, null);
            return false;
        }
        Log.Info($"Scrolling capture started {region.Width}×{region.Height}");
        return true;
    }

    /// <summary>A preset region: nothing has to be frozen or chosen (spec 04 §4.7).</summary>
    private bool ScrollPreset(CaptureCommand command)
    {
        Prepare();
        if (_monitors.Count == 0) return false;
        PInvoke.GetCursorPos(out var pt);
        Cursor = new PointI(pt.X, pt.Y);
        if (PresetRegion(command, Monitors.VirtualBounds(_monitors)) is not { } region) return false;
        if (region.Width < MinScrollSide || region.Height < MinScrollSide)
        {
            Log.Warn($"Scrolling capture: the region is smaller than {MinScrollSide}×{MinScrollSide}");
            Feedback.Notifier?.Invoke(Strings.MenuScrollCapture, string.Format(Strings.NoticeScrollTooSmall, MinScrollSide), true, null);
            return false;
        }
        return BeginScroll(region, command.Outputs, command.Files);
    }

    /// <summary>The user ended the scrolling capture one way or another.</summary>
    private void FinishScroll(ScrollFinish how)
    {
        if (Scroll is not { } scroll) return;
        if (how == ScrollFinish.Cancel)
        {
            Cancel("scrolling capture left");
            return;
        }
        var (outputs, files) = (CaptureOutputs.None, (IReadOnlyList<string>)[]);
        if (how == ScrollFinish.Enter)
        {
            if (_scrollOutputs != CaptureOutputs.None) (outputs, files) = (_scrollOutputs, _scrollFiles);
            else how = AppSettings.Current.EnterAction switch
            {
                CaptureAction.Pin => ScrollFinish.Pin,
                CaptureAction.Save => ScrollFinish.Save,
                CaptureAction.QuickSave => ScrollFinish.QuickSave,
                // "Do nothing" would leave no key that keeps the picture.
                _ => ScrollFinish.Copy,
            };
        }
        outputs = how switch
        {
            ScrollFinish.Enter => outputs,
            ScrollFinish.Pin => CaptureOutputs.Pin,
            ScrollFinish.Save => CaptureOutputs.FileDialog,
            ScrollFinish.QuickSave => CaptureOutputs.QuickSave,
            _ => CaptureOutputs.Clipboard,
        };
        if (outputs.HasFlag(CaptureOutputs.FileDialog))
        {
            // Cancelling the dialog goes back to scrolling (spec 01 §1.15).
            if (AskOverScroll(scroll, () => ImageOutput.AskSavePath(scroll.Handle, _windowTitle)) is not { } path) return;
            (outputs, files) = (outputs & ~CaptureOutputs.FileDialog | CaptureOutputs.File, files.Contains(path, StringComparer.OrdinalIgnoreCase) ? files : [.. files, path]);
        }

        HDC printer = default;
        if (outputs.HasFlag(CaptureOutputs.Print))
        {
            if (AskOverScroll<HDC?>(scroll, () => Printing.AskPrinter(scroll.Handle) is { IsNull: false } chosen ? chosen : null) is not { } answer) return;
            (printer, outputs) = (answer, outputs & ~CaptureOutputs.Print);
        }

        // Scrolling it all again is a lot to ask, so it is closed only once nothing can go wrong
        // any more that another try would put right.
        if (!TakeScrolled(scroll, outputs, files, out var pixels, out int height))
        {
            if (!printer.IsNull) PInvoke.DeleteDC(printer);
            scroll.Resume();
            return;
        }
        outputs &= ~CaptureOutputs.Clipboard;
        var region = scroll.Region;
        float scale = MonitorAt(new PointI(region.Left, region.Top)).Scale;
        CloseScroll();
        ImageOutput.AutoSave(pixels, region.Width, height, _windowTitle);
        RememberRegion(region);
        if (!printer.IsNull) Printing.PrintInBackground(printer, pixels, region.Width, height, scale);
        try
        {
            Output(pixels, new RectI(region.Left, region.Top, region.Width, height), scale, outputs, files);
        }
        catch (Exception ex) when (outputs.HasFlag(CaptureOutputs.Pin))
        {
            Log.Error("The scrolling capture could not be pinned", ex);
            Feedback.Notifier?.Invoke(Strings.NotSavedTitle, Strings.ScrollNotDelivered, true, () => ImageOutput.SaveElsewhere(pixels, region.Width, height));
        }
    }

    /// <summary>Puts the picture together and copies it if asked to. False, with a message, when that fails or a file could not be written.</summary>
    private bool TakeScrolled(ScrollCapture scroll, CaptureOutputs outputs, IReadOnlyList<string> files, out byte[] pixels, out int height)
    {
        (pixels, height) = ([], 0);
        IEnumerable<string> targets = outputs.HasFlag(CaptureOutputs.File) ? files : [];
        if (outputs.HasFlag(CaptureOutputs.QuickSave))
            targets = targets.Append(FileNameTemplate.Unique(Path.Combine(ImageOutput.QuickSaveDirectory, ImageOutput.DefaultFileName(DateTime.Now, _windowTitle)), File.Exists));
        if (targets.FirstOrDefault(file => !ImageOutput.CanWrite(file)) is { } blocked)
        {
            Feedback.Notifier?.Invoke(Strings.NotSavedTitle, string.Format(Strings.ScrollNotSaved, Path.GetFileName(blocked)), true, null);
            return false;
        }
        try
        {
            (pixels, height) = scroll.Picture();
            if (!outputs.HasFlag(CaptureOutputs.Clipboard) || CopyImage(pixels, scroll.Region.Width, height)) return true;
            Feedback.Notifier?.Invoke(Strings.ScrollNotCopiedTitle, Strings.ScrollNotCopied, true, null);
        }
        catch (OutOfMemoryException ex)
        {
            Log.Error($"No memory for a picture of {scroll.Region.Width}×{scroll.Height}", ex);
            Feedback.Notifier?.Invoke(Strings.ScrollNoMemoryTitle, Strings.ScrollNoMemory, true, null);
        }
        return false;
    }

    /// <summary>Shows a dialog that belongs to the scrolling capture. Null when the user gave up, or the capture ended meanwhile.</summary>
    private T? AskOverScroll<T>(ScrollCapture scroll, Func<T?> ask)
    {
        scroll.Pause();
        _inDialog = true;
        _scrollInDialog = scroll;
        T? answer;
        try
        {
            answer = ask();
        }
        finally
        {
            _inDialog = false;
            _scrollInDialog = null;
        }
        if (!ReferenceEquals(Scroll, scroll))
        {
            // Cancelled from the tray while the dialog was open.
            if (answer is HDC printer) PInvoke.DeleteDC(printer);
            scroll.Dispose();
            return default;
        }
        if (answer is null) scroll.Resume();
        return answer;
    }

    private void CloseScroll()
    {
        if (Scroll is not { } scroll) return;
        Scroll = null;
        _scrollOutputs = CaptureOutputs.None;
        _scrollFiles = [];
        // A dialog that belongs to the panel must not lose its owner; AskOverScroll cleans up then.
        if (ReferenceEquals(_scrollInDialog, scroll)) scroll.Hide();
        else scroll.Dispose();
    }
}
