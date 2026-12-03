using ScreenShotX.App.Capture;

namespace ScreenShotX.App.Pin;

// How a pin gets onto the screen. An opaque picture with the thin frame is painted with GDI
// and the window's opacity is one value for the whole window. A picture with transparency, and
// any pin with a shadow, is handed to the system as a premultiplied bitmap
// (UpdateLayeredWindow), so what is behind shows through the shadow and the empty parts and,
// in "transparent" mode, the mouse goes through the empty parts (spec 03 §3.3).
internal sealed unsafe partial class PinWindow
{
    private const float CheckerDip = 8f;
    private const double FlashOpacity = 0.35;
    private const byte AcSrcOver = 0, AcSrcAlpha = 1;
    // The shadow's strength next to the picture, of 255: dark around a pin at rest, and in the
    // frame's colour, stronger, around the active pin and the selected ones.
    private const int ShadowAlpha = 96, GlowAlpha = 220;

    private bool _alpha;
    // Which of the two ways the window is using now. A layered window cannot change from one
    // to the other without having its layered style taken away and given back.
    private bool _perPixel;
    private PinBackground _background = PinBackground.PseudoTransparent;
    private Frame? _surface;
    // The picture part of the surface, kept while only the frame or the opacity changes.
    private byte[]? _rendered;
    private (byte[] Pixels, RectI Area, int Width, int Height, bool Smooth, PinBackground Mode) _renderedFrom;
    private bool _flashing;

    /// <summary>True if the picture has an alpha channel that is in use.</summary>
    public bool HasAlpha => _alpha;

    /// <summary>How the transparent parts are shown. Only matters for a pin with transparency.</summary>
    public PinBackground Background => _background;

    public void SetBackground(PinBackground mode)
    {
        if (_background == mode) return;
        _background = mode;
        Refresh();
        PinStore.SaveManifest();
    }

    /// <summary>Makes the pin fade for a moment, to show which one is meant (spec 03 §3.5).</summary>
    public void Flash()
    {
        _flashing = true;
        Refresh(content: false);
        PInvoke.SetTimer(Handle, FlashTimer, FlashMilliseconds, null);
    }

    private uint FrameRgb => IsSelected ? SelectedFrameRgb : _active ? ActiveFrameRgb : InactiveFrameRgb;

    private byte WindowAlpha => (byte)Math.Round(_opacity * (_flashing ? FlashOpacity : 1) * 255);

    /// <summary>Brings the window up to date. Without content only the opacity is applied again.</summary>
    private void Refresh(bool content = true)
    {
        if (Handle.IsNull) return;
        if ((_alpha || _shadow) != _perPixel)
        {
            var style = PInvoke.GetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            PInvoke.SetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style & ~(int)WINDOW_EX_STYLE.WS_EX_LAYERED);
            PInvoke.SetWindowLong(Handle, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, style | (int)WINDOW_EX_STYLE.WS_EX_LAYERED);
            _perPixel = _alpha || _shadow;
            content = true;
        }

        if (_perPixel)
        {
            Present(content);
        }
        else
        {
            _rendered = null;
            _surface?.Dispose();
            _surface = null;
            PInvoke.SetLayeredWindowAttributes(Handle, default, WindowAlpha, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
            if (content) PInvoke.InvalidateRect(Handle, (RECT*)null, false);
        }
    }

    // The part of the original image that is visible: all of it, or the thumbnail's window onto it.
    private RectI SourceArea(int viewWidth, int viewHeight)
    {
        if (!_thumbnail) return new RectI(0, 0, _width, _height);
        int sx = Math.Clamp((int)Math.Round(_thumbOffset.X / _zoom), 0, _width - 1);
        int sy = Math.Clamp((int)Math.Round(_thumbOffset.Y / _zoom), 0, _height - 1);
        return new RectI(sx, sy,
            Math.Clamp((int)Math.Round(viewWidth / _zoom), 1, _width - sx),
            Math.Clamp((int)Math.Round(viewHeight / _zoom), 1, _height - sy));
    }

    // ---- A picture with transparency, or with a shadow ----

    private void Present(bool redraw)
    {
        var bounds = WindowBounds;
        int f = _frame, w = bounds.Width - f * 2, h = bounds.Height - f * 2;
        if (w <= 0 || h <= 0) return;

        if (_surface is null || _surface.Width != bounds.Width || _surface.Height != bounds.Height)
        {
            _surface?.Dispose();
            _surface = Frame.Create(new RectI(0, 0, bounds.Width, bounds.Height));
            redraw = true;
        }
        if (redraw)
        {
            var from = (_pixels, SourceArea(w, h), w, h, _smoothScaling, _background);
            if (!_alpha) _rendered = null;
            else if (_rendered is null || !ReferenceEquals(from._pixels, _renderedFrom.Pixels) || from != _renderedFrom)
            {
                _rendered = AlphaImage.Render(_pixels, _width, _height, from.Item2, w, h, _smoothScaling, _background,
                    Math.Max(2, (int)MathF.Round(CheckerDip * _scale)));
                _renderedFrom = from;
            }

            // The frame shows which pin is active or selected. Around a picture that is meant to
            // look cut out it would only be a box, so there it appears just for those two cases.
            bool cutOut = _background is PinBackground.Transparent or PinBackground.PseudoTransparent;
            bool showFrame = !cutOut || _active || IsSelected;
            uint rgb = FrameRgb;
            uint frame = showFrame
                ? 0xFF000000 | rgb
                : _background == PinBackground.PseudoTransparent ? 0x01000000u : 0u;

            uint* target = (uint*)_surface.Pixels;
            int stride = bounds.Width;
            if (_shadow) DrawShadow(target, bounds.Width, bounds.Height, f, showFrame, _active || IsSelected, rgb);
            else new Span<uint>(target, bounds.Width * bounds.Height).Fill(frame);
            if (_rendered is not null)
            {
                fixed (byte* source = _rendered)
                {
                    for (int y = 0; y < h; y++)
                        Buffer.MemoryCopy(source + (long)y * w * 4, target + (long)(y + f) * stride + f, w * 4L, w * 4L);
                }
            }
            else
            {
                // An opaque picture is scaled by GDI, exactly as it is without a shadow; GDI
                // leaves the alpha bytes undefined, so they are set afterwards.
                var area = from.Item2;
                PInvoke.SetStretchBltMode(_surface.DC, _smoothScaling ? STRETCH_BLT_MODE.HALFTONE : STRETCH_BLT_MODE.COLORONCOLOR);
                PInvoke.SetBrushOrgEx(_surface.DC, 0, 0, null);
                PInvoke.StretchBlt(_surface.DC, f, f, w, h, _image.DC, area.X, area.Y, area.Width, area.Height, ROP_CODE.SRCCOPY);
                PInvoke.GdiFlush();
                for (int y = 0; y < h; y++)
                {
                    uint* row = target + (long)(y + f) * stride + f;
                    for (int x = 0; x < w; x++) row[x] |= 0xFF000000;
                }
            }
        }

        var blend = new BLENDFUNCTION { BlendOp = AcSrcOver, SourceConstantAlpha = WindowAlpha, AlphaFormat = AcSrcAlpha };
        var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
        var origin = new System.Drawing.Point(0, 0);
        if (!PInvoke.UpdateLayeredWindow(Handle, default, null, &size, _surface.DC, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA))
            Log.Warn($"A pin with transparency could not be drawn, error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}");
    }

    // The shadow: strongest at the picture's edge and gone at the window's, round at the corners.
    // Nothing is drawn around a cut-out picture at rest, as with the frame.
    private static void DrawShadow(uint* target, int width, int height, int margin, bool show, bool glow, uint rgb)
    {
        new Span<uint>(target, width * height).Clear();
        if (!show) return;
        // One value per squared distance from the picture, premultiplied.
        var ramp = new uint[margin * margin + 1];
        int strength = glow ? GlowAlpha : ShadowAlpha;
        uint r = glow ? (rgb >> 16) & 0xFF : 0, g = glow ? (rgb >> 8) & 0xFF : 0, b = glow ? rgb & 0xFF : 0;
        for (int i = 1; i < ramp.Length; i++)
        {
            double t = 1 - (Math.Sqrt(i) - 1) / margin;
            uint a = (uint)Math.Round(strength * t * t);
            ramp[i] = (a << 24) | ((r * a / 255) << 16) | ((g * a / 255) << 8) | (b * a / 255);
        }
        for (int y = 0; y < height; y++)
        {
            int dy = y < margin ? margin - y : y >= height - margin ? y - (height - margin) + 1 : 0;
            uint* row = target + (long)y * width;
            for (int x = 0; x < width; x++)
            {
                int dx = x < margin ? margin - x : x >= width - margin ? x - (width - margin) + 1 : 0;
                if (dx == 0 && dy == 0)
                {
                    // The picture's own rows: only the two side strips are shadow.
                    x = width - margin - 1;
                    continue;
                }
                int d = dx * dx + dy * dy;
                if (d < ramp.Length) row[x] = ramp[d];
            }
        }
    }

    // ---- An opaque picture ----

    private void Paint()
    {
        var dc = PInvoke.BeginPaint(Handle, out var ps);
        try
        {
            // A picture with transparency is not painted here; the system has its bitmap.
            if (_perPixel) return;

            var bounds = WindowBounds;
            int f = _frame, w = bounds.Width - f * 2, h = bounds.Height - f * 2;

            uint rgb = FrameRgb;
            // COLORREF byte order is 0x00BBGGRR.
            var color = new COLORREF(((rgb & 0xFF) << 16) | (rgb & 0xFF00) | ((rgb >> 16) & 0xFF));
            var brush = PInvoke.CreateSolidBrush(color);
            Fill(dc, brush, 0, 0, w + f * 2, f);
            Fill(dc, brush, 0, h + f, w + f * 2, f);
            Fill(dc, brush, 0, f, f, h);
            Fill(dc, brush, w + f, f, f, h);
            PInvoke.DeleteObject(brush);

            if (!_thumbnail && w == _width && h == _height)
            {
                PInvoke.BitBlt(dc, f, f, w, h, _image.DC, 0, 0, ROP_CODE.SRCCOPY);
                return;
            }

            var source = SourceArea(w, h);
            // Without smoothing each pixel becomes a block, which keeps enlarged text sharp.
            PInvoke.SetStretchBltMode(dc, _smoothScaling ? STRETCH_BLT_MODE.HALFTONE : STRETCH_BLT_MODE.COLORONCOLOR);
            PInvoke.SetBrushOrgEx(dc, 0, 0, null);
            PInvoke.StretchBlt(dc, f, f, w, h, _image.DC, source.X, source.Y, source.Width, source.Height, ROP_CODE.SRCCOPY);
        }
        finally
        {
            PInvoke.EndPaint(Handle, in ps);
        }
    }

    private static void Fill(HDC dc, HBRUSH brush, int x, int y, int w, int h)
    {
        var r = new RECT { left = x, top = y, right = x + w, bottom = y + h };
        PInvoke.FillRect(dc, &r, brush);
    }
}
