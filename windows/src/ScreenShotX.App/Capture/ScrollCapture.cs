using System.Diagnostics;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

/// <summary>How a scrolling capture is asked to end (spec 01 §1.15).</summary>
internal enum ScrollFinish
{
    Cancel,
    /// <summary>What Enter does in a capture, or the targets the capture was started with.</summary>
    Enter,
    Copy,
    Save,
    QuickSave,
    Pin,
}

/// <summary>
/// One scrolling capture while it runs (spec 01 §1.15): looks at a region of the live screen
/// again and again and joins what scrolls through it (<see cref="ScrollStitcher"/>). It owns the
/// frame round the region and the panel beside it, and turns the wheel when asked to
/// (<see cref="AutoScroll"/>). What becomes of the picture is the capture session's business.
/// </summary>
internal sealed unsafe class ScrollCapture : IDisposable
{
    private const uint LookMilliseconds = 66;
    private const double EscapeTwiceMilliseconds = 2000;
    private const float PanelGapDip = 12f;

    private readonly Action<ScrollFinish> _finish;
    private readonly bool _hasTargets;
    private readonly ScrollStitcher _picture;
    private readonly Frame _view;
    private readonly ScrollPanel _panel;
    private readonly ScrollFrame _frame;
    // The program being scrolled, and whether its window is one that a plain grab may miss.
    private readonly HWND _program;
    private readonly bool _layered;

    private StitchResult _last;
    private AutoScroll? _auto;
    // How scrolling by itself ended; said until the content moves again.
    private AutoScrollEnd _autoEnd;
    private long _escapeAt;
    private bool _enterHeld, _escapeHeld, _grabFailed, _disposed;
    private (int Height, string Status) _shown;

    /// <param name="region">The region to look at, in screen coordinates.</param>
    /// <param name="screen">The screen the panel goes on.</param>
    /// <param name="hasTargets">The capture was started with output targets, which Enter and the copy button deliver to.</param>
    /// <param name="finish">Called when the user ends it. The callee disposes of this object, or goes on with it.</param>
    public ScrollCapture(RectI region, MonitorInfo screen, bool hasTargets, Action<ScrollFinish> finish)
    {
        Region = region;
        _hasTargets = hasTargets;
        _finish = finish;
        _picture = new ScrollStitcher(region.Width, region.Height);

        // The program under the region gets the keyboard, so that its keys scroll it too. Not one
        // of our own windows: a pin over the region stays what it is.
        var middle = new System.Drawing.Point(region.Left + region.Width / 2, region.Top + region.Height / 2);
        _program = PInvoke.GetAncestor(PInvoke.WindowFromPoint(middle), GET_ANCESTOR_FLAGS.GA_ROOT);
        uint process = 0;
        if (!_program.IsNull) _ = PInvoke.GetWindowThreadProcessId(_program, &process);
        if (process == (uint)Environment.ProcessId) _program = default;
        // Copying layered windows makes the pointer flicker on some machines; only where it is needed.
        _layered = _program.IsNull || ((WINDOW_EX_STYLE)PInvoke.GetWindowLong(_program, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE)).HasFlag(WINDOW_EX_STYLE.WS_EX_LAYERED);

        // A key that was used to start is still down; it must not end it at once.
        _enterHeld = IsDown(VIRTUAL_KEY.VK_RETURN);
        _view = Frame.Create(region);
        try
        {
            // The first look is what there is, whatever happens next.
            ScreenGrabber.GrabInto(_view, _layered);
            _last = _picture.Add(View);

            _frame = new ScrollFrame(region, screen.Scale);
            var (width, height) = ScrollPanel.SizeAt(screen.Scale);
            _panel = new ScrollPanel(this, ScrollPanelPlacement.Place(region, width, height, OverlayStyle.Px(PanelGapDip, screen.Scale), screen.Bounds), screen.Scale);
            _panel.Show();
            Activate();
            _panel.TakeKeys();
            _panel.StartLooking(LookMilliseconds);
        }
        catch
        {
            _panel?.Destroy();
            _frame?.Destroy();
            _view.Dispose();
            throw;
        }
    }

    public RectI Region { get; }

    /// <summary>The panel's window: the owner of dialogs.</summary>
    public HWND Handle => _panel.Handle;

    public ScrollPanel Panel => _panel;
    public ScrollFrame Border => _frame;

    /// <summary>Size of the picture so far.</summary>
    public int Width => _picture.Width;
    public int Height => _picture.Height;

    /// <summary>True once something was added to the first view.</summary>
    public bool HasGrown => Height > Region.Height;

    public bool AutoRunning => _auto is not null;

    /// <summary>What came of the last look, for the self-test.</summary>
    public StitchResult LastResult => _last;

    private ReadOnlySpan<byte> View => new(_view.Pixels, _view.Stride * _view.Height);

    /// <summary>The picture so far, top-down opaque BGRA, <see cref="Width"/> pixels wide.</summary>
    public (byte[] Pixels, int Height) Picture()
    {
        _picture.TrimOverscroll();
        return (_picture.ToImage(), _picture.Height);
    }

    public int DrawPreview(Span<uint> target, int width, int height) => _picture.DrawEnd(target, width, height);

    // ---- Looking ----

    /// <summary>Looks at the region once: about fifteen times a second.</summary>
    public void Look()
    {
        if (_disposed) return;
        if (_enterHeld && !IsDown(VIRTUAL_KEY.VK_RETURN)) _enterHeld = false;
        if (_escapeHeld && !IsDown(VIRTUAL_KEY.VK_ESCAPE)) _escapeHeld = false;
        try
        {
            ScreenGrabber.GrabInto(_view, _layered);
            _grabFailed = false;
        }
        catch (InvalidOperationException ex)
        {
            // The screen is locked, or a question of the system is over it. What there is stays.
            if (!_grabFailed) Log.Warn($"Scrolling capture: {ex.Message}");
            _grabFailed = true;
            return;
        }
        _last = _picture.Add(View);
        if (_last is StitchResult.Added or StitchResult.Moved && _picture.LastMove != 0) _autoEnd = AutoScrollEnd.None;
        if (_auto is { } auto) RunAuto(auto);
        _frame.Alert = _last == StitchResult.Lost;
        Update();
    }

    // The panel is drawn again only when it would look different.
    private void Update()
    {
        var now = (Height, Status.Text);
        if (now == _shown) return;
        _shown = now;
        _panel.Invalidate();
    }

    // ---- Scrolling by itself ----

    public void ToggleAuto()
    {
        if (_auto is not null)
        {
            StopAuto(AutoScrollEnd.None);
            return;
        }
        // The wheel goes to what is under the pointer.
        if (!PointerOverContent())
        {
            var aim = ScrollPanelPlacement.Aim(Region, _panel.Bounds);
            PInvoke.SetCursorPos(aim.X, aim.Y);
        }
        _auto = new AutoScroll(Region.Height);
        _autoEnd = AutoScrollEnd.None;
        Log.Info("Scrolling capture: scrolling by itself");
        _panel.Invalidate();
    }

    private void RunAuto(AutoScroll auto)
    {
        if (!PointerOverContent())
        {
            StopAuto(AutoScrollEnd.None);
            return;
        }
        int wheel = auto.Next(_last, _picture.LastMove);
        if (wheel != 0) TurnWheel(wheel);
        if (auto.Ended != AutoScrollEnd.None) StopAuto(auto.Ended);
    }

    private void StopAuto(AutoScrollEnd end)
    {
        if (_auto is null) return;
        _auto = null;
        _autoEnd = end;
        Log.Info($"Scrolling capture: stopped scrolling by itself ({(end == AutoScrollEnd.None ? "by the user" : end)}), {Width}×{Height}");
        _panel.Invalidate();
    }

    private bool PointerOverContent()
    {
        if (!PInvoke.GetCursorPos(out var p)) return false;
        var at = new PointI(p.X, p.Y);
        return Region.Contains(at) && !_panel.Bounds.Contains(at);
    }

    private static void TurnWheel(int amount)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_MOUSE };
        input.Anonymous.mi.dwFlags = MOUSE_EVENT_FLAGS.MOUSEEVENTF_WHEEL;
        input.Anonymous.mi.mouseData = unchecked((uint)amount);
        PInvoke.SendInput(1, &input, sizeof(INPUT));
    }

    // ---- What the panel says ----

    /// <summary>The line on the panel: the name of the button under the pointer, else what to do next; and whether something is wrong.</summary>
    public (string Text, bool Alert) Status
    {
        get
        {
            if (_escapeAt != 0 && Stopwatch.GetElapsedTime(_escapeAt).TotalMilliseconds <= EscapeTwiceMilliseconds) return (Strings.ScrollEscapeAgain, true);
            if (_panel?.Hover is { } button) return (Name(button), false);
            if (_last == StitchResult.Full || _autoEnd == AutoScrollEnd.Full) return (Strings.ScrollFull, true);
            if (_auto is not null) return (Strings.ScrollAutoRunning, false);
            if (_last == StitchResult.Lost) return (Strings.ScrollLost, true);
            if (_autoEnd == AutoScrollEnd.Lost) return (Strings.ScrollAutoLost, true);
            if (_autoEnd == AutoScrollEnd.Content) return (Strings.ScrollAutoEnd, false);
            return (HasGrown ? Strings.ScrollGoOn : Strings.ScrollStart, false);
        }
    }

    private string Name(ScrollButton button)
    {
        string name = button switch
        {
            ScrollButton.Auto => _auto is null ? Strings.ScrollAutoStart : Strings.ScrollAutoStop,
            ScrollButton.Cancel => Strings.ScrollCancel,
            ScrollButton.Pin => Strings.ScrollPin,
            ScrollButton.Save => Strings.ScrollSave,
            _ => _hasTargets ? Strings.ScrollDeliver : Strings.ScrollCopy,
        };
        // The key belongs to whichever of them Enter does.
        ScrollButton? enter = _hasTargets ? ScrollButton.Copy : AppSettings.Current.EnterAction switch
        {
            CaptureAction.Pin => ScrollButton.Pin,
            CaptureAction.Save => ScrollButton.Save,
            CaptureAction.QuickSave => null,
            _ => ScrollButton.Copy,
        };
        return button == enter ? string.Format(Strings.ScrollWithEnter, name) : name;
    }

    /// <summary>The interface language or the system's colours changed.</summary>
    public void Invalidate()
    {
        _panel.Invalidate();
        _frame.Invalidate();
    }

    // ---- Ending ----

    public void Press(ScrollButton button, bool shift)
    {
        switch (button)
        {
            case ScrollButton.Auto: ToggleAuto(); break;
            case ScrollButton.Cancel: _finish(ScrollFinish.Cancel); break;
            case ScrollButton.Pin: _finish(ScrollFinish.Pin); break;
            case ScrollButton.Save: _finish(shift ? ScrollFinish.QuickSave : ScrollFinish.Save); break;
            case ScrollButton.Copy: _finish(_hasTargets ? ScrollFinish.Enter : ScrollFinish.Copy); break;
        }
    }

    public void OnEnter()
    {
        if (!_enterHeld) _finish(ScrollFinish.Enter);
    }

    /// <summary>Esc: with something added to the first view, a second one soon after is needed to throw it away.</summary>
    public void OnEscape()
    {
        if (_escapeHeld) return;
        StopAuto(AutoScrollEnd.None);
        if (!HasGrown || (_escapeAt != 0 && Stopwatch.GetElapsedTime(_escapeAt).TotalMilliseconds <= EscapeTwiceMilliseconds))
        {
            _finish(ScrollFinish.Cancel);
            return;
        }
        _escapeAt = Stopwatch.GetTimestamp();
        Update();
    }

    /// <summary>Stands still while a dialog is open, which needs Enter and Esc for itself.</summary>
    public void Pause()
    {
        StopAuto(AutoScrollEnd.None);
        _panel.StopLooking();
        _panel.ReleaseKeys();
    }

    public void Resume()
    {
        if (_disposed) return;
        // The key that closed the dialog may still be down.
        _enterHeld = IsDown(VIRTUAL_KEY.VK_RETURN);
        _escapeHeld = IsDown(VIRTUAL_KEY.VK_ESCAPE);
        _panel.TakeKeys();
        _panel.StartLooking(LookMilliseconds);
        Activate();
    }

    /// <summary>Out of sight at once; the rest can wait until a dialog that belongs to the panel is closed.</summary>
    public void Hide()
    {
        Pause();
        PInvoke.ShowWindow(_panel.Handle, SHOW_WINDOW_CMD.SW_HIDE);
        PInvoke.ShowWindow(_frame.Handle, SHOW_WINDOW_CMD.SW_HIDE);
    }

    private void Activate()
    {
        if (!_program.IsNull && PInvoke.IsWindow(_program)) PInvoke.SetForegroundWindow(_program);
    }

    private static bool IsDown(VIRTUAL_KEY key) => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _auto = null;
        _panel.Destroy();
        _frame.Destroy();
        _view.Dispose();
    }
}
