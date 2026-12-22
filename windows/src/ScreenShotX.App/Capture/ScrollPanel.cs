using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

/// <summary>Buttons of the panel of a scrolling capture, in display order (spec 01 §1.15).</summary>
internal enum ScrollButton
{
    Auto,
    Cancel,
    Pin,
    Save,
    Copy,
}

/// <summary>
/// The panel beside the region of a scrolling capture: the end of the picture so far, its size,
/// what to do next, and the buttons. It never takes the focus, so the program being scrolled
/// keeps the keyboard; the system leaves it out of everything that copies the screen, so it may
/// lie over the region. What it shows and does is up to <see cref="ScrollCapture"/>.
/// </summary>
internal sealed unsafe class ScrollPanel : Win32Window
{
    private const string ClassName = "ScreenShotX.ScrollPanel";
    private const nuint LookTimer = 1;
    private const int EscapeKey = 1, EnterKey = 2;
    private const float PadDip = 12f, InnerDip = 192f, PreviewDip = 224f, SizeRowDip = 18f, StatusRowDip = 34f, ButtonDip = 34f, GapDip = 8f;
    private const float WidthDip = InnerDip + PadDip * 2;
    private const float HeightDip = PadDip + PreviewDip + GapDip + SizeRowDip + StatusRowDip + GapDip + ButtonDip + PadDip;

    // Segoe Fluent Icons; Segoe MDL2 Assets has the same code points.
    private const string GlyphDown = "\uE74B", GlyphStop = "\uE71A", GlyphClose = "\uE711", GlyphPin = "\uE718", GlyphSave = "\uE74E", GlyphCopy = "\uE8C8";
    private static readonly ScrollButton[] Buttons = Enum.GetValues<ScrollButton>();

    private readonly ScrollCapture _capture;
    private readonly float _scale;
    private readonly RectI[] _cells;
    private readonly RectI _preview;
    private readonly uint[] _previewPixels;
    private Frame? _surface;
    private int _hover = -1, _pressed = -1;
    // Where the pointer took hold of the panel, from its top-left corner; null while it is not being moved.
    private PointI? _grip;
    private bool _keys;

    /// <summary>The panel's size on a screen of the given scale.</summary>
    public static (int Width, int Height) SizeAt(float scale) => (OverlayStyle.Px(WidthDip, scale), OverlayStyle.Px(HeightDip, scale));

    public ScrollPanel(ScrollCapture capture, RectI bounds, float scale)
    {
        _capture = capture;
        _scale = scale;
        Bounds = bounds;
        int pad = Px(PadDip), inner = bounds.Width - pad * 2;
        _preview = new RectI(pad, pad, inner, Px(PreviewDip));
        _previewPixels = new uint[_preview.Width * _preview.Height];
        // The buttons share the width evenly.
        _cells = new RectI[Buttons.Length];
        int top = bounds.Height - pad - Px(ButtonDip);
        for (int i = 0; i < _cells.Length; i++)
        {
            int left = pad + inner * i / _cells.Length, right = pad + inner * (i + 1) / _cells.Length;
            _cells[i] = new RectI(left, top, right - left, Px(ButtonDip));
        }

        Theme.EnsureLoaded();
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE, bounds);
        // Windows 11 rounds the corners and adds the shadow; Windows 10 does not know the attribute.
        var corner = DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_ROUND;
        PInvoke.DwmSetWindowAttribute(Handle, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(int));
        if (!PInvoke.SetWindowDisplayAffinity(Handle, WINDOW_DISPLAY_AFFINITY.WDA_EXCLUDEFROMCAPTURE))
            Log.Warn("The scrolling capture's panel could not be kept out of the picture");
        _surface = Frame.Create(new RectI(0, 0, bounds.Width, bounds.Height));
    }

    /// <summary>Where the panel is, in screen coordinates; it can be moved with the mouse.</summary>
    public RectI Bounds { get; private set; }

    /// <summary>The button the pointer is on, or null.</summary>
    public ScrollButton? Hover => _hover >= 0 ? Buttons[_hover] : null;

    /// <summary>Where a button is, in screen coordinates.</summary>
    public RectI ButtonBounds(ScrollButton button) => _cells[(int)button].Offset(Bounds.X, Bounds.Y);

    private int Px(float dip) => OverlayStyle.Px(dip, _scale);

    public void Show()
    {
        Paint();
        PInvoke.SetWindowPos(Handle, HWND.HWND_TOPMOST, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    /// <summary>Draws the panel again when the system gets round to it.</summary>
    public void Invalidate() => PInvoke.InvalidateRect(Handle, (RECT*)null, false);

    // ---- The clock and the two keys ----

    public void StartLooking(uint milliseconds) => PInvoke.SetTimer(Handle, LookTimer, milliseconds, null);

    public void StopLooking() => PInvoke.KillTimer(Handle, LookTimer);

    /// <summary>Esc and Enter reach the panel although another program has the keyboard (spec 01 §1.15).</summary>
    public void TakeKeys()
    {
        if (_keys) return;
        _keys = true;
        bool escape = PInvoke.RegisterHotKey(Handle, EscapeKey, HOT_KEY_MODIFIERS.MOD_NOREPEAT, (uint)VIRTUAL_KEY.VK_ESCAPE);
        bool enter = PInvoke.RegisterHotKey(Handle, EnterKey, HOT_KEY_MODIFIERS.MOD_NOREPEAT, (uint)VIRTUAL_KEY.VK_RETURN);
        // The buttons still work without them.
        if (!escape || !enter) Log.Warn($"Scrolling capture: {(escape ? "Enter" : enter ? "Esc" : "Esc and Enter")} held by another program");
    }

    public void ReleaseKeys()
    {
        if (!_keys) return;
        _keys = false;
        PInvoke.UnregisterHotKey(Handle, EscapeKey);
        PInvoke.UnregisterHotKey(Handle, EnterKey);
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_TIMER when wParam.Value == LookTimer:
                _capture.Look();
                return default;

            case PInvoke.WM_HOTKEY:
                if (wParam.Value == EscapeKey) _capture.OnEscape();
                else if (wParam.Value == EnterKey) _capture.OnEnter();
                return default;

            case PInvoke.WM_PAINT:
                Paint();
                var dc = PInvoke.BeginPaint(Handle, out var ps);
                if (_surface is { } surface) PInvoke.BitBlt(dc, 0, 0, surface.Width, surface.Height, surface.DC, 0, 0, ROP_CODE.SRCCOPY);
                PInvoke.EndPaint(Handle, in ps);
                return default;

            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;

            case PInvoke.WM_MOUSEACTIVATE:
                return (LRESULT)3; // MA_NOACTIVATE

            case PInvoke.WM_SETCURSOR:
                PInvoke.SetCursor(PInvoke.LoadCursor(default, PInvoke.IDC_ARROW));
                return (LRESULT)1;

            case PInvoke.WM_MOUSEMOVE:
                OnMouseMove(new PointI(LoInt16(lParam), HiInt16(lParam)));
                return default;

            case PInvoke.WM_MOUSELEAVE:
                SetHover(-1);
                return default;

            case PInvoke.WM_LBUTTONDOWN:
            {
                var p = new PointI(LoInt16(lParam), HiInt16(lParam));
                _pressed = ButtonAt(p);
                // Anywhere else takes hold of the panel, to put it out of the way.
                _grip = _pressed < 0 ? p : null;
                PInvoke.SetCapture(Handle);
                Invalidate();
                return default;
            }

            case PInvoke.WM_LBUTTONUP:
            {
                int pressed = _pressed, at = ButtonAt(new PointI(LoInt16(lParam), HiInt16(lParam)));
                _pressed = -1;
                _grip = null;
                PInvoke.ReleaseCapture();
                Invalidate();
                // The last thing done here: it may be the end of this window.
                if (pressed >= 0 && pressed == at) _capture.Press(Buttons[pressed], shift: (wParam.Value & 0x4) != 0); // MK_SHIFT
                return default;
            }

            case PInvoke.WM_CAPTURECHANGED:
                _pressed = -1;
                _grip = null;
                Invalidate();
                return default;

            case PInvoke.WM_DESTROY:
                ReleaseKeys();
                StopLooking();
                return default;

            case PInvoke.WM_NCDESTROY:
                _surface?.Dispose();
                _surface = null;
                break;
        }
        return Default(msg, wParam, lParam);
    }

    private int ButtonAt(PointI p) => Array.FindIndex(_cells, c => c.Contains(p));

    private void OnMouseMove(PointI p)
    {
        if (_grip is { } grip)
        {
            // From the pointer itself: the coordinates of the message are those of a window that moves along.
            PInvoke.GetCursorPos(out var at);
            Bounds = new RectI(at.X - grip.X, at.Y - grip.Y, Bounds.Width, Bounds.Height);
            PInvoke.SetWindowPos(Handle, default, Bounds.X, Bounds.Y, 0, 0,
                SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
            return;
        }
        SetHover(ButtonAt(p));
        var leave = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = Handle };
        PInvoke.TrackMouseEvent(&leave);
    }

    private void SetHover(int button)
    {
        if (_hover == button) return;
        _hover = button;
        Invalidate();
    }

    // ---- Drawing ----

    private void Paint()
    {
        if (_surface is not { } surface) return;
        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
            dpiX = 96,
            dpiY = 96,
        };
        ID2D1DCRenderTarget* target;
        Graphics.D2D->CreateDCRenderTarget(&props, &target);
        ID2D1SolidColorBrush* brush = null;
        try
        {
            var area = new RECT { right = surface.Width, bottom = surface.Height };
            target->BindDC(surface.DC, &area);
            target->BeginDraw();
            target->CreateSolidColorBrush(Graphics.Color(0, 0), null, &brush);
            Draw(target, brush);
            var hr = target->EndDraw();
            if (hr.Failed) Log.Warn($"The scrolling capture's panel could not be drawn 0x{hr.Value:X8}");
        }
        finally
        {
            if (brush is not null) brush->Release();
            target->Release();
        }
        PInvoke.GdiFlush();
        DrawPreview(surface);
    }

    private void Draw(ID2D1DCRenderTarget* target, ID2D1SolidColorBrush* brush)
    {
        void Fill(D2D_RECT_F r, float radius, Ink ink)
        {
            brush->SetColor(ink.D2D);
            var rounded = new D2D1_ROUNDED_RECT { rect = r, radiusX = radius, radiusY = radius };
            target->FillRoundedRectangle(&rounded, (ID2D1Brush*)brush);
        }

        // Centred in r both ways, wrapping when it is too long for one line.
        void Label(string text, string font, float size, bool strong, RectI r, Ink ink)
        {
            IDWriteTextFormat* format;
            Graphics.DWrite->CreateTextFormat(font, null, strong ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, size, "zh-CN", &format);
            IDWriteTextLayout* layout = null;
            try
            {
                format->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER);
                format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
                Graphics.DWrite->CreateTextLayout(text, (uint)text.Length, format, r.Width, r.Height, &layout);
                brush->SetColor(ink.D2D);
                target->DrawTextLayout(new D2D_POINT_2F { x = r.Left, y = r.Top }, layout, (ID2D1Brush*)brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            }
            finally
            {
                if (layout is not null) layout->Release();
                format->Release();
            }
        }

        var whole = Graphics.Rect(0, 0, Bounds.Width, Bounds.Height);
        Fill(whole, 0, Theme.Surface with { Alpha = 1f });
        // Windows 10 leaves the panel without an edge; where the corners are rounded the system draws one.
        if (Theme.HighContrast || Environment.OSVersion.Version.Build < 22000)
        {
            brush->SetColor(Theme.SurfaceStroke.D2D);
            var edge = Graphics.Rect(0.5f, 0.5f, Bounds.Width - 0.5f, Bounds.Height - 0.5f);
            target->DrawRectangle(&edge, (ID2D1Brush*)brush, 1f, null);
        }
        Fill(Graphics.Rect(_preview.Left, _preview.Top, _preview.Right, _preview.Bottom), 0, Theme.HoverFill);

        int y = _preview.Bottom + Px(GapDip);
        var size = new RectI(_preview.Left, y, _preview.Width, Px(SizeRowDip));
        Label($"{_capture.Width} × {_capture.Height}", Theme.UiFont, Theme.CaptionDip * _scale, true, size, Theme.Text);
        var (status, alert) = _capture.Status;
        Label(status, Theme.CjkFont, Theme.CaptionDip * _scale, alert, new RectI(_preview.Left, size.Bottom, _preview.Width, Px(StatusRowDip)),
            alert ? new Ink(ScrollFrame.AlertRgb(onSurface: true)) : Theme.TextSecondary);

        for (int i = 0; i < _cells.Length; i++)
        {
            var button = Buttons[i];
            var cell = _cells[i];
            float inset = Theme.CellInsetDip * _scale;
            var pill = Graphics.Rect(cell.Left + inset, cell.Top, cell.Right - inset, cell.Bottom);
            float corner = Theme.ControlRadiusDip * _scale;
            // The button that ends the capture the usual way stands out; so does a running auto-scroll.
            bool filled = button == ScrollButton.Copy || (button == ScrollButton.Auto && _capture.AutoRunning);
            bool hover = i == _hover, pressed = i == _pressed;
            if (filled) Fill(pill, corner, pressed ? Theme.AccentFill.WithAlpha(0.8f) : hover ? Theme.AccentFill.WithAlpha(0.9f) : Theme.AccentFill);
            else if (hover) Fill(pill, corner, pressed ? Theme.PressedFill : Theme.HoverFill);
            string glyph = button switch
            {
                ScrollButton.Auto => _capture.AutoRunning ? GlyphStop : GlyphDown,
                ScrollButton.Cancel => GlyphClose,
                ScrollButton.Pin => GlyphPin,
                ScrollButton.Save => GlyphSave,
                _ => GlyphCopy,
            };
            Label(glyph, Theme.IconFont, Theme.IconDip * _scale, false, cell, filled ? Theme.OnAccent : Theme.Text);
        }
    }

    // The end of the picture goes straight into the bitmap: it is made of pixels already.
    private void DrawPreview(Frame surface)
    {
        int rows = _capture.DrawPreview(_previewPixels, _preview.Width, _preview.Height);
        // A region narrower than the preview is shown at its own size, in the middle.
        int columns = Math.Min(_preview.Width, _capture.Width), left = _preview.Left + (_preview.Width - columns) / 2;
        for (int y = 0; y < rows; y++)
            _previewPixels.AsSpan(y * _preview.Width, columns)
                .CopyTo(new Span<uint>((uint*)surface.Pixels + (long)(_preview.Top + y) * surface.Width + left, columns));
    }
}

/// <summary>
/// The line round the region of a scrolling capture: outside the region, so that it is never in
/// the picture, and out of the mouse's way. It changes its colour when the views do not fit.
/// </summary>
internal sealed unsafe class ScrollFrame : Win32Window
{
    private const string ClassName = "ScreenShotX.ScrollFrame";
    private const float LineDip = 3f;

    private readonly int _line;
    private readonly RectI _bounds;

    public ScrollFrame(RectI region, float scale)
    {
        _line = Math.Max(2, OverlayStyle.Px(LineDip, scale));
        _bounds = new RectI(region.X - _line, region.Y - _line, region.Width + _line * 2, region.Height + _line * 2);
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE |
            WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED, _bounds);
        PInvoke.SetLayeredWindowAttributes(Handle, default, 255, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        // Only the line is a window at all; what is inside it stays the program's.
        var ring = PInvoke.CreateRectRgn(0, 0, _bounds.Width, _bounds.Height);
        var hole = PInvoke.CreateRectRgn(_line, _line, _bounds.Width - _line, _bounds.Height - _line);
        PInvoke.CombineRgn(ring, ring, hole, RGN_COMBINE_MODE.RGN_DIFF);
        PInvoke.DeleteObject(hole);
        // The system owns the shape from here on.
        if (PInvoke.SetWindowRgn(Handle, ring, false) == 0) PInvoke.DeleteObject(ring);
        PInvoke.SetWindowPos(Handle, HWND.HWND_TOPMOST, _bounds.X, _bounds.Y, _bounds.Width, _bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    /// <summary>True while the views do not fit together.</summary>
    public bool Alert
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            Invalidate();
        }
    }

    public void Invalidate() => PInvoke.InvalidateRect(Handle, (RECT*)null, false);

    /// <summary>The colour that says "this does not fit": amber, dark enough to read on a light surface when it is text.</summary>
    public static uint AlertRgb(bool onSurface = false) => onSurface && !Theme.Dark ? 0x9D5D00u : 0xF7A30Bu;

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_PAINT:
                var dc = PInvoke.BeginPaint(Handle, out var ps);
                // A light line outside the coloured one keeps it visible on any background.
                Fill(dc, new RectI(0, 0, _bounds.Width, _bounds.Height), 0xFFFFFF);
                Fill(dc, new RectI(1, 1, _bounds.Width - 2, _bounds.Height - 2), Alert ? AlertRgb() : Theme.Accent);
                PInvoke.EndPaint(Handle, in ps);
                return default;

            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;
        }
        return Default(msg, wParam, lParam);
    }

    private static void Fill(HDC dc, RectI r, uint rgb)
    {
        var brush = PInvoke.CreateSolidBrush(new COLORREF(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF)));
        var rect = new RECT { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom };
        PInvoke.FillRect(dc, &rect, brush);
        PInvoke.DeleteObject(brush);
    }
}
