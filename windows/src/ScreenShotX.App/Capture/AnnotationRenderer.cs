using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Draws annotations onto a Direct2D render target. The same code draws them on screen while
/// editing and into the final image, so what is saved is what was shown.
///
/// The renderer belongs to one render target (its brushes and bitmaps are tied to it) and does
/// not own the target. Annotation coordinates are translated by <see cref="Origin"/>: the
/// annotation-space position of the target's top-left pixel.
/// </summary>
internal sealed unsafe class AnnotationRenderer : IDisposable
{
    public const string TextFont = "Microsoft YaHei UI";

    private readonly ID2D1RenderTarget* _target;
    private readonly Dictionary<(float Size, bool Bold), nint> _formats = new();
    // The reworked copies of the picture that mosaic, blur and the eraser show: bitmap and the area it covers.
    private readonly Dictionary<AnnotationKind, (nint Bitmap, RectI Area)> _sources = new();
    private ID2D1SolidColorBrush* _brush;
    private ID2D1BitmapBrush* _original;
    private ID2D1StrokeStyle* _round, _dashed, _dotted;

    public AnnotationRenderer(ID2D1RenderTarget* target)
    {
        _target = target;
        ID2D1SolidColorBrush* brush;
        _target->CreateSolidColorBrush(Graphics.Color(0), null, &brush);
        _brush = brush;

        _round = Stroke(D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND, []);
        // Lengths are in multiples of the stroke width.
        _dashed = Stroke(D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT, [3f, 2f]);
        _dotted = Stroke(D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND, [0.01f, 2f]);
    }

    private static ID2D1StrokeStyle* Stroke(D2D1_CAP_STYLE cap, ReadOnlySpan<float> dashes)
    {
        var style = new D2D1_STROKE_STYLE_PROPERTIES
        {
            startCap = cap,
            endCap = cap,
            dashCap = cap,
            lineJoin = D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND,
            miterLimit = 10f,
            dashStyle = dashes.Length > 0 ? D2D1_DASH_STYLE.D2D1_DASH_STYLE_CUSTOM : D2D1_DASH_STYLE.D2D1_DASH_STYLE_SOLID,
        };
        ID2D1StrokeStyle* created;
        fixed (float* d = dashes)
            Graphics.D2D->CreateStrokeStyle(&style, dashes.Length > 0 ? d : null, (uint)dashes.Length, &created);
        return created;
    }

    public PointI Origin { get; set; }

    /// <summary>
    /// Supplies the copy of the picture that a kind of annotation reveals: pixelated for mosaic,
    /// blurred for blur, untouched for the eraser.
    /// pixels is a top-down BGRA buffer covering source; only the part inside area is uploaded.
    /// </summary>
    public void SetSource(AnnotationKind kind, byte[] pixels, RectI source, RectI area)
    {
        ReleaseSource(kind);
        area = area.Intersect(source);
        if (area.IsEmpty) return;

        var props = new D2D1_BITMAP_PROPERTIES
        {
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
            dpiX = 96,
            dpiY = 96,
        };
        fixed (byte* p = pixels)
        {
            byte* start = p + ((long)(area.Top - source.Top) * source.Width + (area.Left - source.Left)) * 4;
            ID2D1Bitmap* bitmap;
            _target->CreateBitmap(new D2D_SIZE_U { width = (uint)area.Width, height = (uint)area.Height },
                start, (uint)(source.Width * 4), &props, &bitmap);
            if (bitmap is not null) _sources[kind] = ((nint)bitmap, area);
        }
    }

    public bool HasSource(AnnotationKind kind) => _sources.ContainsKey(kind);

    /// <summary>Size of a text annotation as it is drawn, for picking it up again.</summary>
    public static (float Width, float Height) MeasureText(string? text, float fontSize)
    {
        if (string.IsNullOrEmpty(text)) return default;
        var format = CreateFormat(fontSize, bold: false);
        IDWriteTextLayout* layout;
        fixed (char* t = text)
            Graphics.DWrite->CreateTextLayout(t, (uint)text.Length, format, 8192, 8192, &layout);
        format->Release();
        if (layout is null) return default;
        layout->GetMetrics(out var metrics);
        layout->Release();
        return (metrics.widthIncludingTrailingWhitespace, metrics.height);
    }

    /// <summary>Draws the annotations, clipped to clip (annotation coordinates).</summary>
    public void Draw(IEnumerable<Annotation> annotations, RectI clip)
    {
        var rt = _target;
        var translate = Translation(-Origin.X, -Origin.Y);
        rt->SetTransform(&translate);
        var clipRect = Graphics.Rect(clip.Left, clip.Top, clip.Right, clip.Bottom);
        rt->PushAxisAlignedClip(&clipRect, D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);

        foreach (var a in annotations) DrawOne(a);

        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        rt->PopAxisAlignedClip();
        var identity = Translation(0, 0);
        rt->SetTransform(&identity);
    }

    private static D2D_MATRIX_3X2_F Translation(float dx, float dy)
    {
        var matrix = new D2D_MATRIX_3X2_F();
        matrix.Anonymous.Anonymous1.m11 = 1;
        matrix.Anonymous.Anonymous1.m22 = 1;
        matrix.Anonymous.Anonymous1.dx = dx;
        matrix.Anonymous.Anonymous1.dy = dy;
        return matrix;
    }

    private ID2D1StrokeStyle* StyleOf(Annotation a) => a.Line switch
    {
        LineStyle.Dashed => _dashed,
        LineStyle.Dotted => _dotted,
        _ => _round,
    };

    private void DrawOne(Annotation a)
    {
        if (a.Points.Count == 0) return;
        var rt = _target;
        var brush = (ID2D1Brush*)_brush;
        _brush->SetColor(Graphics.Color(a.Color, a.Opacity));
        float width = MathF.Max(1f, a.StrokeWidth);

        switch (a.Kind)
        {
            case AnnotationKind.Rectangle:
            {
                var (l, t, r, b) = a.Box();
                var rect = Graphics.Rect(l, t, r, b);
                if (a.CornerRadius > 0)
                {
                    float radius = MathF.Min(a.CornerRadius, MathF.Min(r - l, b - t) / 2);
                    var rounded = new D2D1_ROUNDED_RECT { rect = rect, radiusX = radius, radiusY = radius };
                    if (a.Filled) rt->FillRoundedRectangle(&rounded, brush);
                    else rt->DrawRoundedRectangle(&rounded, brush, width, StyleOf(a));
                }
                else if (a.Filled) rt->FillRectangle(&rect, brush);
                else rt->DrawRectangle(&rect, brush, width, a.Line == LineStyle.Solid ? null : StyleOf(a));
                break;
            }
            case AnnotationKind.Ellipse:
            {
                var (l, t, r, b) = a.Box();
                var ellipse = new D2D1_ELLIPSE
                {
                    point = new D2D_POINT_2F { x = (l + r) / 2, y = (t + b) / 2 },
                    radiusX = (r - l) / 2,
                    radiusY = (b - t) / 2,
                };
                if (a.Filled) rt->FillEllipse(&ellipse, brush);
                else rt->DrawEllipse(&ellipse, brush, width, a.Line == LineStyle.Solid ? null : StyleOf(a));
                break;
            }
            case AnnotationKind.Line when a.Points.Count >= 2:
                DrawPath(a.Points, a.Points.Count, null, brush, width, StyleOf(a));
                break;

            case AnnotationKind.Arrow when a.Points.Count >= 2:
                DrawArrow(a, width);
                break;

            case AnnotationKind.Pen or AnnotationKind.Marker:
                DrawStroke(a.Points, brush, width, StyleOf(a));
                break;

            case AnnotationKind.Eraser:
                if (OriginalBrush() is var original && original is not null)
                    DrawStroke(a.Points, (ID2D1Brush*)original, width, _round);
                break;

            case AnnotationKind.Mosaic or AnnotationKind.Blur:
            {
                if (!_sources.TryGetValue(a.Kind, out var source)) break;
                var (l, t, r, b) = a.Box();
                // Whole pixels only, and only where the reworked copy exists.
                var area = RectI.FromEdges((int)MathF.Round(l), (int)MathF.Round(t), (int)MathF.Round(r), (int)MathF.Round(b)).Intersect(source.Area);
                if (area.IsEmpty) break;
                var dest = Graphics.Rect(area.Left, area.Top, area.Right, area.Bottom);
                var src = Graphics.Rect(area.Left - source.Area.Left, area.Top - source.Area.Top, area.Right - source.Area.Left, area.Bottom - source.Area.Top);
                rt->DrawBitmap((ID2D1Bitmap*)source.Bitmap, &dest, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR, &src);
                break;
            }
            case AnnotationKind.Text when !string.IsNullOrEmpty(a.Text):
            {
                var format = Format(a.FontSize, bold: false);
                var origin = a.Points[0];
                var layoutRect = Graphics.Rect(origin.X, origin.Y, origin.X + 8192, origin.Y + 8192);
                fixed (char* text = a.Text)
                    rt->DrawText(text, (uint)a.Text.Length, format, &layoutRect, brush,
                        D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
                break;
            }
            case AnnotationKind.Number when !string.IsNullOrEmpty(a.Text):
                DrawNumber(a);
                break;
        }
    }

    /// <summary>A step number: a filled circle with the number in it, white or, on a light circle, black.</summary>
    private void DrawNumber(Annotation a)
    {
        var brush = (ID2D1Brush*)_brush;
        var centre = a.Points[0];
        float radius = AnnotationGeometry.BadgeRadius(a.StrokeWidth);
        var circle = new D2D1_ELLIPSE { point = P(centre), radiusX = radius, radiusY = radius };
        _target->FillEllipse(&circle, brush);

        string text = a.Text!;
        var format = Format(MathF.Round(radius * (text.Length > 2 ? 0.85f : 1.15f)), bold: true);
        IDWriteTextLayout* layout;
        fixed (char* t = text)
            Graphics.DWrite->CreateTextLayout(t, (uint)text.Length, format, 4096, 4096, &layout);
        if (layout is null) return;
        layout->GetMetrics(out var metrics);
        double luminance = 0.299 * ((a.Color >> 16) & 0xFF) + 0.587 * ((a.Color >> 8) & 0xFF) + 0.114 * (a.Color & 0xFF);
        _brush->SetColor(Graphics.Color(luminance > 170 ? 0x000000u : 0xFFFFFFu, a.Opacity));
        _target->DrawTextLayout(new D2D_POINT_2F { x = centre.X - metrics.width / 2, y = centre.Y - metrics.height / 2 }, layout, brush,
            D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
        layout->Release();
    }

    /// <summary>
    /// An arrow with a solid head at its last point. The head's size depends on the stroke width
    /// only, not on the length of the arrow (spec 02 §2.2).
    /// </summary>
    private void DrawArrow(Annotation a, float width)
    {
        PointF2 from = a.Points[^2], to = a.Points[^1];
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        var brush = (ID2D1Brush*)_brush;
        if (length < 0.5f)
        {
            if (a.Points.Count > 2) DrawPath(a.Points, a.Points.Count - 1, null, brush, width, StyleOf(a));
            return;
        }
        float ux = dx / length, uy = dy / length;

        float headLength = MathF.Min(length, width * 4 + 6);
        float headHalf = headLength * 0.45f;
        var neck = new PointF2(to.X - ux * headLength, to.Y - uy * headLength);

        // The shaft stops at the neck so its cap does not poke through the tip.
        if (length > headLength) DrawPath(a.Points, a.Points.Count - 1, neck, brush, width, StyleOf(a));
        else if (a.Points.Count > 2) DrawPath(a.Points, a.Points.Count - 1, null, brush, width, StyleOf(a));

        ID2D1PathGeometry* path;
        Graphics.D2D->CreatePathGeometry(&path);
        ID2D1GeometrySink* sink;
        path->Open(&sink);
        sink->BeginFigure(P(to), D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED);
        sink->AddLine(new D2D_POINT_2F { x = neck.X - uy * headHalf, y = neck.Y + ux * headHalf });
        sink->AddLine(new D2D_POINT_2F { x = neck.X + uy * headHalf, y = neck.Y - ux * headHalf });
        sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_CLOSED);
        sink->Close();
        sink->Release();
        _target->FillGeometry((ID2D1Geometry*)path, brush, null);
        path->Release();
    }

    private void DrawStroke(IReadOnlyList<PointF2> points, ID2D1Brush* brush, float width, ID2D1StrokeStyle* style)
    {
        if (points.Count == 1)
        {
            // A click without movement leaves a dot.
            var dot = new D2D1_ELLIPSE { point = P(points[0]), radiusX = width / 2, radiusY = width / 2 };
            _target->FillEllipse(&dot, brush);
            return;
        }
        DrawPath(points, points.Count, null, brush, width, style);
    }

    /// <summary>An open path through the first count points, then on to last if one is given.</summary>
    private void DrawPath(IReadOnlyList<PointF2> points, int count, PointF2? last, ID2D1Brush* brush, float width, ID2D1StrokeStyle* style)
    {
        if (count + (last is null ? 0 : 1) < 2) return;
        ID2D1PathGeometry* path;
        Graphics.D2D->CreatePathGeometry(&path);
        ID2D1GeometrySink* sink;
        path->Open(&sink);
        sink->BeginFigure(P(points[0]), D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_HOLLOW);
        for (int i = 1; i < count; i++) sink->AddLine(P(points[i]));
        if (last is { } end) sink->AddLine(P(end));
        sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
        sink->Close();
        sink->Release();
        _target->DrawGeometry((ID2D1Geometry*)path, brush, width, style);
        path->Release();
    }

    /// <summary>A brush that paints the unannotated picture, in place; null while the picture has not been supplied.</summary>
    private ID2D1BitmapBrush* OriginalBrush()
    {
        if (_original is not null) return _original;
        if (!_sources.TryGetValue(AnnotationKind.Eraser, out var source)) return null;
        var bitmapProps = new D2D1_BITMAP_BRUSH_PROPERTIES
        {
            extendModeX = D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            extendModeY = D2D1_EXTEND_MODE.D2D1_EXTEND_MODE_CLAMP,
            interpolationMode = D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR,
        };
        // The brush lives in annotation coordinates, like everything drawn with it.
        var brushProps = new D2D1_BRUSH_PROPERTIES { opacity = 1f, transform = Translation(source.Area.Left, source.Area.Top) };
        ID2D1BitmapBrush* created;
        _target->CreateBitmapBrush((ID2D1Bitmap*)source.Bitmap, &bitmapProps, &brushProps, &created);
        _original = created;
        return _original;
    }

    private IDWriteTextFormat* Format(float size, bool bold)
    {
        size = MathF.Max(1f, size);
        if (!_formats.TryGetValue((size, bold), out nint format))
        {
            format = (nint)CreateFormat(size, bold);
            _formats[(size, bold)] = format;
        }
        return (IDWriteTextFormat*)format;
    }

    private static IDWriteTextFormat* CreateFormat(float size, bool bold)
    {
        IDWriteTextFormat* created;
        Graphics.DWrite->CreateTextFormat(TextFont, null,
            bold ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
            DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, MathF.Max(1f, size), "", &created);
        created->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        return created;
    }

    private static D2D_POINT_2F P(PointF2 p) => new() { x = p.X, y = p.Y };

    private void ReleaseSource(AnnotationKind kind)
    {
        if (kind == AnnotationKind.Eraser && _original is not null)
        {
            _original->Release();
            _original = null;
        }
        if (_sources.Remove(kind, out var source)) ((ID2D1Bitmap*)source.Bitmap)->Release();
    }

    public void Dispose()
    {
        foreach (var kind in _sources.Keys.ToArray()) ReleaseSource(kind);
        foreach (nint format in _formats.Values) ((IDWriteTextFormat*)format)->Release();
        _formats.Clear();
        foreach (var style in (nint[])[(nint)_round, (nint)_dashed, (nint)_dotted])
            if (style != 0) ((ID2D1StrokeStyle*)style)->Release();
        _round = _dashed = _dotted = null;
        if (_brush is not null) _brush->Release();
        _brush = null;
    }
}
