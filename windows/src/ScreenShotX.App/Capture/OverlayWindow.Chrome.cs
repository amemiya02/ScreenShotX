using System.Diagnostics;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;

namespace ScreenShotX.App.Capture;

// The building blocks of the capture screen's chrome in the Windows 11 look (Theme): rounded
// surfaces with a soft shadow and a hairline, an acrylic-like fill made from a blurred copy of
// the frozen frame, cached text and icon layouts, and the short fades. Nothing here allocates
// while a frame is drawn once its caches are warm.
internal sealed unsafe partial class OverlayWindow
{
    private const nuint MotionTimer = 40;
    private const uint MotionTickMilliseconds = 15;
    private const int MaxCachedTexts = 256;

    // Text and icon layouts by what they show; constant strings (hints, labels, icons) are laid out once.
    private readonly Dictionary<(string Text, string Font, float Size, bool Strong), nint> _texts = new();
    private ID2D1Layer* _layer;
    private ID2D1RoundedRectangleGeometry* _magnifierMask;
    private D2D_RECT_F _magnifierMaskRect;
    private ID2D1StrokeStyle* _dash;
    private Backdrop _toolbarBackdrop, _tipsBackdrop;

    // When the toolbar and the tooltip last appeared, for their fade; 0 while they are not up.
    private long _toolbarSince, _tooltipSince;
    private bool _motionTimer;
    private bool _evictTexts;

    /// <summary>A blurred copy of the frozen frame under one floating surface, made when the surface moves.</summary>
    private struct Backdrop
    {
        public ID2D1Bitmap* Bitmap;
        public ID2D1BitmapBrush* Brush;
        public RectI Area;
        public Frame? From;
        public int Block;
    }

    // ---- Shapes ----

    private static D2D_RECT_F Inset(D2D_RECT_F r, float d) => Graphics.Rect(r.left + d, r.top + d, r.right - d, r.bottom - d);

    private void Fill(D2D_RECT_F r, float radius, Ink ink)
    {
        if (ink.Alpha <= 0) return;
        _brush->SetColor(ink.D2D);
        if (radius <= 0)
        {
            _target->FillRectangle(r, (ID2D1Brush*)_brush);
            return;
        }
        var rounded = new D2D1_ROUNDED_RECT { rect = r, radiusX = radius, radiusY = radius };
        _target->FillRoundedRectangle(&rounded, (ID2D1Brush*)_brush);
    }

    /// <summary>A line of the given width just inside r.</summary>
    private void Stroke(D2D_RECT_F r, float radius, Ink ink, float width)
    {
        if (ink.Alpha <= 0) return;
        _brush->SetColor(ink.D2D);
        var inner = Inset(r, width / 2);
        var rounded = new D2D1_ROUNDED_RECT { rect = inner, radiusX = MathF.Max(0, radius - width / 2), radiusY = MathF.Max(0, radius - width / 2) };
        _target->DrawRoundedRectangle(&rounded, (ID2D1Brush*)_brush, width, null);
    }

    private void Disc(float cx, float cy, float radius, Ink ink)
    {
        if (ink.Alpha <= 0) return;
        _brush->SetColor(ink.D2D);
        _target->FillEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = radius, radiusY = radius }, (ID2D1Brush*)_brush);
    }

    private void Ring(float cx, float cy, float radius, Ink ink, float width)
    {
        if (ink.Alpha <= 0) return;
        _brush->SetColor(ink.D2D);
        _target->DrawEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = radius, radiusY = radius }, (ID2D1Brush*)_brush, width, null);
    }

    /// <summary>A soft shadow under a floating surface: rounded layers growing outwards, a little lower than the surface.</summary>
    private void Elevate(D2D_RECT_F r, float radius, float scale, float strength = 1f)
    {
        var shadow = Theme.Shadow;
        if (shadow.Alpha <= 0) return;
        int steps = Math.Max(3, (int)MathF.Round(Theme.ShadowDip * scale / 1.5f));
        float spread = Theme.ShadowDip * scale, offset = Theme.ShadowOffsetDip * scale;
        // Each layer adds a little; together they fall off from the surface's edge outwards.
        float each = shadow.Alpha * strength / steps * 1.6f;
        for (int i = steps; i >= 1; i--)
        {
            float grow = spread * i / steps;
            var layer = Graphics.Rect(r.left - grow, r.top - grow + offset, r.right + grow, r.bottom + grow + offset);
            Fill(layer, radius + grow, new Ink(shadow.Rgb, each * (1 - (i - 1f) / steps)));
        }
    }

    /// <summary>
    /// A floating surface: shadow, fill, hairline. With a backdrop the fill is the blurred frame
    /// under a tint (acrylic-like); without one it is the plain surface colour.
    /// </summary>
    private void Card(D2D_RECT_F r, float radius, float scale, ref Backdrop backdrop, RectI area, bool blur)
    {
        Elevate(r, radius, scale);
        bool blurred = blur && !Theme.HighContrast && PrepareBackdrop(ref backdrop, area, scale);
        if (blurred)
        {
            var rounded = new D2D1_ROUNDED_RECT { rect = r, radiusX = radius, radiusY = radius };
            _target->FillRoundedRectangle(&rounded, (ID2D1Brush*)backdrop.Brush);
            Fill(r, radius, Theme.Acrylic);
        }
        else Fill(r, radius, blur ? Theme.Acrylic with { Alpha = MathF.Max(Theme.Acrylic.Alpha, 0.94f) } : Theme.Surface);
        Stroke(r, radius, Theme.SurfaceStroke, OverlayStyle.Px(Theme.HairlineDip, scale));
    }

    private void Card(D2D_RECT_F r, float radius, float scale)
    {
        Backdrop none = default;
        Card(r, radius, scale, ref none, default, false);
    }

    // ---- Acrylic-like fill ----

    /// <summary>
    /// Makes the blurred copy of the frame under area (screen coordinates), unless it is up to
    /// date: blocks of the frame averaged on the processor, then smoothed when drawn enlarged.
    /// Only redone when the surface moves or the frame changes.
    /// </summary>
    private bool PrepareBackdrop(ref Backdrop b, RectI area, float scale)
    {
        if (_session.Frame is not { } frame || area.IsEmpty) return false;
        int block = Math.Max(4, OverlayStyle.Px(10f, scale));
        if (b.Brush is not null && b.Area == area && ReferenceEquals(b.From, frame) && b.Block == block) return true;
        ReleaseBackdrop(ref b);

        // One extra block all round, so the edges blur into their surroundings too.
        int cols = (area.Width + block - 1) / block + 2, rows = (area.Height + block - 1) / block + 2;
        var small = new uint[cols * rows];
        var fb = frame.Bounds;
        byte* pixels = frame.Pixels;
        int step = Math.Max(1, block / 4);
        for (int j = 0; j < rows; j++)
        {
            int y0 = Math.Clamp(area.Top + (j - 1) * block, fb.Top, fb.Bottom - 1), y1 = Math.Clamp(y0 + block, y0 + 1, fb.Bottom);
            for (int i = 0; i < cols; i++)
            {
                int x0 = Math.Clamp(area.Left + (i - 1) * block, fb.Left, fb.Right - 1), x1 = Math.Clamp(x0 + block, x0 + 1, fb.Right);
                uint r = 0, g = 0, bl = 0, n = 0;
                for (int y = y0; y < y1; y += step)
                {
                    byte* row = pixels + (long)(y - fb.Top) * frame.Stride;
                    for (int x = x0; x < x1; x += step)
                    {
                        byte* p = row + (x - fb.Left) * 4;
                        bl += p[0]; g += p[1]; r += p[2]; n++;
                    }
                }
                small[j * cols + i] = 0xFF000000 | ((r / n) << 16) | ((g / n) << 8) | (bl / n);
            }
        }
        // A second, gentler pass: each block mixed with its neighbours.
        var soft = new uint[small.Length];
        for (int j = 0; j < rows; j++)
        for (int i = 0; i < cols; i++)
        {
            uint r = 0, g = 0, bl = 0, w = 0;
            for (int dj = -1; dj <= 1; dj++)
            for (int di = -1; di <= 1; di++)
            {
                int x = Math.Clamp(i + di, 0, cols - 1), y = Math.Clamp(j + dj, 0, rows - 1);
                uint weight = (uint)((di == 0 ? 2 : 1) * (dj == 0 ? 2 : 1));
                uint c = small[y * cols + x];
                r += ((c >> 16) & 0xFF) * weight; g += ((c >> 8) & 0xFF) * weight; bl += (c & 0xFF) * weight; w += weight;
            }
            soft[j * cols + i] = 0xFF000000 | ((r / w) << 16) | ((g / w) << 8) | (bl / w);
        }

        var props = new D2D1_BITMAP_PROPERTIES { pixelFormat = OpaqueBgra, dpiX = 96, dpiY = 96 };
        ID2D1Bitmap* bitmap = null;
        try
        {
            fixed (uint* data = soft)
                _target->CreateBitmap(new D2D_SIZE_U { width = (uint)cols, height = (uint)rows }, data, (uint)cols * 4, in props, &bitmap);
        }
        catch (Exception ex)
        {
            Log.Warn($"The toolbar's backdrop could not be made: {ex.Message}");
            return false;
        }

        // Block i is drawn centred on the middle of the screen area it was averaged from.
        var transform = new D2D_MATRIX_3X2_F();
        transform.Anonymous.Anonymous1.m11 = block;
        transform.Anonymous.Anonymous1.m22 = block;
        transform.Anonymous.Anonymous1.dx = area.Left - Bounds.Left - block;
        transform.Anonymous.Anonymous1.dy = area.Top - Bounds.Top - block;
        var bitmapProps = new D2D1_BITMAP_BRUSH_PROPERTIES
        {
            extendModeX = D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            extendModeY = D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            interpolationMode = D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR,
        };
        var brushProps = new D2D1_BRUSH_PROPERTIES { opacity = 1f, transform = transform };
        ID2D1BitmapBrush* brush = null;
        try
        {
            _target->CreateBitmapBrush(bitmap, &bitmapProps, &brushProps, &brush);
        }
        catch (Exception)
        {
            bitmap->Release();
            return false;
        }
        b = new Backdrop { Bitmap = bitmap, Brush = brush, Area = area, From = frame, Block = block };
        return true;
    }

    private static void ReleaseBackdrop(ref Backdrop b)
    {
        if (b.Brush is not null) b.Brush->Release();
        if (b.Bitmap is not null) b.Bitmap->Release();
        b = default;
    }

    // ---- Text and icons ----

    /// <summary>A laid-out line of text, kept for the next frame. Not to be released by the caller.</summary>
    private IDWriteTextLayout* Text(string text, string font, float size, bool strong, out float width, out float height)
    {
        var key = (text, font, size, strong);
        if (!_texts.TryGetValue(key, out nint cached))
        {
            // Defer eviction until after EndDraw() so layouts already fetched in this frame stay alive.
            if (_texts.Count >= MaxCachedTexts) _evictTexts = true;
            cached = (nint)NewLayout(text, font, size, strong);
            _texts[key] = cached;
        }
        var layout = (IDWriteTextLayout*)cached;
        layout->GetMetrics(out var metrics);
        width = MathF.Ceiling(metrics.width);
        height = MathF.Ceiling(metrics.height);
        return layout;
    }

    private IDWriteTextLayout* NewLayout(string text, string font, float size, bool strong)
    {
        fixed (char* p = text) return NewLayout(p, text.Length, font, size, strong);
    }

    /// <summary>A layout for text that changes from frame to frame (a size, a position); the caller releases it.</summary>
    private IDWriteTextLayout* NewLayout(char* text, int length, string font, float size, bool strong)
    {
        var format = Format(font, size, strong);
        IDWriteTextLayout* layout;
        Graphics.DWrite->CreateTextLayout(text, (uint)length, format, 4096, 4096, &layout);
        return layout;
    }

    private IDWriteTextFormat* Format(string font, float size, bool strong)
    {
        // Strong text is the font's semibold weight; the key of the plain one is the font alone, as before.
        string key = strong ? font + "\u0001" : font;
        if (!_formats.TryGetValue((key, size), out nint format))
        {
            IDWriteTextFormat* created;
            Graphics.DWrite->CreateTextFormat(font, null,
                strong ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL,
                DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, size, "zh-CN", &created);
            created->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
            format = (nint)created;
            _formats[(key, size)] = format;
        }
        return (IDWriteTextFormat*)format;
    }

    private void DrawLayout(IDWriteTextLayout* layout, float x, float y, Ink ink)
    {
        _brush->SetColor(ink.D2D);
        _target->DrawTextLayout(new D2D_POINT_2F { x = x, y = y }, layout, (ID2D1Brush*)_brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
    }

    /// <summary>One glyph of the system icon font, centred on cx, cy; turned by degrees when asked.</summary>
    private void Glyph(string glyph, float cx, float cy, float size, Ink ink, float degrees = 0)
    {
        var layout = Text(glyph, Theme.IconFont, size, false, out float w, out float h);
        if (degrees != 0)
        {
            var turn = Rotation(degrees, cx, cy);
            _target->SetTransform(&turn);
        }
        DrawLayout(layout, MathF.Round(cx - w / 2), MathF.Round(cy - h / 2), ink);
        if (degrees != 0)
        {
            var identity = Identity;
            _target->SetTransform(&identity);
        }
    }

    private static D2D_MATRIX_3X2_F Identity
    {
        get
        {
            var m = new D2D_MATRIX_3X2_F();
            m.Anonymous.Anonymous1.m11 = 1;
            m.Anonymous.Anonymous1.m22 = 1;
            return m;
        }
    }

    private static D2D_MATRIX_3X2_F Translation(float dx, float dy)
    {
        var m = Identity;
        m.Anonymous.Anonymous1.dx = dx;
        m.Anonymous.Anonymous1.dy = dy;
        return m;
    }

    private static D2D_MATRIX_3X2_F Rotation(float degrees, float cx, float cy)
    {
        float a = degrees * MathF.PI / 180, cos = MathF.Cos(a), sin = MathF.Sin(a);
        var m = new D2D_MATRIX_3X2_F();
        m.Anonymous.Anonymous1.m11 = cos;
        m.Anonymous.Anonymous1.m12 = sin;
        m.Anonymous.Anonymous1.m21 = -sin;
        m.Anonymous.Anonymous1.m22 = cos;
        m.Anonymous.Anonymous1.dx = cx - cos * cx + sin * cy;
        m.Anonymous.Anonymous1.dy = cy - sin * cx - cos * cy;
        return m;
    }

    private ID2D1StrokeStyle* Dash
    {
        get
        {
            if (_dash is null)
            {
                var props = new D2D1_STROKE_STYLE_PROPERTIES
                {
                    startCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT,
                    endCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT,
                    dashCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT,
                    lineJoin = D2D1_LINE_JOIN.D2D1_LINE_JOIN_MITER,
                    miterLimit = 10,
                    dashStyle = D2D1_DASH_STYLE.D2D1_DASH_STYLE_CUSTOM,
                };
                float* dashes = stackalloc float[] { 2f, 1.5f };
                ID2D1StrokeStyle* created;
                Graphics.D2D->CreateStrokeStyle(&props, dashes, 2, &created);
                _dash = created;
            }
            return _dash;
        }
    }

    // ---- Layers: fades and the magnifier's rounded frame ----

    private ID2D1Layer* Layer
    {
        get
        {
            if (_layer is null)
            {
                ID2D1Layer* created;
                _target->CreateLayer(null, &created);
                _layer = created;
            }
            return _layer;
        }
    }

    /// <summary>Draws what follows at the given opacity, inside mask (moved by dx, dy) when there is one, until PopLayer.</summary>
    private void PushLayer(float opacity, ID2D1Geometry* mask = null, float dx = 0, float dy = 0)
    {
        var parameters = new D2D1_LAYER_PARAMETERS
        {
            contentBounds = Graphics.Rect(float.NegativeInfinity, float.NegativeInfinity, float.PositiveInfinity, float.PositiveInfinity),
            geometricMask = mask,
            maskAntialiasMode = D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE,
            maskTransform = Translation(dx, dy),
            opacity = opacity,
            opacityBrush = null,
            layerOptions = D2D1_LAYER_OPTIONS.D2D1_LAYER_OPTIONS_NONE,
        };
        _target->PushLayer(&parameters, Layer);
    }

    /// <summary>A rounded rectangle of the given size at the origin, kept while the size stays the same.</summary>
    private ID2D1Geometry* MagnifierMask(float width, float height, float radius)
    {
        var rect = Graphics.Rect(0, 0, width, height);
        if (_magnifierMask is not null && rect.right == _magnifierMaskRect.right && rect.bottom == _magnifierMaskRect.bottom && radius == _magnifierMaskRect.left)
            return (ID2D1Geometry*)_magnifierMask;
        if (_magnifierMask is not null) _magnifierMask->Release();
        var rounded = new D2D1_ROUNDED_RECT { rect = rect, radiusX = radius, radiusY = radius };
        ID2D1RoundedRectangleGeometry* created;
        Graphics.D2D->CreateRoundedRectangleGeometry(&rounded, &created);
        _magnifierMask = created;
        // The radius rides along in the unused left edge of the remembered rectangle.
        _magnifierMaskRect = Graphics.Rect(radius, 0, width, height);
        return (ID2D1Geometry*)created;
    }

    // ---- Motion ----

    /// <summary>How far a transition that started at since has come, 0 to 1, eased; 1 when motion is off.</summary>
    private float Progress(long since, int milliseconds)
    {
        if (!Theme.Motion || since == 0) return 1f;
        float t = (float)(Stopwatch.GetElapsedTime(since).TotalMilliseconds / milliseconds);
        if (t < 1f) KeepMoving();
        return Theme.EaseOut(t);
    }

    // A transition is under way: paint again shortly.
    private void KeepMoving()
    {
        if (_motionTimer) return;
        _motionTimer = true;
        PInvoke.SetTimer(Handle, MotionTimer, MotionTickMilliseconds, null);
    }

    private void StopMotionTimer()
    {
        if (!_motionTimer) return;
        PInvoke.KillTimer(Handle, MotionTimer);
        _motionTimer = false;
    }

    private void OnMotionTimer()
    {
        StopMotionTimer();
        Invalidate();
    }

    private void ReleaseChrome()
    {
        _evictTexts = false;
        ReleaseTexts();
        ReleaseBackdrop(ref _toolbarBackdrop);
        ReleaseBackdrop(ref _tipsBackdrop);
        if (_layer is not null) _layer->Release();
        _layer = null;
        if (_magnifierMask is not null) _magnifierMask->Release();
        _magnifierMask = null;
        if (_dash is not null) _dash->Release();
        _dash = null;
    }

    private void ReleaseTexts()
    {
        foreach (nint layout in _texts.Values) ((IDWriteTextLayout*)layout)->Release();
        _texts.Clear();
    }

    /// <summary>
    /// Drops every laid-out text and everything derived from one, so the next frame reads and
    /// measures the strings again: to be called when the interface language changes. Sizes of
    /// the toolbar tooltips, hint panel and labels all come from measuring, never from constants.
    /// </summary>
    public void InvalidateTexts()
    {
        ReleaseTexts();
        _tooltipParts = ("", "", null);
        if (_sizeText is not null) _sizeText->Release();
        _sizeText = null;
        if (_colourText is not null) _colourText->Release();
        _colourText = null;
        Invalidate();
    }
}
