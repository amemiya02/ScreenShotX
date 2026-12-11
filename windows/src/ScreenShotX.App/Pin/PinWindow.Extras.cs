namespace ScreenShotX.App.Pin;

// The pin's shadow, showing only some pins (Solo), animated images, printing, one virtual
// desktop, and the context menu's file entries (spec 03 §3.3, §3.6, §3.8, §3.9).
internal sealed unsafe partial class PinWindow
{
    private const uint DesktopRecheckMilliseconds = 600, HiddenAnimationMilliseconds = 250;
    private const int DesktopTries = 5;

    // The pins that are shown while the rest of the group is put aside; null when all are shown.
    private static HashSet<PinWindow>? _solo;

    private PinAnimation? _animation;
    // How an animated pin's frames are turned and mirrored against its file (spec 03 §3.10).
    private PinOrientation _orientation;
    private int _frameIndex;

    private bool _oneDesktop;
    // The desktop the pin belongs on; empty while it is not known.
    private Guid _desktop;
    // Just shown again: it has to go back to its own desktop, whichever is in view now.
    private bool _replace;
    private int _desktopTries;

    /// <summary>Asks for an image file to put into a pin. The self-test answers for the user.</summary>
    public static Func<HWND, string?>? AskImageFile { get; set; }

    /// <summary>A pin made from a capture: where the region was, or centred like any other pin (spec 03 §3.2).</summary>
    public static PinWindow CreateFromCapture(byte[] bgra, int width, int height, PointI capturedAt, float scale)
    {
        if (AppSettings.Current.PinUseCapturePosition) return Create(bgra, width, height, capturedAt, scale);
        var monitor = CursorMonitor();
        return Create(bgra, width, height, PinPlacement.Centered(monitor.Bounds, width, height), monitor.Scale);
    }

    /// <summary>The scale factor of the screen the pin was made on.</summary>
    public float Scale => _scale;

    // ---- Shadow ----

    private int Margin(bool shadow) => shadow ? Math.Max(_line + 1, (int)MathF.Round(ShadowDip * _scale)) : _line;

    /// <summary>Gives the pin a soft shadow, or the thin frame instead. The picture stays where it is.</summary>
    public void SetShadow(bool on, bool save = true)
    {
        if (_shadow == on) return;
        var bounds = WindowBounds;
        int change = Margin(on) - _frame;
        _shadow = on;
        _frame += change;
        PInvoke.SetWindowPos(Handle, default, bounds.X - change, bounds.Y - change, bounds.Width + change * 2, bounds.Height + change * 2,
            SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        Refresh();
        if (save) PinStore.SaveManifest();
    }

    // ---- Solo ----

    /// <summary>True while only some pins of the group are shown (spec 03 §3.6).</summary>
    public static bool SoloActive => _solo is not null;

    public bool IsSolo => _solo?.Contains(this) == true;

    /// <summary>Shows only these pins; the others of the group stay as they are, out of sight.</summary>
    public static void Solo(IReadOnlyList<PinWindow> pins)
    {
        var shown = pins.Where(p => Open.Contains(p) && p.Group == CurrentGroup).ToHashSet();
        if (shown.Count == 0) return;
        int others = All.Count - shown.Count;
        // A selection may reach beyond what stays on screen.
        foreach (var pin in Selection.Where(p => !shown.Contains(p)).ToArray()) ToggleSelected(pin);
        _solo = shown;
        _allHidden = false;
        ApplyVisibility();
        PinStore.SaveManifest();
        PinHint.Show(string.Format(Strings.HintSolo, others));
        Log.Info($"Solo: {shown.Count} pins shown, {others} put aside");
    }

    /// <summary>Shows the whole group again.</summary>
    public static void EndSolo()
    {
        if (_solo is null) return;
        _solo = null;
        ApplyVisibility();
        Log.Info("Solo ended");
    }

    // The pin is closed or gone. When it was the last one shown alone, the others come back.
    private void LeaveSolo()
    {
        if (_solo is null || !_solo.Remove(this) || _solo.Count > 0) return;
        _solo = null;
        ApplyVisibility();
    }

    // ---- Animated images ----

    public bool IsAnimated => _animation is not null;

    /// <summary>Which frame of an animated pin is showing.</summary>
    public int FrameIndex => _frameIndex;

    /// <summary>Name of the animated image's file inside the pins folder (spec 03 §3.10).</summary>
    public string AnimationFile { get; private set; } = "";

    /// <summary>
    /// What the pin's image file holds: the picture, or for an animated pin its first frame as
    /// it is in the animation's file, before any turn or flip.
    /// </summary>
    public (byte[] Pixels, int Width, int Height) StoredImage => _animation is { } a
        ? (a.FirstFrame, a.BaseWidth, a.BaseHeight)
        : (_pixels, _width, _height);

    private void StartAnimation(PinAnimation animation, PinOrientation orientation, bool saveFile, string? fileName = null)
    {
        _animation = animation;
        _orientation = orientation;
        _frameIndex = 0;
        AnimationFile = fileName ?? Id + PinAnimation.Extension;
        // All frames are drawn the same way, with transparency if any of them has some.
        if (animation.HasAlpha != _alpha)
        {
            _alpha = animation.HasAlpha;
            Refresh();
        }
        if (saveFile) PinStore.SaveFile(AnimationFile, animation.File);
        PInvoke.SetTimer(Handle, AnimationTimer, (uint)animation.Delays[0], null);
    }

    /// <summary>The pin becomes a still picture of the frame it shows; the animation's file goes.</summary>
    private void StopAnimation()
    {
        if (_animation is null) return;
        PInvoke.KillTimer(Handle, AnimationTimer);
        _animation = null;
        _orientation = default;
        PinStore.DeleteImage(AnimationFile);
    }

    private void NextFrame()
    {
        if (_animation is not { } animation)
        {
            PInvoke.KillTimer(Handle, AnimationTimer);
            return;
        }
        // Nothing is drawn for a pin nobody sees; it goes on from where it was.
        if (!PInvoke.IsWindowVisible(Handle))
        {
            PInvoke.SetTimer(Handle, AnimationTimer, HiddenAnimationMilliseconds, null);
            return;
        }
        _frameIndex = (_frameIndex + 1) % animation.Frames.Length;
        _pixels = animation.Frames[_frameIndex];
        if (_image is not null)
        {
            fixed (byte* source = _pixels)
                Buffer.MemoryCopy(source, _image.Pixels, (long)_image.Stride * _height, (long)_width * _height * 4);
        }
        Refresh();
        PInvoke.SetTimer(Handle, AnimationTimer, (uint)animation.Delays[_frameIndex], null);
    }

    // Turns or mirrors every frame. The file stays as it is; the record says how it is shown.
    private void TurnAnimation(ImageChange change, PinOrientation orientation)
    {
        if (_animation is not { } animation) return;
        if (_thumbnail) SetThumbnail(false, null, save: false);
        _animation = animation = animation.Changed(change);
        _orientation = orientation;
        _image?.Dispose();
        _image = null;
        (_pixels, _width, _height) = (animation.Frames[_frameIndex], animation.Width, animation.Height);
        _fingerprint = 0;
        ResizeToView();
        PinStore.SaveManifest();
    }

    // ---- Printing ----

    private void Print() => PinPrinter.Print(Handle, Pixels, _width, _height, _scale);

    // ---- One virtual desktop ----

    /// <summary>True for a pin that shows on one virtual desktop only (spec 03 §3.8).</summary>
    public bool OneDesktop => _oneDesktop;

    /// <summary>
    /// Fixes the pin to one virtual desktop, or lets it show on all of them again. The system
    /// keeps a window on one desktop only if it is an ordinary window, and shows a tool window
    /// on every desktop; so the tool window style is what changes, and a pin fixed to a desktop
    /// is listed in the taskbar and by Alt+Tab like any ordinary window.
    /// </summary>
    /// <param name="desktop">The desktop to put it on; without one, the desktop it is on.</param>
    public void SetOneDesktop(bool on, Guid desktop = default, bool save = true)
    {
        if (_oneDesktop == on) return;
        _oneDesktop = on;
        _desktop = on ? desktop : default;
        _replace = on && desktop != default;
        _desktopTries = 0;
        var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        style = on ? style & ~WINDOW_EX_STYLE.WS_EX_TOOLWINDOW : style | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW;
        PInvoke.SetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, (int)style);
        if (on) SyncDesktop();
        else PInvoke.KillTimer(Handle, DesktopTimer);
        if (save) PinStore.SaveManifest();
    }

    /// <summary>
    /// Brings the pin and what the system knows about it together: a pin just shown again goes
    /// back to its own desktop, and a pin the user has moved in the task view belongs where it is now.
    /// </summary>
    /// <param name="again">Look once more in a moment: the system learns of a window a little after it appears.</param>
    /// <param name="shownAgain">The pin was out of sight and is back: it returns to its own desktop.</param>
    private void SyncDesktop(bool again = true, bool shownAgain = false)
    {
        if (!_oneDesktop || Handle.IsNull || !PInvoke.IsWindowVisible(Handle)) return;
        if (shownAgain && _desktop != default) _replace = true;
        Guid? now = VirtualDesktops.DesktopOf(Handle);
        if (_replace && now != _desktop)
        {
            if (!VirtualDesktops.MoveTo(Handle, _desktop))
            {
                // That desktop no longer exists: the pin stays on the one in view.
                _desktop = now ?? default;
                _replace = false;
            }
        }
        else if (now is { } current)
        {
            _desktop = current;
            _replace = false;
        }
        if (again) _desktopTries = 0;
        if (again || ((_replace || _desktop == default) && _desktopTries++ < DesktopTries))
            PInvoke.SetTimer(Handle, DesktopTimer, DesktopRecheckMilliseconds, null);
    }

    // The desktop as the manifest records it: null for a pin on all desktops.
    private Guid? DesktopForRecord()
    {
        if (!_oneDesktop) return null;
        if (!_replace && !Handle.IsNull && PInvoke.IsWindowVisible(Handle) && VirtualDesktops.DesktopOf(Handle) is { } now) _desktop = now;
        return _desktop;
    }

    // ---- Files ----

    /// <summary>"Replace by file…": the pin takes the picture of an image file the user picks.</summary>
    public void ReplaceByFile()
    {
        string? path = AskImageFile is { } ask ? ask(Handle) : PinFiles.AskImageFile(Handle);
        if (path is null) return;
        if (PinContent.FromFile(path, _scale, pathAsText: false) is { } content) ReplaceWith(content);
        else PinHint.Show(Strings.HintNotAnImage);
    }

    /// <summary>"View in folder": the pin's image file, selected in the pins folder.</summary>
    public void ViewInFolder()
    {
        if (PinStore.Directory is not { } directory) return;
        // The file of a pin just made may still be on its way to the disk.
        PinStore.Flush();
        Dialogs.Reveal(Path.Combine(directory, ImageFile));
    }
}
