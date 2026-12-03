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
    private readonly Dictionary<float, nint> _formats = new();
    private ID2D1SolidColorBrush* _brush;
    private ID2D1StrokeStyle* _round;
    private ID2D1Bitmap* _mosaic, _blur;
    private RectI _blurArea;
    private RectI _mosaicArea;

    public AnnotationRenderer(ID2D1RenderTarget* target)
    {
        _target = target;
        ID2D1SolidColorBrush* brush;
        _target->CreateSolidColorBrush(Graphics.Color(0), null, &brush);
        _brush = brush;

        var style = new D2D1_STROKE_STYLE_PROPERTIES
        {
            startCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND,
            endCap = D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND,
            lineJoin = D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND,
            miterLimit = 10f,
        };
        ID2D1StrokeStyle* round;
        Graphics.D2D->CreateStrokeStyle(&style, null, 0, &round);
        _round = round;
    }

    public PointI Origin { get; set; }

    /// <summary>
    /// Supplies the pixelated copy of the picture that mosaic annotations reveal.
    /// pixels is a top-down BGRA buffer covering source; only the part inside area is uploaded.
    /// </summary>
    public void SetSource(AnnotationKind kind, byte[] pixels, RectI source, RectI area)
    {
        bool blur = kind == AnnotationKind.Blur;
        ReleaseSource(blur);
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
            if (blur) _blur = bitmap;
            else _mosaic = bitmap;
        }
        if (blur) _blurArea = area;
        else _mosaicArea = area;
    }

    public bool HasSource(AnnotationKind kind) => (kind == AnnotationKind.Blur ? _blur : _mosaic) is not null;

    /// <summary>Draws the annotations, clipped to clip (annotation coordinates).</summary>
    public void Draw(IEnumerable<Annotation> annotations, RectI clip)
    {
        var rt = _target;
        var translate = new D2D_MATRIX_3X2_F();
        translate.Anonymous.Anonymous1.m11 = 1;
        translate.Anonymous.Anonymous1.m22 = 1;
        translate.Anonymous.Anonymous1.dx = -Origin.X;
        translate.Anonymous.Anonymous1.dy = -Origin.Y;
        rt->SetTransform(&translate);
        var clipRect = Graphics.Rect(clip.Left, clip.Top, clip.Right, clip.Bottom);
        rt->PushAxisAlignedClip(&clipRect, D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);

        foreach (var a in annotations) DrawOne(a);

        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        rt->PopAxisAlignedClip();
        var identity = new D2D_MATRIX_3X2_F();
        identity.Anonymous.Anonymous1.m11 = 1;
        identity.Anonymous.Anonymous1.m22 = 1;
        rt->SetTransform(&identity);
    }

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
                rt->DrawRectangle(&rect, brush, width, null);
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
                rt->DrawEllipse(&ellipse, brush, width, null);
                break;
            }
            case AnnotationKind.Line when a.Points.Count >= 2:
                rt->DrawLine(P(a.Points[0]), P(a.Points[1]), brush, width, _round);
                break;

            case AnnotationKind.Arrow when a.Points.Count >= 2:
                DrawArrow(a.Points[0], a.Points[1], width);
                break;

            case AnnotationKind.Pen or AnnotationKind.Marker:
                DrawStroke(a.Points, width);
                break;

            case AnnotationKind.Mosaic or AnnotationKind.Blur:
            {
                var bitmap = a.Kind == AnnotationKind.Blur ? _blur : _mosaic;
                var bitmapArea = a.Kind == AnnotationKind.Blur ? _blurArea : _mosaicArea;
                if (bitmap is null) break;
                var (l, t, r, b) = a.Box();
                // Whole pixels only, and only where the pixelated copy exists.
                var area = RectI.FromEdges((int)MathF.Round(l), (int)MathF.Round(t), (int)MathF.Round(r), (int)MathF.Round(b)).Intersect(bitmapArea);
                if (area.IsEmpty) break;
                var dest = Graphics.Rect(area.Left, area.Top, area.Right, area.Bottom);
                var src = Graphics.Rect(area.Left - bitmapArea.Left, area.Top - bitmapArea.Top, area.Right - bitmapArea.Left, area.Bottom - bitmapArea.Top);
                rt->DrawBitmap(bitmap, &dest, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_NEAREST_NEIGHBOR, &src);
                break;
            }
            case AnnotationKind.Text when !string.IsNullOrEmpty(a.Text):
            {
                var format = Format(a.FontSize);
                var origin = a.Points[0];
                var layoutRect = Graphics.Rect(origin.X, origin.Y, origin.X + 8192, origin.Y + 8192);
                fixed (char* text = a.Text)
                    rt->DrawText(text, (uint)a.Text.Length, format, &layoutRect, brush,
                        D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
                break;
            }
        }
    }

    /// <summary>
    /// An arrow with a solid head. The head's size depends on the stroke width only, not on the
    /// length of the arrow (spec 02 §2.2).
    /// </summary>
    private void DrawArrow(PointF2 from, PointF2 to, float width)
    {
        float dx = to.X - from.X, dy = to.Y - from.Y;
        float length = MathF.Sqrt(dx * dx + dy * dy);
        if (length < 0.5f) return;
        float ux = dx / length, uy = dy / length;

        float headLength = MathF.Min(length, width * 4 + 6);
        float headHalf = headLength * 0.45f;
        var neck = new PointF2(to.X - ux * headLength, to.Y - uy * headLength);

        var brush = (ID2D1Brush*)_brush;
        // The shaft stops at the neck so its round cap does not poke through the tip.
        if (length > headLength) _target->DrawLine(P(from), P(neck), brush, width, _round);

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

    private void DrawStroke(IReadOnlyList<PointF2> points, float width)
    {
        var brush = (ID2D1Brush*)_brush;
        if (points.Count == 1)
        {
            // A click without movement leaves a dot.
            var dot = new D2D1_ELLIPSE { point = P(points[0]), radiusX = width / 2, radiusY = width / 2 };
            _target->FillEllipse(&dot, brush);
            return;
        }

        ID2D1PathGeometry* path;
        Graphics.D2D->CreatePathGeometry(&path);
        ID2D1GeometrySink* sink;
        path->Open(&sink);
        sink->BeginFigure(P(points[0]), D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_HOLLOW);
        for (int i = 1; i < points.Count; i++) sink->AddLine(P(points[i]));
        sink->EndFigure(D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
        sink->Close();
        sink->Release();
        _target->DrawGeometry((ID2D1Geometry*)path, brush, width, _round);
        path->Release();
    }

    private IDWriteTextFormat* Format(float size)
    {
        size = MathF.Max(1f, size);
        if (!_formats.TryGetValue(size, out nint format))
        {
            IDWriteTextFormat* created;
            Graphics.DWrite->CreateTextFormat(TextFont, null,
                DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
                DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, size, "", &created);
            created->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
            format = (nint)created;
            _formats[size] = format;
        }
        return (IDWriteTextFormat*)format;
    }

    private static D2D_POINT_2F P(PointF2 p) => new() { x = p.X, y = p.Y };

    private void ReleaseSource(bool blur)
    {
        if (blur)
        {
            if (_blur is not null) _blur->Release();
            _blur = null;
        }
        else
        {
            if (_mosaic is not null) _mosaic->Release();
            _mosaic = null;
        }
    }

    public void Dispose()
    {
        ReleaseSource(blur: false);
        ReleaseSource(blur: true);
        foreach (nint format in _formats.Values) ((IDWriteTextFormat*)format)->Release();
        _formats.Clear();
        if (_round is not null) _round->Release();
        _round = null;
        if (_brush is not null) _brush->Release();
        _brush = null;
    }
}
