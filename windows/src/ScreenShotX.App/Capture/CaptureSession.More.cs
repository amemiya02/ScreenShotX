using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Controls.Dialogs;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

// Interface element detection (Tab), the key hints, the cross lines, region presets, Space,
// F5 and the whiteboard (spec 01 §1.4–§1.9, §1.13), and the colour dialog (spec 02 §2.3).
internal sealed unsafe partial class CaptureSession
{
    /// <summary>Posted to a capture window when the answer to an element query is in; wParam is the query's number.</summary>
    public const uint ElementResultMessage = PInvoke.WM_APP + 21;

    private const int ScanE = 0x12, ScanP = 0x19, Scan2 = 0x03, ScanLeftBracket = 0x1A, ScanRightBracket = 0x1B;
    private const double AltTapMilliseconds = 400, EscapeTwiceMilliseconds = 700;
    private const nuint MessageTimer = 7;

    // The sixteen custom colours of the colour dialog, kept while the app runs.
    private static readonly uint[] CustomColors = new uint[16];

    private bool _whiteboard;
    private bool _singleScreenWhiteboard;
    private bool _toolbarHidden;
    private bool _spaceDown;
    private bool _refreshing;
    private bool _inDialog;

    private ElementFinder? _elements;
    private bool _elementMode;
    private int _elementQuery;
    // Queries up to this number were asked during an earlier capture.
    private int _elementFloor;
    private PointI? _elementAsked;
    private RectI? _elementRect;

    private long _altDownAt;
    private bool _altTap;
    private long _escapeAt;
    private string? _message;
    private long _messageUntil;

    /// <summary>True while the capture screen is a whiteboard (spec 01 §1.9).</summary>
    public bool IsWhiteboard => _whiteboard;

    /// <summary>True while interface elements, not just windows, are offered as the region (spec 01 §1.5).</summary>
    public bool ElementMode => _elementMode;

    /// <summary>True while the full-screen cross lines through the pointer are shown (spec 01 §1.6).</summary>
    public bool CrossLines { get; private set; }

    /// <summary>Where the size label was last drawn, in screen coordinates; null while there is none.</summary>
    public RectI? SizeLabel { get; set; }

    /// <summary>Where the key hints were last drawn, in screen coordinates; null while they are not shown.</summary>
    public RectI? KeyTips { get; set; }

    /// <summary>Called after a setting was changed from the capture screen (a region preset), so it gets saved.</summary>
    public Action? SettingsChanged { get; set; }

    /// <summary>A short notice shown on the capture screen for a moment, or null.</summary>
    public string? Message => _message is not null && Stopwatch.GetTimestamp() < _messageUntil ? _message : null;

    /// <summary>False where there is nothing to scroll: on the whiteboard and while a pin is annotated (spec 01 §1.15).</summary>
    public bool CanScroll => !FixedRegion;

    /// <summary>A pin being annotated and the whiteboard keep their area: it cannot be moved, resized or chosen again.</summary>
    private bool FixedRegion => _editingPin is not null || _whiteboard;

    private void ResetExtras()
    {
        _whiteboard = false;
        _singleScreenWhiteboard = false;
        _scrollPending = false;
        _toolbarHidden = false;
        _spaceDown = false;
        _elementRect = null;
        // Answers still on their way belong to a capture that is over.
        _elementFloor = ++_elementQuery;
        _elementAsked = null;
        _altTap = false;
        _escapeAt = 0;
        _message = null;
        CrossLines = false;
        SizeLabel = null;
        KeyTips = null;
    }

    private void ShowMessage(string text, double milliseconds = 1200)
    {
        _message = text;
        _messageUntil = Stopwatch.GetTimestamp() + (long)(milliseconds / 1000 * Stopwatch.Frequency);
        // The notice goes away on its own, also when nothing else causes a repaint.
        if (_windows.Count > 0) PInvoke.SetTimer(_windows[0].Handle, MessageTimer, (uint)milliseconds + 30, null);
        InvalidateAll();
    }

    public void OnTimer(OverlayWindow window, nuint id)
    {
        if (id != MessageTimer && id != TooltipTimer) return;
        PInvoke.KillTimer(window.Handle, id);
        if (id == TooltipTimer) ShowTooltipNow();
        InvalidateAll();
    }

    // ---- Interface elements ----

    /// <summary>Tab before a region is chosen: windows only, or the interface elements inside them (spec 01 §1.5).</summary>
    public void ToggleElementMode()
    {
        if (Model is not { HasSelection: false } || FixedRegion) return;
        _elementMode = !_elementMode;
        _elementRect = null;
        _elementAsked = null;
        _elementStepped = false;
        UpdateHover();
        ShowMessage(_elementMode ? Strings.NoticeElements : Strings.NoticeWindows);
    }

    /// <summary>
    /// What to offer in element mode: the element found last if the pointer is still in it, else
    /// the window. The question goes to a worker thread; the answer arrives as a message and
    /// refines the highlight, so a slow or stuck program never holds the capture screen up.
    /// </summary>
    private RectI? ElementUnderPointer(RectI? window, bool ask)
    {
        if (_finder?.HandleAt(Cursor) is not { } target) return window;
        if (ask && _windows.Count > 0 && _elementAsked != Cursor)
        {
            _elementAsked = Cursor;
            _elements ??= new ElementFinder();
            // Programs on the conservative list are not asked anything themselves (spec 01 §1.13).
            var conservative = AppSettings.Current.DetectConservativeProcesses;
            _elements.Ask(++_elementQuery, target, Cursor, _windows[0].Handle, ElementResultMessage,
                conservative.Count > 0 && ProcessList.Contains(conservative, ElementFinder.ProcessName(target)));
        }
        if (_elementRect is { } found && found.Contains(Cursor)) return found;
        // The pointer left what the wheel had chosen.
        _elementStepped = false;
        return window;
    }

    public void OnElementResult(int query)
    {
        // An answer to a question asked a few pixels back is still good if what it found is under
        // the pointer now; that is checked below.
        if (_elements?.Take() is not { } answer || answer.Query <= _elementFloor) return;
        if (!_elementMode || Model is not { HasSelection: false, Drag: DragKind.None } model) return;
        // Never larger than the window it is in, nor than the screen the pointer is on.
        var limit = (_finder?.WindowAt(Cursor, MonitorAt(Cursor).Bounds) ?? MonitorAt(Cursor).Bounds).Intersect(model.Bounds);
        var before = model.Shown;
        // What the wheel chose stays until the pointer leaves it; the answers go on telling what is around.
        if (_elementStepped && _elementRect is { } chosen && chosen.Contains(Cursor))
        {
            if (answer.Chain.Any(r => r == chosen || r.Intersect(limit) == chosen)) _elementChain = answer.Chain;
            return;
        }
        _elementStepped = false;
        _elementChain = answer.Chain;
        _elementRect = answer.Rect?.Intersect(limit) is { IsEmpty: false } rect && rect.Contains(Cursor) ? rect : null;
        UpdateHover(ask: false);
        if (model.Shown != before) InvalidateAll();
    }

    // ---- Key hints ----

    /// <summary>The key hints are shown unless turned off, and never on the whiteboard (spec 01 §1.9).</summary>
    public bool KeyTipsVisible => AppSettings.Current.ShowKeyTips && !_whiteboard && Model is { Drag: DragKind.None } && Editor is { Draft: null, IsDragging: false };

    /// <summary>What the hints say right now; it depends on what the keys would do (spec 01 §1.4).</summary>
    public IReadOnlyList<(string Keys, string Text)> KeyTipRows()
    {
        if (Model is not { } model) return [];
        if (Editor is { Tool: not null }) return Strings.TipsAnnotating;
        if (_editingPin is not null) return Strings.TipsPin;
        return model.HasSelection ? Strings.TipsRegion : Strings.TipsNoRegion;
    }

    private bool NearKeyTips(PointI p) =>
        KeyTips is { } r && p.X >= r.Left - 48 && p.X < r.Right + 48 && p.Y >= r.Top - 48 && p.Y < r.Bottom + 48;

    // ---- Cross lines ----

    public void ToggleCrossLines()
    {
        if (AppSettings.Current.CrossLinesDisabled || _whiteboard || !IsActive) return;
        CrossLines = !CrossLines;
        InvalidateAll();
    }

    // ---- Space, Tab ----

    private void OnSpace()
    {
        if (Model is not { } model) return;
        _spaceDown = true;
        // While the selection is being drawn or resized, Space makes the pointer carry it (see OnMouseMove).
        if (model.Drag != DragKind.None) return;
        // Space takes the highlighted area (spec 01 §1.4).
        if (model.AdoptHover())
        {
            InvalidateAll();
            OnRegionChosen();
            return;
        }
        if (!model.HasSelection) return;
        _toolbarHidden = !_toolbarHidden;
        InvalidateAll();
    }

    public void OnKeyUp(VIRTUAL_KEY key)
    {
        if (key == VIRTUAL_KEY.VK_SPACE) _spaceDown = false;
    }

    /// <summary>Tab: while annotating, the other shape of the pair; before a region exists, windows or elements (spec 04 §4.3).</summary>
    private void OnTab()
    {
        if (Editor is { Tool: { } tool } editor)
        {
            if (AnnotationGeometry.Sibling(tool) is not { } sibling) return;
            CommitText();
            editor.SelectTool(sibling);
            InvalidateAll();
            return;
        }
        ToggleElementMode();
    }

    // ---- Region presets ----

    /// <summary>
    /// Gives the selection a preset's size. An existing selection keeps its top-left corner;
    /// without one the region is centred on the pointer. It is moved, and if need be shrunk, to
    /// stay on the screens.
    /// </summary>
    public void ApplyPreset(RegionPreset preset)
    {
        if (Model is not { } model || FixedRegion) return;
        var bounds = model.Bounds;
        int width = Math.Min(preset.Width, bounds.Width), height = Math.Min(preset.Height, bounds.Height);
        int x = model.Selection?.Left ?? Cursor.X - width / 2, y = model.Selection?.Top ?? Cursor.Y - height / 2;
        x = Math.Clamp(x, bounds.Left, bounds.Right - width);
        y = Math.Clamp(y, bounds.Top, bounds.Bottom - height);
        model.Select(new RectI(x, y, width, height));
        InvalidateAll();
    }

    /// <summary>Saves the selection's size under a name; an empty name becomes the size itself. The same name again replaces.</summary>
    public void SavePreset(string name)
    {
        if (Model?.Selection is not { } s) return;
        name = name.Trim().ReplaceLineEndings(" ");
        if (name.Length == 0) name = $"{s.Width} × {s.Height}";
        var presets = AppSettings.Current.RegionPresets;
        presets.RemoveAll(p => p.Name == name);
        presets.Add(new RegionPreset(name, s.Width, s.Height));
        SettingsChanged?.Invoke();
        ShowMessage(string.Format(Strings.NoticePresetSaved, name));
    }

    public void RemovePreset(string name)
    {
        if (AppSettings.Current.RegionPresets.RemoveAll(p => p.Name == name) > 0) SettingsChanged?.Invoke();
    }

    /// <summary>The menu behind the size label and the P key: the presets, saving the current size, removing one.</summary>
    public void ShowPresetMenu(OverlayWindow window)
    {
        if (Model is not { } model || FixedRegion || model.Drag != DragKind.None) return;
        CommitText();
        var presets = AppSettings.Current.RegionPresets.ToList();
        const int first = 100, firstRemove = 10000, save = 1, typeSize = 2, freeRatio = 50, currentRatio = 51, firstRatio = 60;

        var menu = PInvoke.CreatePopupMenu();
        var remove = PInvoke.CreatePopupMenu();
        for (int i = 0; i < presets.Count; i++)
        {
            string label = presets[i].Name.Replace("&", "&&") + $"\t{presets[i].Width} × {presets[i].Height}";
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, (nuint)(first + i), label);
            PInvoke.AppendMenu(remove, MENU_ITEM_FLAGS.MF_STRING, (nuint)(firstRemove + i), label);
        }
        if (presets.Count == 0) PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | MENU_ITEM_FLAGS.MF_GRAYED, 0, Strings.PresetNone);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | (model.HasSelection ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), save, Strings.PresetSave);
        if (presets.Count > 0) PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)(nint)remove.Value, Strings.PresetRemove);
        // The size typed by hand, and the proportions the selection keeps (spec 01 §1.4).
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, typeSize, Strings.PresetTypeSize);
        var ratios = PInvoke.CreatePopupMenu();
        PInvoke.AppendMenu(ratios, MENU_ITEM_FLAGS.MF_STRING | (model.Ratio is null ? MENU_ITEM_FLAGS.MF_CHECKED : 0), freeRatio, Strings.RatioFree);
        for (int i = 0; i < Ratios.Length; i++)
            PInvoke.AppendMenu(ratios, MENU_ITEM_FLAGS.MF_STRING | (model.Ratio == Ratios[i].Ratio ? MENU_ITEM_FLAGS.MF_CHECKED : 0), (nuint)(firstRatio + i), Ratios[i].Name);
        PInvoke.AppendMenu(ratios, MENU_ITEM_FLAGS.MF_STRING | (model.HasSelection ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), currentRatio, Strings.RatioCurrent);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)(nint)ratios.Value, Strings.RatioMenu);

        PInvoke.GetCursorPos(out var pt);
        uint flags = (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY);
        int chosen = PInvoke.TrackPopupMenuEx(menu, flags, pt.X, pt.Y, window.Handle, null).Value;
        if (presets.Count == 0) PInvoke.DestroyMenu(remove);
        PInvoke.DestroyMenu(menu);
        if (!IsActive) return;

        if (chosen == save && Model?.Selection is { } s)
        {
            // The name is typed where the size label is; Enter saves, Esc gives up.
            var at = SizeLabel ?? new RectI(s.Left, s.Top, 0, 0);
            var home = WindowAt(new PointI(s.Left, s.Top));
            home.StartNameInput(new PointI(at.Left, at.Top), $"{s.Width} × {s.Height}");
            _textOwner = home;
            _spaceDown = false;
        }
        else if (chosen == typeSize)
        {
            // Typed where the pointer is; Enter applies, Esc gives up.
            var home = WindowAt(Cursor);
            var at = Model?.Selection is { } now ? SizeLabel ?? new RectI(now.Left, now.Top, 0, 0) : new RectI(Cursor.X, Cursor.Y, 0, 0);
            home.StartNameInput(new PointI(at.Left, at.Top), Model?.Selection is { } current ? $"{current.Width} × {current.Height}" : "");
            _textOwner = home;
            _sizeInput = true;
            _spaceDown = false;
        }
        else if (chosen == freeRatio) SetRatio(null);
        else if (chosen == currentRatio && Model?.Selection is { } shape) SetRatio(shape.Width / (double)shape.Height);
        else if (chosen >= firstRatio && chosen - firstRatio < Ratios.Length) SetRatio(Ratios[chosen - firstRatio].Ratio);
        else if (chosen >= firstRemove && chosen - firstRemove < presets.Count) RemovePreset(presets[chosen - firstRemove].Name);
        else if (chosen >= first && chosen - first < presets.Count) ApplyPreset(presets[chosen - first]);
        InvalidateAll();
    }

    // ---- F5 ----

    /// <summary>
    /// F5: freezes the screen again as it is now, keeping the selection and the annotations
    /// (spec 01 §1.8). The capture windows step aside for the moment the screen is grabbed.
    /// </summary>
    public bool Refresh()
    {
        if (Frame is null || Model is not { } model || FixedRegion || model.Drag != DragKind.None) return false;
        CommitText();
        Editor?.FinishPending();
        bool pointerShown = PointerShown;
        _refreshing = true;
        try
        {
            foreach (var w in _windows) PInvoke.ShowWindow(w.Handle, SHOW_WINDOW_CMD.SW_HIDE);
            // Twice: the first pass of the compositor may still hold the picture with our windows in it.
            PInvoke.DwmFlush();
            PInvoke.DwmFlush();

            Frame fresh;
            try
            {
                _finder = WindowFinder.Snapshot();
                _finder.Exclude(AppSettings.Current.DetectExcludeProcesses);
                fresh = ScreenGrabber.Grab(model.Bounds);
            }
            catch (Exception ex)
            {
                Log.Error("Screen grab failed", ex);
                fresh = Frame;
            }
            if (!ReferenceEquals(fresh, Frame))
            {
                // A replayed capture is left behind: this is the screen as it is now.
                ForgetHistoryFrame();
                Frame.Dispose();
                Frame = fresh;
                GrabPointer();
                if (pointerShown) SwapPointer(fresh);
                Editor?.ForgetSources();
            }
            _elementRect = null;
            _elementAsked = null;
            foreach (var w in _windows) w.Show(Frame);
            var target = _windows.FirstOrDefault(w => w.Monitor.Bounds.Contains(Cursor)) ?? _windows[0];
            if (!PInvoke.SetForegroundWindow(target.Handle))
                Log.Warn("Capture window could not get foreground focus back after the refresh");
        }
        finally
        {
            _refreshing = false;
        }
        UpdateHover();
        InvalidateAll();
        Log.Info("Capture refreshed");
        return true;
    }

    // ---- Whiteboard ----

    /// <summary>
    /// The whiteboard (spec 01 §1.9): every screen white, the pen selected, the toolbar hidden
    /// until Space. Nothing of the real screen is in it, and it is not a capture: it leaves no
    /// record and no remembered region. The command may ask for another fill colour, or for the
    /// screen under the pointer only.
    /// </summary>
    public bool StartWhiteboard(WhiteboardCommand? options = null)
    {
        if (IsBusy) return false;
        Prepare();
        if (_monitors.Count == 0) return false;
        PInvoke.GetCursorPos(out var pt);
        Cursor = new PointI(pt.X, pt.Y);
        var bounds = options is { CurrentScreen: true } ? MonitorAt(Cursor).Bounds : Monitors.VirtualBounds(_monitors);
        uint fill = options?.Color ?? 0xFFFFFF;
        _windowTitle = null;
        try
        {
            Frame = Frame.Create(bounds);
            // Pixels are blue, green, red, unused.
            MemoryMarshal.Cast<byte, uint>(new Span<byte>(Frame.Pixels, checked(Frame.Stride * Frame.Height))).Fill(fill & 0xFFFFFF);
        }
        catch (Exception ex)
        {
            Log.Error("The whiteboard could not be created", ex);
            Frame?.Dispose();
            Frame = null;
            return false;
        }

        _whiteboard = true;
        _singleScreenWhiteboard = options is { CurrentScreen: true };
        _toolbarHidden = true;
        Model = new SelectionModel(bounds);
        Model.Select(bounds);
        Editor = NewEditor();
        Editor.SelectTool(AnnotationKind.Pen);
        try
        {
            // With one screen only, the others stay as they are and can be used.
            foreach (var w in _windows)
                if (w.Monitor.Bounds.Intersect(bounds) == w.Monitor.Bounds) w.Show(Frame);
        }
        catch (Exception ex)
        {
            Log.Error("Showing the whiteboard failed", ex);
            Finish();
            return false;
        }
        if (AppSettings.Current.BlockWinKey) WinKeyHook.Install();
        PInvoke.SetForegroundWindow(WindowAt(Cursor).Handle);
        Log.Info($"Whiteboard opened {bounds.Width}×{bounds.Height}, fill #{fill & 0xFFFFFF:x6}");
        return true;
    }

    /// <summary>On the whiteboard one Esc only says how to leave; a second one soon after leaves (spec 01 §1.9).</summary>
    private bool ConfirmEscape(string notice)
    {
        long now = Stopwatch.GetTimestamp();
        if (_escapeAt != 0 && Stopwatch.GetElapsedTime(_escapeAt, now).TotalMilliseconds <= EscapeTwiceMilliseconds) return true;
        _escapeAt = now;
        ShowMessage(notice, EscapeTwiceMilliseconds);
        return false;
    }

    // ---- Toolbar options ----

    /// <summary>A cell of the toolbar's second row was pressed.</summary>
    public void PressOption(ToolOption option, OverlayWindow window)
    {
        if (Editor is not { } editor) return;
        switch (option)
        {
            case ToolOption.MoreColors: PickColor(window); break;
            case ToolOption.SizeDown: editor.StepSize(-1); break;
            case ToolOption.SizeUp: editor.StepSize(1); break;
            case ToolOption.LineStyle: editor.StepLineStyle(); break;
            case ToolOption.Filled: editor.ToggleFilled(); break;
            case ToolOption.Rounded: editor.ToggleRounded(); break;
            case ToolOption.Mode: editor.ToggleMode(); break;
            case ToolOption.Bold: editor.ToggleBold(); break;
            case ToolOption.Italic: editor.ToggleItalic(); break;
            case ToolOption.Outline: editor.ToggleOutline(); break;
            case ToolOption.Font: PickFont(window); break;
        }
        InvalidateAll();
    }

    /// <summary>The system colour dialog, for a colour that is not among the presets (spec 02 §2.3).</summary>
    private void PickColor(OverlayWindow window)
    {
        if (Editor is not { } editor) return;
        uint rgb = editor.Color;
        fixed (uint* custom = CustomColors)
        {
            var dialog = new CHOOSECOLORW
            {
                lStructSize = (uint)sizeof(CHOOSECOLORW),
                hwndOwner = window.Handle,
                // The dialog counts colours as 0x00BBGGRR.
                rgbResult = new COLORREF(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF)),
                lpCustColors = (COLORREF*)custom,
                Flags = CHOOSECOLOR_FLAGS.CC_RGBINIT | CHOOSECOLOR_FLAGS.CC_FULLOPEN | CHOOSECOLOR_FLAGS.CC_ANYCOLOR,
            };
            bool ok;
            _inDialog = true;
            try
            {
                ok = PInvoke.ChooseColor(&dialog);
            }
            finally
            {
                _inDialog = false;
            }
            if (!ok || !IsActive || !ReferenceEquals(Editor, editor)) return;
            uint chosen = dialog.rgbResult.Value;
            editor.SetColor(((chosen & 0xFF) << 16) | (chosen & 0xFF00) | ((chosen >> 16) & 0xFF));
        }
        PInvoke.SetForegroundWindow(window.Handle);
    }
}
