using System.Runtime.InteropServices;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

/// <summary>
/// The capture window covering one monitor: shows the frozen frame, the dim mask, the selection
/// border and handles, the size label and the magnifier.
/// The window and its render target are created while idle and kept hidden, so pressing the
/// hotkey only has to upload the frame and show it.
/// Inside the window one unit is one physical pixel; Direct2D's own DPI scaling is not used.
/// </summary>
internal sealed unsafe partial class OverlayWindow : Win32Window
{
    private const string ClassName = "ScreenShotX.Overlay";

    private readonly CaptureSession _session;
    private readonly Dictionary<(string Font, float Size), nint> _formats = new();
    private ID2D1HwndRenderTarget* _target;
    private ID2D1Bitmap* _bitmap;
    private ID2D1SolidColorBrush* _brush;

    public OverlayWindow(CaptureSession session, MonitorInfo monitor)
    {
        _session = session;
        Monitor = monitor;
        // WS_CLIPCHILDREN keeps our drawing from painting over the text edit box.
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CLIPCHILDREN,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, monitor.Bounds, doubleClicks: true);
        // Letters are commands here (T, B, C, W A S D...). The text edit box is a window of its
        // own and keeps its input method.
        DisableInputMethod();
        // The look is read now, while idle, so that the first capture does not wait for it.
        Theme.EnsureLoaded();
        CreateTarget();
    }

    public MonitorInfo Monitor { get; }

    private RectI Bounds => Monitor.Bounds;

    /// <summary>Uploads this monitor's part of the frozen frame, shows the window and draws the first frame at once.</summary>
    public void Show(Frame frame)
    {
        // Whatever was made from an earlier frame (F5 shows a new one in place) is out of date.
        ReleaseAnnotationResources();
        UploadBitmap(frame);
        PInvoke.SetWindowPos(Handle, HWND.HWND_TOPMOST, Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height,
            SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        Render();
        PInvoke.ValidateRect(Handle, (RECT*)null);
    }

    /// <summary>The frozen frame changed under us: take its pixels again.</summary>
    public void Refresh(Frame frame)
    {
        UploadBitmap(frame);
        // The mosaic and the blurred copies were made from the old pixels.
        ReleaseAnnotationResources();
        ReleaseBackdrop(ref _toolbarBackdrop);
        ReleaseBackdrop(ref _tipsBackdrop);
        Invalidate();
    }

    public void Hide()
    {
        EndTextInput();
        StopMotionTimer();
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_HIDE);
        ReleaseBitmap();
        // The blurred copies under the toolbar and the hints were made from this frame.
        ReleaseBackdrop(ref _toolbarBackdrop);
        ReleaseBackdrop(ref _tipsBackdrop);
        _toolbarSince = _tooltipSince = 0;
        // The mosaic source belongs to this capture's frame.
        ReleaseAnnotationResources();
    }

    public void Invalidate() => PInvoke.InvalidateRect(Handle, (RECT*)null, false);

    public void Dispose()
    {
        EndTextInput();
        StopMotionTimer();
        ReleaseTarget();
        Destroy();
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_PAINT:
                try
                {
                    Render();
                }
                finally
                {
                    PInvoke.ValidateRect(Handle, (RECT*)null);
                }
                return default;

            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;

            case PInvoke.WM_LBUTTONDOWN:
                _session.OnLeftDown(this, ToScreen(lParam));
                return default;

            case PInvoke.WM_LBUTTONDBLCLK:
                _session.OnLeftDoubleClick(ToScreen(lParam));
                return default;

            case PInvoke.WM_MOUSEMOVE:
                _session.OnMouseMove(ToScreen(lParam));
                return default;

            case PInvoke.WM_LBUTTONUP:
                _session.OnLeftUp(ToScreen(lParam));
                return default;

            case PInvoke.WM_MBUTTONUP:
                _session.OnMiddleClick(ToScreen(lParam));
                return default;

            case PInvoke.WM_CAPTURECHANGED:
                _session.OnCaptureLost();
                return default;

            case PInvoke.WM_RBUTTONUP:
                _session.OnRightClick();
                return default;

            case PInvoke.WM_SETCURSOR:
                if ((lParam.Value & 0xFFFF) == PInvoke.HTCLIENT)
                {
                    PInvoke.GetCursorPos(out var pt);
                    PInvoke.SetCursor(_session.CursorAt(new PointI(pt.X, pt.Y)));
                    return (LRESULT)1;
                }
                break;

            case PInvoke.WM_KEYDOWN:
                // Bit 30 is set when the key was already down, i.e. this is an auto-repeat.
                _session.OnKeyDown((VIRTUAL_KEY)(ushort)wParam.Value, ScanCode(wParam, lParam), (lParam.Value & (1 << 30)) != 0);
                return default;

            case PInvoke.WM_SYSKEYDOWN:
            case PInvoke.WM_SYSKEYUP:
            case PInvoke.WM_KEYUP:
                // Alt on its own would otherwise put the window into menu mode.
                if ((VIRTUAL_KEY)(ushort)wParam.Value == VIRTUAL_KEY.VK_MENU)
                {
                    _session.OnAltKey(msg == PInvoke.WM_SYSKEYDOWN);
                    return default;
                }
                // Another key while Alt is down: Alt was not pressed on its own.
                // Alt+C is used; answering it keeps the system from beeping at an unknown menu key.
                if (msg == PInvoke.WM_SYSKEYDOWN && _session.OnAltCombination(ScanCode(wParam, lParam))) return default;
                if (msg == PInvoke.WM_KEYUP) _session.OnKeyUp((VIRTUAL_KEY)(ushort)wParam.Value);
                break;

            case PInvoke.WM_TIMER:
                if (wParam.Value == MotionTimer) OnMotionTimer();
                else _session.OnTimer(this, wParam.Value);
                return default;

            case PInvoke.WM_SYSCHAR:
                // The character that follows a key used with Alt; nothing here has a menu.
                return default;

            case CaptureSession.OcrResultMessage:
                _session.OnOcrResult();
                return default;

            case CaptureSession.ElementResultMessage:
                _session.OnElementResult((int)wParam.Value);
                return default;

            case PInvoke.WM_ACTIVATEAPP:
                if (wParam.Value == 0) _session.OnAppDeactivated();
                break;

            case PInvoke.WM_MOUSEWHEEL:
                _session.OnWheel(WheelDelta(wParam) / (double)PInvoke.WHEEL_DELTA);
                return default;

            case PInvoke.WM_CTLCOLOREDIT:
                return OnEditColor(wParam);

            case EndTextInputMessage:
                // wParam 1 is Esc, which gives up the name of a preset but keeps a text annotation.
                if (wParam.Value == 1) _session.CancelTextInput();
                else _session.CommitText();
                return default;

            case PInvoke.WM_CLOSE:
                // A multi-line edit control asks its parent to close when Esc is pressed in it.
                // While typing, Esc only ends the text input (spec 01 §1.12).
                if (HasTextInput) _session.CommitText();
                else _session.Cancel("window closed");
                return default;
        }
        return Default(msg, wParam, lParam);
    }

    private PointI ToScreen(LPARAM lParam) => new(Bounds.Left + LoInt16(lParam), Bounds.Top + HiInt16(lParam));

    // ---- Drawing ----

    private void Render()
    {
        if (_session.Frame is not { } frame || _session.Model is not { } model) return;
        if (_target is null) CreateTarget();
        if (_bitmap is null) UploadBitmap(frame);

        var rt = _target;
        float w = Bounds.Width, h = Bounds.Height;

        rt->BeginDraw();
        rt->DrawBitmap(_bitmap, null, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR, null);

        var brush = (ID2D1Brush*)_brush;
        _brush->SetColor(Graphics.Color(0x000000, OverlayStyle.DimAlpha));

        // The tentative selection (a detected window) is presented exactly like a real one.
        if (model.Shown is not { } sel)
        {
            rt->FillRectangle(Graphics.Rect(0, 0, w, h), brush);
            _session.SizeLabel = null;
            _toolbarSince = 0;
        }
        else
        {
            // The selection in this window's coordinates; it may lie partly or wholly on another monitor.
            float l = sel.Left - Bounds.Left, t = sel.Top - Bounds.Top;
            float r = sel.Right - Bounds.Left, b = sel.Bottom - Bounds.Top;
            float cl = Math.Clamp(l, 0, w), cr = Math.Clamp(r, 0, w);
            float ct = Math.Clamp(t, 0, h), cb = Math.Clamp(b, 0, h);

            // Four dim rectangles around the selection.
            if (ct > 0) rt->FillRectangle(Graphics.Rect(0, 0, w, ct), brush);
            if (cb < h) rt->FillRectangle(Graphics.Rect(0, cb, w, h), brush);
            if (cl > 0 && cb > ct) rt->FillRectangle(Graphics.Rect(0, ct, cl, cb), brush);
            if (cr < w && cb > ct) rt->FillRectangle(Graphics.Rect(cr, ct, w, cb), brush);

            if (model.Selection is not null) DrawAnnotations(frame, sel);

            // The whiteboard is all drawing surface: no frame around it and no size (spec 01 §1.9).
            if (!_session.IsWhiteboard)
            {
                float scale = Monitor.Scale;
                // The width is a setting (spec 05 §5.1), in logical units.
                float border = OverlayStyle.Px(AppSettings.Current.SelectionBorderWidth, scale);

                // The border sits outside the selection so it never hides selected pixels.
                _brush->SetColor(Graphics.Color(Theme.Accent));
                rt->DrawRectangle(Graphics.Rect(l - border / 2, t - border / 2, r + border / 2, b + border / 2), brush, border, null);

                // Everything after this is chrome: rounded, so drawn antialiased. Rectangles on
                // whole pixels stay crisp that way too.
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
                float threshold = OverlayStyle.HandleHideThresholdDip * scale;
                if (AppSettings.Current.ShowAnchors && sel.Width >= threshold && sel.Height >= threshold)
                    DrawHandles(l, t, r, b, border, scale);

                DrawSizeLabel(sel);
            }
            rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
            DrawToolbar(sel);
        }

        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        DrawCrossLines();
        DrawKeyTips();
        if (_session.MagnifierVisible) DrawMagnifier(frame);
        DrawMessage();
        DrawTooltip();
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);

        var hr = rt->EndDraw();
        // Flush deferred text cache eviction only after EndDraw() has finished using every layout.
        if (_evictTexts)
        {
            _evictTexts = false;
            ReleaseTexts();
        }
        if (hr == HRESULT.D2DERR_RECREATE_TARGET)
        {
            // The graphics device was lost: rebuild the target; the next paint re-uploads the frame.
            ReleaseTarget();
            CreateTarget();
            Invalidate();
        }
        else if (hr.Failed)
        {
            Log.Warn($"Capture window draw failed 0x{hr.Value:X8}");
        }
    }

    /// <summary>Round handles: white, with a ring in the accent colour and a faint dark halo so they read on any picture.</summary>
    private void DrawHandles(float l, float t, float r, float b, float border, float scale)
    {
        float radius = OverlayStyle.Px(OverlayStyle.HandleDip, scale) / 2f + scale;
        float ring = OverlayStyle.HandleRingDip * scale;
        // Handles are centred on the middle line of the border.
        float half = border / 2;
        l -= half; t -= half; r += half; b += half;
        float mx = (l + r) / 2, my = (t + b) / 2;

        ReadOnlySpan<float> xs = [l, mx, r, l, r, l, mx, r];
        ReadOnlySpan<float> ys = [t, t, t, my, my, b, b, b];
        var accent = new Ink(Theme.Accent);
        for (int i = 0; i < xs.Length; i++)
        {
            Disc(xs[i], ys[i], radius + scale, new Ink(0x000000, Theme.HighContrast ? 0 : 0.22f));
            Disc(xs[i], ys[i], radius, accent);
            Disc(xs[i], ys[i], radius - ring, new Ink(OverlayStyle.HandleOutlineRgb));
        }
    }

    // The size label's text is laid out again only when the size changes.
    private IDWriteTextLayout* _sizeText;
    private (int W, int H, float Size) _sizeTextOf;

    /// <summary>The size of the selection in a small rounded card: the numbers, then "px" in the secondary colour.</summary>
    private void DrawSizeLabel(RectI sel)
    {
        // Font size and position depend on the monitor holding the selection's top-left corner,
        // so that every window draws the same label when the selection spans monitors.
        var home = _session.MonitorAt(new PointI(sel.Left, sel.Top));
        float scale = home.Scale;
        float fontSize = OverlayStyle.LabelFontDip * scale;
        if (_sizeText is null || _sizeTextOf != (sel.Width, sel.Height, fontSize))
        {
            if (_sizeText is not null) _sizeText->Release();
            char* text = stackalloc char[32];
            var span = new Span<char>(text, 32);
            sel.Width.TryFormat(span, out int n);
            " × ".AsSpan().CopyTo(span[n..]);
            n += 3;
            sel.Height.TryFormat(span[n..], out int m);
            _sizeText = NewLayout(text, n + m, Theme.UiFont, fontSize, true);
            _sizeTextOf = (sel.Width, sel.Height, fontSize);
        }
        var layout = _sizeText;
        layout->GetMetrics(out var metrics);
        float numbersW = MathF.Ceiling(metrics.width), textH = MathF.Ceiling(metrics.height);
        var unit = Text("px", Theme.UiFont, fontSize, false, out float unitW, out _);
        float unitGap = OverlayStyle.Px(4f, scale);
        float textW = numbersW + unitGap + unitW;

        float padX = OverlayStyle.Px(OverlayStyle.LabelPadXDip, scale);
        float padY = OverlayStyle.Px(OverlayStyle.LabelPadYDip, scale);
        float gap = OverlayStyle.Px(OverlayStyle.LabelGapDip, scale);
        float boxW = textW + padX * 2, boxH = textH + padY * 2;

        // Above the top-left corner by default; below the bottom-left corner when there is no
        // room above; inside the selection when there is no room below either.
        float x = sel.Left;
        float y = sel.Top - gap - boxH;
        if (y < home.Bounds.Top) y = sel.Bottom + gap;
        if (y + boxH > home.Bounds.Bottom) y = sel.Top + gap;
        x = Math.Clamp(x, home.Bounds.Left, Math.Max(home.Bounds.Left, home.Bounds.Right - boxW));
        // Every window works out the same place; the key hints keep clear of it and a click on it opens the presets.
        _session.SizeLabel = new RectI((int)x, (int)y, (int)boxW, (int)boxH);

        x -= Bounds.Left;
        y -= Bounds.Top;

        var box = Graphics.Rect(x, y, x + boxW, y + boxH);
        Elevate(box, Theme.ControlRadiusDip * scale, scale, 0.6f);
        Fill(box, Theme.ControlRadiusDip * scale, Theme.Surface);
        Stroke(box, Theme.ControlRadiusDip * scale, Theme.SurfaceStroke, OverlayStyle.Px(Theme.HairlineDip, scale));
        DrawLayout(layout, x + padX, y + padY, Theme.Text);
        DrawLayout(unit, x + padX + numbersW + unitGap, y + padY, Theme.TextSecondary);
    }

    /// <summary>The magnifier (spec 01 §1.6, §1.13). Drawn only by the window of the monitor the pointer is on.</summary>
    private void DrawMagnifier(Frame frame)
    {
        var cursor = _session.Cursor;
        if (!Bounds.Contains(cursor)) return;

        float scale = Monitor.Scale;
        int cell = OverlayStyle.Px(OverlayStyle.MagnifierCellDip, scale);
        int cols = OverlayStyle.MagnifierColumns, rows = OverlayStyle.MagnifierRows;
        int line = OverlayStyle.Px(1f, scale);
        float zoomW = cols * cell, zoomH = rows * cell;
        float boxW = zoomW + line * 2;
        float infoH = OverlayStyle.Px(OverlayStyle.MagnifierInfoHeightDip, scale);
        float boxH = zoomH + line * 2 + infoH;

        // Lower right of the pointer; flipped to the other side near the screen edges.
        float offX = OverlayStyle.Px(OverlayStyle.MagnifierOffsetXDip, scale);
        float offY = OverlayStyle.Px(OverlayStyle.MagnifierOffsetYDip, scale);
        float x = cursor.X - Bounds.Left + offX, y = cursor.Y - Bounds.Top + offY;
        if (x + boxW > Bounds.Width) x = cursor.X - Bounds.Left - offX - boxW;
        if (y + boxH > Bounds.Height) y = cursor.Y - Bounds.Top - offY - boxH;

        var brush = (ID2D1Brush*)_brush;
        var rt = _target;
        float radius = Theme.OverlayRadiusDip * scale;
        var card = Graphics.Rect(x, y, x + boxW, y + boxH);

        // A rounded card: everything inside is clipped to its corners.
        Elevate(card, radius, scale);
        PushLayer(1f, MagnifierMask(boxW, boxH, radius), x, y);
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);

        // Background of the zoomed view; what lies beyond the screen stays black.
        _brush->SetColor(Graphics.Color(0x000000));
        rt->FillRectangle(Graphics.Rect(x, y, x + boxW, y + zoomH + line * 2), brush);

        // Source pixels around the pointer, clipped to this monitor; the part outside stays black.
        int srcL = cursor.X - cols / 2, srcT = cursor.Y - rows / 2;
        var src = new RectI(srcL, srcT, cols, rows).Intersect(Bounds);
        if (!src.IsEmpty)
        {
            var dest = Graphics.Rect(
                x + line + (src.Left - srcL) * cell, y + line + (src.Top - srcT) * cell,
                x + line + (src.Right - srcL) * cell, y + line + (src.Bottom - srcT) * cell);
            var from = Graphics.Rect(src.Left - Bounds.Left, src.Top - Bounds.Top, src.Right - Bounds.Left, src.Bottom - Bounds.Top);
            rt->DrawBitmap(_bitmap, dest, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR, from);
        }

        // A cross one magnified pixel wide through the centre, and a box round the centre pixel:
        // dark outside, white inside, so it shows on any colour.
        float cx = x + line + (cols / 2) * cell, cy = y + line + (rows / 2) * cell;
        _brush->SetColor(Graphics.Color(Theme.Accent, OverlayStyle.MagnifierCrossAlpha));
        rt->FillRectangle(Graphics.Rect(x + line, cy, cx, cy + cell), brush);
        rt->FillRectangle(Graphics.Rect(cx + cell, cy, x + line + zoomW, cy + cell), brush);
        rt->FillRectangle(Graphics.Rect(cx, y + line, cx + cell, cy), brush);
        rt->FillRectangle(Graphics.Rect(cx, cy + cell, cx + cell, y + line + zoomH), brush);
        _brush->SetColor(Graphics.Color(0x000000));
        rt->DrawRectangle(Graphics.Rect(cx - line / 2f, cy - line / 2f, cx + cell + line / 2f, cy + cell + line / 2f), brush, line, null);
        _brush->SetColor(Graphics.Color(0xFFFFFF));
        rt->DrawRectangle(Graphics.Rect(cx + line / 2f, cy + line / 2f, cx + cell - line / 2f, cy + cell - line / 2f), brush, line, null);

        // The footer: the pointer position in the secondary colour, then a swatch and the colour value.
        float infoTop = y + zoomH + line * 2;
        _brush->SetColor((Theme.Surface with { Alpha = 1f }).D2D);
        rt->FillRectangle(Graphics.Rect(x, infoTop, x + boxW, infoTop + infoH), brush);
        _brush->SetColor(Theme.Divider.D2D);
        rt->FillRectangle(Graphics.Rect(x, infoTop, x + boxW, infoTop + line), brush);
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);

        float fontSize = OverlayStyle.MagnifierFontDip * scale;
        float rowH = infoH / 2;

        char* buffer = stackalloc char[48];
        int length = Coordinates(cursor, new Span<char>(buffer, 48));
        var position = NewLayout(buffer, length, Theme.MonoFont, fontSize, false);
        position->GetMetrics(out var pm);
        float posW = MathF.Ceiling(pm.width), posH = MathF.Ceiling(pm.height);
        DrawLayout(position, x + MathF.Round((boxW - posW) / 2), infoTop + MathF.Round((rowH - posH) / 2) + line, Theme.TextSecondary);
        position->Release();

        uint rgb = _session.ColorAt(cursor);
        var colour = ColourText(rgb, fontSize, out float colW, out float colH);
        float swatch = OverlayStyle.Px(12f, scale), gap = OverlayStyle.Px(6f, scale);
        float rowX = MathF.Round(x + (boxW - (swatch + gap + colW)) / 2);
        float rowY = MathF.Round(infoTop + rowH + (rowH - colH) / 2 - line);
        float swatchY = MathF.Round(infoTop + rowH + (rowH - swatch) / 2 - line);
        var chip = Graphics.Rect(rowX, swatchY, rowX + swatch, swatchY + swatch);
        Fill(chip, 2 * scale, new Ink(rgb));
        Stroke(chip, 2 * scale, Theme.ControlStroke with { Alpha = MathF.Max(0.25f, Theme.ControlStroke.Alpha) }, line);
        DrawLayout(colour, rowX + swatch + gap, rowY, Theme.Text);

        _target->PopLayer();
        Stroke(card, radius, Theme.SurfaceStroke, line);
    }

    // "(x, y)" written into buffer; returns its length.
    private static int Coordinates(PointI p, Span<char> buffer)
    {
        int n = 0;
        buffer[n++] = '(';
        p.X.TryFormat(buffer[n..], out int a);
        n += a;
        buffer[n++] = ',';
        buffer[n++] = ' ';
        p.Y.TryFormat(buffer[n..], out int b);
        n += b;
        buffer[n++] = ')';
        return n;
    }

    // The colour value of the magnifier, laid out again only when the colour or its format changes.
    private IDWriteTextLayout* _colourText;
    private (uint Rgb, int Step, float Size) _colourTextOf;

    private IDWriteTextLayout* ColourText(uint rgb, float size, out float width, out float height)
    {
        var of = (rgb, _session.ColorFormatStep, size);
        if (_colourText is null || _colourTextOf != of)
        {
            if (_colourText is not null) _colourText->Release();
            _colourText = NewLayout(_session.FormatColor(rgb), Theme.MonoFont, size, false);
            _colourTextOf = of;
        }
        _colourText->GetMetrics(out var metrics);
        width = MathF.Ceiling(metrics.width);
        height = MathF.Ceiling(metrics.height);
        return _colourText;
    }

    /// <summary>Lays out one line of text and reports its size; kept for the next frame, not to be released.</summary>
    private IDWriteTextLayout* Layout(string text, string font, float size, out float width, out float height) =>
        Text(text, font, size, false, out width, out height);

    // ---- Device resources ----

    private void CreateTarget()
    {
        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = OpaqueBgra,
            dpiX = 96,
            dpiY = 96,
        };
        var hwndProps = new D2D1_HWND_RENDER_TARGET_PROPERTIES
        {
            hwnd = Handle,
            pixelSize = new D2D_SIZE_U { width = (uint)Bounds.Width, height = (uint)Bounds.Height },
            // Do not wait for vertical sync: monitors are drawn one after another and must not wait on each other.
            presentOptions = D2D1_PRESENT_OPTIONS.D2D1_PRESENT_OPTIONS_IMMEDIATELY,
        };

        ID2D1HwndRenderTarget* target;
        Graphics.D2D->CreateHwndRenderTarget(in props, in hwndProps, &target);
        _target = target;
        // Rectangles are aligned to whole pixels; antialiasing is switched on only for round shapes.
        _target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        // Text sits on translucent panels, where sub-pixel antialiasing shows colour fringes.
        _target->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);

        ID2D1SolidColorBrush* brush;
        _target->CreateSolidColorBrush(Graphics.Color(0), null, &brush);
        _brush = brush;
    }

    private void UploadBitmap(Frame frame)
    {
        ReleaseBitmap();
        if (Bounds.Intersect(frame.Bounds) != Bounds)
            throw new InvalidOperationException("The frozen frame does not cover this monitor");

        var props = new D2D1_BITMAP_PROPERTIES { pixelFormat = OpaqueBgra, dpiX = 96, dpiY = 96 };
        var size = new D2D_SIZE_U { width = (uint)Bounds.Width, height = (uint)Bounds.Height };
        ID2D1Bitmap* bitmap;
        try
        {
            _target->CreateBitmap(size, frame.PixelsAt(Bounds), (uint)frame.Stride, in props, &bitmap);
        }
        catch (COMException ex) when (ex.HResult == HRESULT.D2DERR_RECREATE_TARGET)
        {
            ReleaseTarget();
            CreateTarget();
            _target->CreateBitmap(size, frame.PixelsAt(Bounds), (uint)frame.Stride, in props, &bitmap);
        }
        _bitmap = bitmap;
    }

    // Pixels grabbed from the screen have alpha 0; treat them as opaque.
    private static D2D1_PIXEL_FORMAT OpaqueBgra => new()
    {
        format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
        alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE,
    };

    private void ReleaseBitmap()
    {
        if (_bitmap is not null) _bitmap->Release();
        _bitmap = null;
    }

    private void ReleaseTarget()
    {
        ReleaseAnnotationResources();
        ReleaseBitmap();
        ReleaseChrome();
        if (_sizeText is not null) _sizeText->Release();
        _sizeText = null;
        if (_colourText is not null) _colourText->Release();
        _colourText = null;
        foreach (nint format in _formats.Values) ((IDWriteTextFormat*)format)->Release();
        _formats.Clear();
        if (_brush is not null) _brush->Release();
        _brush = null;
        if (_target is not null) _target->Release();
        _target = null;
    }
}
