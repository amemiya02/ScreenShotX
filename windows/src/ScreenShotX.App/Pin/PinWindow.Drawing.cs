using ScreenShotX.App.Capture;

namespace ScreenShotX.App.Pin;

// How a pin gets onto the screen: the picture and what is around it are drawn into a premultiplied
// bitmap and handed to the system (UpdateLayeredWindow) together with the window's place and
// size. The system keeps a copy, so ours is freed at once and nothing is painted again when
// another window moves away. What is behind shows through the shadow and the empty parts of a
// picture, and in "transparent" mode the mouse goes through the empty parts (spec 03 §3.3).
internal sealed unsafe partial class PinWindow
{
    private const float CheckerDip = 8f;
    private const double FlashOpacity = 0.35;
    private const byte AcSrcOver = 0, AcSrcAlpha = 1;
    // The shadow's strength next to the picture, of 255.
    private const int ShadowAlpha = 104;

    private bool _alpha;
    private PinBackground _background = PinBackground.PseudoTransparent;
    // Whether the system has a bitmap of the pin already.
    private bool _drawn;
    // Ours, kept only from one frame of an animation to the next.
    private Frame? _surface;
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
        PinStore.Save();
    }

    /// <summary>Makes the pin fade for a moment, to show which one is meant (spec 03 §3.5).</summary>
    public void Flash()
    {
        _flashing = true;
        ShowOpacity();
        PInvoke.SetTimer(Handle, FlashTimer, FlashMilliseconds, null);
    }

    /// <summary>The system's accent colour or mode changed: frames and rings are drawn again in the new colour.</summary>
    public static void ApplyTheme()
    {
        foreach (var pin in Open) pin.Refresh();
    }

    private uint FrameRgb => IsSelected ? SelectedFrameRgb : _active ? ActiveFrameRgb : InactiveFrameRgb;

    private byte WindowAlpha => (byte)Math.Round(_opacity * (_flashing ? FlashOpacity : 1) * 255);

    /// <summary>Draws the pin again where it is.</summary>
    private void Refresh()
    {
        if (_drawn) Draw(WindowBounds);
    }

    /// <summary>Applies the opacity to what the system has; nothing is drawn.</summary>
    private void ShowOpacity()
    {
        if (!_drawn) return;
        var blend = new BLENDFUNCTION { BlendOp = AcSrcOver, SourceConstantAlpha = WindowAlpha, AlphaFormat = AcSrcAlpha };
        PInvoke.UpdateLayeredWindow(Handle, default, null, null, default, null, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
    }

    // Moves, resizes and draws the window in one step. False, with the window as it was, when
    // there is no memory for a bitmap of this size.
    private bool Draw(RectI bounds)
    {
        var surface = _surface;
        _surface = null;
        try
        {
            if (surface is null || surface.Width != bounds.Width || surface.Height != bounds.Height)
            {
                surface?.Dispose();
                surface = null;
                surface = Frame.Create(new RectI(0, 0, bounds.Width, bounds.Height));
            }
            DrawInto(surface);

            var blend = new BLENDFUNCTION { BlendOp = AcSrcOver, SourceConstantAlpha = WindowAlpha, AlphaFormat = AcSrcAlpha };
            var place = new System.Drawing.Point(bounds.X, bounds.Y);
            var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
            var origin = new System.Drawing.Point(0, 0);
            if (PInvoke.UpdateLayeredWindow(Handle, default, &place, &size, surface.DC, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA)) return true;
            Log.Warn($"A pin of {bounds.Width}×{bounds.Height} could not be shown, error {System.Runtime.InteropServices.Marshal.GetLastPInvokeError()}");
            return false;
        }
        catch (InvalidOperationException ex)
        {
            Log.Error("There is no memory to draw a pin", ex);
            return false;
        }
        finally
        {
            if (_animation is null) surface?.Dispose();
            else _surface = surface;
        }
    }

    // The part of the original image that shows in a view of this size: all of it, or the thumbnail's window onto it.
    private RectI SourceArea(int viewWidth, int viewHeight)
    {
        if (!_thumbnail) return new RectI(0, 0, _width, _height);
        int sx = Math.Clamp((int)Math.Round(_thumbOffset.X / _zoom), 0, _width - 1);
        int sy = Math.Clamp((int)Math.Round(_thumbOffset.Y / _zoom), 0, _height - 1);
        return new RectI(sx, sy,
            Math.Clamp((int)Math.Round(viewWidth / _zoom), 1, _width - sx),
            Math.Clamp((int)Math.Round(viewHeight / _zoom), 1, _height - sy));
    }

    /// <summary>The whole window as premultiplied pixels: the picture, and the frame or shadow around it.</summary>
    internal void DrawInto(Frame surface)
    {
        int f = _frame, w = surface.Width - f * 2, h = surface.Height - f * 2;
        uint* target = (uint*)surface.Pixels;

        // Around an opaque picture the frame or the shadow always shows. Around a cut-out one, whose
        // background is transparent, it would only be a box: there it appears while the pin is
        // active or selected.
        bool chosen = _active || IsSelected;
        bool show = chosen || !_alpha || _background is not (PinBackground.Transparent or PinBackground.PseudoTransparent);
        if (_shadow) DrawShadow(target, surface.Width, surface.Height, f, show, chosen, FrameRgb, _line);
        else FillBorder(target, surface.Width, surface.Height, f, show ? 0xFF000000 | FrameRgb : _background == PinBackground.PseudoTransparent ? 0x01000000u : 0u);

        var area = SourceArea(w, h);
        if (_alpha)
        {
            AlphaImage.Render(_pixels, _width, _height, area, new Span<uint>(target + (long)f * surface.Width + f, surface.Width * (h - 1) + w), surface.Width,
                w, h, _smoothScaling, _background, Math.Max(2, (int)MathF.Round(CheckerDip * _scale)));
            return;
        }
        fixed (byte* pixels = _pixels)
        {
            uint* source = (uint*)pixels;
            if (w == area.Width && h == area.Height)
            {
                source += (long)area.Y * _width + area.X;
                for (int y = 0; y < h; y++) ImageOps.CopyOpaque(source + (long)y * _width, target + (long)(y + f) * surface.Width + f, w);
                return;
            }

            // Without smoothing each pixel becomes a block, which keeps enlarged text sharp.
            PInvoke.SetStretchBltMode(surface.DC, _smoothScaling ? STRETCH_BLT_MODE.HALFTONE : STRETCH_BLT_MODE.COLORONCOLOR);
            PInvoke.SetBrushOrgEx(surface.DC, 0, 0, null);
            // The bitmap given begins with the area's first row: which end of a top-down bitmap a row number counts from is a trap.
            var info = new BITMAPINFO { bmiHeader = { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = _width, biHeight = -area.Height, biPlanes = 1, biBitCount = 32 } };
            PInvoke.StretchDIBits(surface.DC, f, f, w, h, area.X, 0, area.Width, area.Height, source + (long)area.Y * _width, &info, DIB_USAGE.DIB_RGB_COLORS, ROP_CODE.SRCCOPY);
            PInvoke.GdiFlush();
            // GDI leaves the alpha bytes undefined.
            for (int y = 0; y < h; y++)
            {
                uint* row = target + (long)(y + f) * surface.Width + f;
                ImageOps.CopyOpaque(row, row, w);
            }
        }
    }

    private static void FillBorder(uint* target, int width, int height, int margin, uint value)
    {
        if (margin <= 0) return;
        int topRows = Math.Min(margin, height);
        new Span<uint>(target, topRows * width).Fill(value);
        int bottomStart = Math.Max(topRows, height - margin);
        if (bottomStart < height)
            new Span<uint>(target + (long)bottomStart * width, (height - bottomStart) * width).Fill(value);
        int side = Math.Min(margin, width);
        int rightStart = Math.Max(side, width - side);
        for (int y = topRows; y < bottomStart; y++)
        {
            uint* row = target + (long)y * width;
            new Span<uint>(row, side).Fill(value);
            if (rightStart < width) new Span<uint>(row + rightStart, width - rightStart).Fill(value);
        }
    }

    // The shadow: strongest at the picture's edge and gone at the window's, round at the corners,
    // and a little deeper below the picture than above it, as under a light from above. Around
    // the active pin and the selected ones a crisp ring of the frame's colour, as wide as the thin
    // frame, lies along the picture's edge inside the shadow. Nothing is drawn around a cut-out
    // picture at rest, as with the frame.
    private static void DrawShadow(uint* target, int width, int height, int margin, bool show, bool ring, uint rgb, int ringWidth)
    {
        if (!show)
        {
            FillBorder(target, width, height, margin, 0);
            return;
        }
        var ramp = ShadowRamp(margin);
        int lift = Math.Max(0, margin / 8);
        uint ringPixel = 0xFF000000 | rgb;
        for (int y = 0; y < height; y++)
        {
            int dy = y < margin ? margin - y : y >= height - margin ? y - (height - margin) + 1 : 0;
            int shadowDy = dy == 0 ? 0 : y < margin ? dy + lift : Math.Max(1, dy - lift);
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
                if (ring && dx <= ringWidth && dy <= ringWidth)
                {
                    row[x] = ringPixel;
                    continue;
                }
                int d = dx * dx + shadowDy * shadowDy;
                row[x] = d < ramp.Length ? ramp[d] : 0;
            }
        }
    }

    private static readonly Dictionary<int, uint[]> ShadowRamps = new();

    // One premultiplied black per squared distance from the picture, made once per width: an
    // eased fall-off, so the shadow has no visible outer edge.
    private static uint[] ShadowRamp(int margin)
    {
        if (ShadowRamps.TryGetValue(margin, out var ramp)) return ramp;
        ramp = new uint[margin * margin + 1];
        for (int i = 1; i < ramp.Length; i++)
        {
            double t = Math.Clamp(1 - (Math.Sqrt(i) - 1) / margin, 0, 1);
            double eased = t * t * (3 - 2 * t) * t;
            ramp[i] = (uint)Math.Round(ShadowAlpha * eased) << 24;
        }
        ShadowRamps[margin] = ramp;
        return ramp;
    }
}
