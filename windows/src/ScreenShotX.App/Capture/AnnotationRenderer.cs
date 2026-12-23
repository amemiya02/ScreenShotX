using System.Runtime.CompilerServices;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Draws annotations onto a Direct2D render target. The same code draws them on screen while
/// editing and into the final image, so what is saved is what was shown.
///
/// The renderer belongs to one render target and one frozen frame: its brushes and bitmaps are
/// tied to the one, the reworked copies of the picture to the other. It owns neither.
/// </summary>
/// <param name="origin">The place of the target's top-left pixel in the coordinates of the annotations.</param>
internal sealed unsafe class AnnotationRenderer : IDisposable
{
    public const string TextFont = "Microsoft YaHei UI";
    // A copy of the picture is made this much larger than needed on every side, so that a brush
    // stroke under way does not outgrow it at every step.
    private const int SpareRoom = 128;

    private static readonly ConditionalWeakTable<Annotation, object> TextSizes = new();

    private readonly ID2D1RenderTarget* _target;
    private readonly Frame _frame;
    private readonly PointI _origin;
    private readonly Dictionary<(string Font, float Size, bool Bold, bool Italic), nint> _formats = new();
    // What mosaic, blur and the eraser show, by kind and strength in pixels: the area covered and
    // a brush that paints it in place.
    private readonly Dictionary<(AnnotationKind Kind, int Strength), (RectI Area, nint Brush)> _copies = new();
    // The curves of the strokes drawn last. An annotation never changes, it is replaced by another one.
    private Dictionary<Annotation, nint> _curves = new(ReferenceEqualityComparer.Instance), _curvesBefore = new(ReferenceEqualityComparer.Instance);
    private ID2D1SolidColorBrush* _brush;
    private ID2D1StrokeStyle* _round, _dashed, _dotted;

    public AnnotationRenderer(ID2D1RenderTarget* target, Frame frame, PointI origin)
    {
        _target = target;
        _frame = frame;
        _origin = origin;
        ID2D1SolidColorBrush* brush;
        _target->CreateSolidColorBrush(Graphics.Color(0), null, &brush);
        _brush = brush;

        _round = Graphics.StrokeStyle(D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND, D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND);
        _dashed = Graphics.StrokeStyle(D2D1_CAP_STYLE.D2D1_CAP_STYLE_FLAT, D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND, 3f, 2f);
        _dotted = Graphics.StrokeStyle(D2D1_CAP_STYLE.D2D1_CAP_STYLE_ROUND, D2D1_LINE_JOIN.D2D1_LINE_JOIN_ROUND, 0.01f, 2f);
    }

    /// <summary>Which reworked copy of the picture an annotation shows; null when it paints with a colour.</summary>
    public static (AnnotationKind Kind, int Strength)? CopyOf(Annotation a) => a.Kind switch
    {
        AnnotationKind.Mosaic or AnnotationKind.Blur => (a.Kind, Math.Max(2, (int)MathF.Round(a.Strength))),
        AnnotationKind.Eraser => (a.Kind, 0),
        _ => null,
    };

    /// <summary>
    /// Makes the copies these annotations show, as far as they show them inside clip, and drops
    /// those nobody shows any more. A copy is the same whatever part of the frame it is made for.
    /// </summary>
    private void PrepareCopies(IEnumerable<Annotation> annotations, RectI clip)
    {
        var needed = new Dictionary<(AnnotationKind Kind, int Strength), RectI>();
        foreach (var a in annotations)
        {
            if (CopyOf(a) is not { } key) continue;
            var (l, t, r, b) = AnnotationGeometry.Bounds(a);
            float reach = AnnotationGeometry.IsStroke(a) ? a.StrokeWidth / 2 + 2 : 1;
            var area = RectI.FromEdges((int)(l - reach), (int)(t - reach), (int)MathF.Ceiling(r + reach), (int)MathF.Ceiling(b + reach)).Intersect(clip);
            if (!area.IsEmpty) needed[key] = needed.TryGetValue(key, out var others) ? RectI.Union(others, area) : area;
        }
        foreach (var key in _copies.Keys.ToArray())
            if (!needed.ContainsKey(key)) ReleaseCopy(key);

        foreach (var (key, area) in needed)
        {
            var all = area;
            if (_copies.TryGetValue(key, out var have))
            {
                if (area.Intersect(have.Area) == area) continue;
                all = RectI.Union(have.Area, area);
                ReleaseCopy(key);
            }
            int roomX = Math.Max(SpareRoom, all.Width / 2), roomY = Math.Max(SpareRoom, all.Height / 2);
            MakeCopy(key, RectI.FromEdges(all.Left - roomX, all.Top - roomY, all.Right + roomX, all.Bottom + roomY).Intersect(clip));
        }
    }

    private void MakeCopy((AnnotationKind Kind, int Strength) key, RectI area)
    {
        var local = area.Offset(-_frame.Bounds.Left, -_frame.Bounds.Top);
        byte[] pixels = key.Kind switch
        {
            AnnotationKind.Blur => ImageOps.Blur(_frame.Span, _frame.Width, _frame.Height, local, Math.Max(1, key.Strength / 2)),
            AnnotationKind.Mosaic => ImageOps.Pixelate(_frame.Span, _frame.Width, _frame.Height, local, key.Strength),
            _ => _frame.CopyOpaque(area),
        };
        var props = Graphics.OpaqueBitmap;
        ID2D1Bitmap* bitmap;
        fixed (byte* p = pixels)
            _target->CreateBitmap(new D2D_SIZE_U { width = (uint)area.Width, height = (uint)area.Height }, p, (uint)area.Width * 4, &props, &bitmap);
        try
        {
            // The brush lives in the coordinates of the annotations, like everything drawn with it, and keeps the bitmap.
            _copies[key] = (area, (nint)Graphics.BitmapBrush(_target, bitmap, Graphics.Translation(area.Left, area.Top), smooth: false));
        }
        finally
        {
            bitmap->Release();
        }
    }

    /// <summary>Size of a text annotation as it is drawn, for picking it up again.</summary>
    public static (float Width, float Height) MeasureText(Annotation a) => ((float, float))TextSizes.GetValue(a, static a => Measure(a));

    private static (float Width, float Height) Measure(Annotation a)
    {
        if (string.IsNullOrEmpty(a.Text)) return default;
        var format = CreateFormat(a.FontName, a.FontSize, a.Bold, a.Italic);
        IDWriteTextLayout* layout;
        fixed (char* t = a.Text)
            Graphics.DWrite->CreateTextLayout(t, (uint)a.Text.Length, format, 8192, 8192, &layout);
        format->Release();
        if (layout is null) return default;
        layout->GetMetrics(out var metrics);
        layout->Release();
        return (metrics.widthIncludingTrailingWhitespace, metrics.height);
    }

    /// <summary>Draws the annotations, clipped to clip (annotation coordinates).</summary>
    public void Draw(IReadOnlyCollection<Annotation> annotations, RectI clip)
    {
        clip = clip.Intersect(_frame.Bounds);
        if (clip.IsEmpty) return;
        PrepareCopies(annotations, clip);

        var rt = _target;
        var translate = Graphics.Translation(-_origin.X, -_origin.Y);
        rt->SetTransform(&translate);
        var clipRect = Graphics.Rect(clip.Left, clip.Top, clip.Right, clip.Bottom);
        rt->PushAxisAlignedClip(&clipRect, D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);

        (_curves, _curvesBefore) = (_curvesBefore, _curves);
        foreach (var a in annotations) DrawOne(a);
        ReleaseCurves(_curvesBefore);

        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
        rt->PopAxisAlignedClip();
        var identity = Graphics.Identity;
        rt->SetTransform(&identity);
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
                DrawPath(a.Points, brush, width, StyleOf(a));
                break;

            case AnnotationKind.Arrow when a.Points.Count >= 2:
                DrawArrow(a, width);
                break;

            case AnnotationKind.Pen:
                DrawStroke(a, brush, width, StyleOf(a));
                break;

            case AnnotationKind.Marker when AnnotationGeometry.IsStroke(a):
                DrawStroke(a, brush, width, _round);
                break;

            case AnnotationKind.Marker:
            {
                var (l, t, r, b) = a.Box();
                rt->FillRectangle(Graphics.Rect(l, t, r, b), brush);
                break;
            }
            case AnnotationKind.Eraser or AnnotationKind.Mosaic or AnnotationKind.Blur:
            {
                // Without a copy it is out of sight.
                if (CopyOf(a) is not { } key || !_copies.TryGetValue(key, out var copy)) break;
                if (AnnotationGeometry.IsStroke(a))
                {
                    DrawStroke(a, (ID2D1Brush*)copy.Brush, width, _round);
                    break;
                }
                var (l, t, r, b) = a.Box();
                // Whole pixels only, and only where the copy exists.
                var area = RectI.FromEdges((int)MathF.Round(l), (int)MathF.Round(t), (int)MathF.Round(r), (int)MathF.Round(b)).Intersect(copy.Area);
                if (area.IsEmpty) break;
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
                rt->FillRectangle(Graphics.Rect(area.Left, area.Top, area.Right, area.Bottom), (ID2D1Brush*)copy.Brush);
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
                break;
            }
            case AnnotationKind.Text when !string.IsNullOrEmpty(a.Text):
            {
                var format = Format(a.FontName, a.FontSize, a.Bold, a.Italic);
                var origin = a.Points[0];
                fixed (char* text = a.Text)
                {
                    if (a.Outline)
                    {
                        // The letters once more all around, in the colour that stands out against them.
                        _brush->SetColor(Graphics.Color(Brightness(a.Color) > 140 ? 0x000000u : 0xFFFFFFu, a.Opacity));
                        float d = MathF.Max(1f, MathF.Round(a.FontSize / 14f));
                        for (int i = 0; i < 8; i++)
                        {
                            float ox = origin.X + OutlineX[i] * d, oy = origin.Y + OutlineY[i] * d;
                            var around = Graphics.Rect(ox, oy, ox + 8192, oy + 8192);
                            rt->DrawText(text, (uint)a.Text.Length, format, &around, brush,
                                D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
                        }
                        _brush->SetColor(Graphics.Color(a.Color, a.Opacity));
                    }
                    var layoutRect = Graphics.Rect(origin.X, origin.Y, origin.X + 8192, origin.Y + 8192);
                    rt->DrawText(text, (uint)a.Text.Length, format, &layoutRect, brush,
                        D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
                }
                break;
            }
            case AnnotationKind.Number when !string.IsNullOrEmpty(a.Text):
                DrawNumber(a);
                break;
        }
    }

    /// <summary>How light a colour looks, 0 to 255.</summary>
    private static double Brightness(uint rgb) => 0.299 * ((rgb >> 16) & 0xFF) + 0.587 * ((rgb >> 8) & 0xFF) + 0.114 * (rgb & 0xFF);

    private static readonly float[] OutlineX = [-1, 0, 1, -1, 1, -1, 0, 1], OutlineY = [-1, -1, -1, 0, 0, 1, 1, 1];

    /// <summary>A step number: a filled circle with the number in it, white or, on a light circle, black.</summary>
    private void DrawNumber(Annotation a)
    {
        var brush = (ID2D1Brush*)_brush;
        var centre = a.Points[0];
        float radius = AnnotationGeometry.BadgeRadius(a.StrokeWidth);
        var circle = new D2D1_ELLIPSE { point = P(centre), radiusX = radius, radiusY = radius };
        _target->FillEllipse(&circle, brush);

        string text = a.Text!;
        var format = Format(null, MathF.Round(radius * (text.Length > 2 ? 0.85f : 1.15f)), bold: true, italic: false);
        IDWriteTextLayout* layout;
        fixed (char* t = text)
            Graphics.DWrite->CreateTextLayout(t, (uint)text.Length, format, 4096, 4096, &layout);
        if (layout is null) return;
        layout->GetMetrics(out var metrics);
        _brush->SetColor(Graphics.Color(Brightness(a.Color) > 170 ? 0x000000u : 0xFFFFFFu, a.Opacity));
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
        float headLength = MathF.Min(length, width * 4 + 6);
        var brush = (ID2D1Brush*)_brush;
        float ux = dx / length, uy = dy / length;
        var neck = new PointF2(to.X - ux * headLength, to.Y - uy * headLength);

        // The shaft stops at the neck so its cap does not poke through the tip.
        var shaft = a.Points.Take(a.Points.Count - 1);
        DrawPath([.. length > headLength ? shaft.Append(neck) : shaft], brush, width, StyleOf(a));
        if (length < 0.5f) return;

        float headHalf = headLength * 0.45f;
        var head = Path([to, new(neck.X - uy * headHalf, neck.Y + ux * headHalf), new(neck.X + uy * headHalf, neck.Y - ux * headHalf)], closed: true);
        _target->FillGeometry((ID2D1Geometry*)head, brush, null);
        head->Release();
    }

    /// <summary>A freehand stroke, as a curve through its points (spec 02 §2.7).</summary>
    private void DrawStroke(Annotation a, ID2D1Brush* brush, float width, ID2D1StrokeStyle* style)
    {
        if (a.Points.Count == 1)
        {
            // A click without movement leaves a dot.
            var dot = new D2D1_ELLIPSE { point = P(a.Points[0]), radiusX = width / 2, radiusY = width / 2 };
            _target->FillEllipse(&dot, brush);
            return;
        }
        // Two points, as of a marker kept straight with Shift, stay straight.
        if (a.Points.Count < 3)
        {
            DrawPath(a.Points, brush, width, style);
            return;
        }
        if (!_curves.TryGetValue(a, out nint curve))
        {
            // The stroke being drawn still grows.
            if (a.Id == 0 || !_curvesBefore.Remove(a, out curve)) curve = (nint)Curve(a.Points);
            _curves[a] = curve;
        }
        _target->DrawGeometry((ID2D1Geometry*)curve, brush, width, style);
    }

    private void DrawPath(IReadOnlyList<PointF2> points, ID2D1Brush* brush, float width, ID2D1StrokeStyle* style)
    {
        if (points.Count < 2) return;
        var path = Path(points, closed: false);
        _target->DrawGeometry((ID2D1Geometry*)path, brush, width, style);
        path->Release();
    }

    /// <summary>Straight pieces from point to point; closed to be filled, open to be drawn as a line.</summary>
    private static ID2D1PathGeometry* Path(IReadOnlyList<PointF2> points, bool closed)
    {
        var path = Open(points[0], closed, out var sink);
        for (int i = 1; i < points.Count; i++) sink->AddLine(P(points[i]));
        Close(sink, closed);
        return path;
    }

    private static ID2D1PathGeometry* Curve(IReadOnlyList<PointF2> points)
    {
        // The data keeps every point; only the drawing leaves out the jitter of a slow hand.
        var thinned = StrokeSmoothing.Thin(points, 2f);
        var path = Open(thinned[0], false, out var sink);
        foreach (var (control, end) in StrokeSmoothing.Curve(thinned))
        {
            var piece = new D2D1_QUADRATIC_BEZIER_SEGMENT { point1 = P(control), point2 = P(end) };
            sink->AddQuadraticBezier(&piece);
        }
        Close(sink, false);
        return path;
    }

    private static ID2D1PathGeometry* Open(PointF2 start, bool filled, out ID2D1GeometrySink* sink)
    {
        ID2D1PathGeometry* path;
        Graphics.D2D->CreatePathGeometry(&path);
        ID2D1GeometrySink* opened;
        path->Open(&opened);
        opened->BeginFigure(P(start), filled ? D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_FILLED : D2D1_FIGURE_BEGIN.D2D1_FIGURE_BEGIN_HOLLOW);
        sink = opened;
        return path;
    }

    private static void Close(ID2D1GeometrySink* sink, bool closed)
    {
        sink->EndFigure(closed ? D2D1_FIGURE_END.D2D1_FIGURE_END_CLOSED : D2D1_FIGURE_END.D2D1_FIGURE_END_OPEN);
        sink->Close();
        sink->Release();
    }

    private IDWriteTextFormat* Format(string? font, float size, bool bold, bool italic)
    {
        size = MathF.Max(1f, size);
        var key = (font ?? "", size, bold, italic);
        if (!_formats.TryGetValue(key, out nint format))
        {
            format = (nint)CreateFormat(font, size, bold, italic);
            _formats[key] = format;
        }
        return (IDWriteTextFormat*)format;
    }

    private static IDWriteTextFormat* CreateFormat(string? font, float size, bool bold, bool italic)
    {
        IDWriteTextFormat* created = null;
        var weight = bold ? DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_BOLD : DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL;
        var style = italic ? DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_ITALIC : DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL;
        // A font that is not installed is replaced by the system, not refused.
        Graphics.DWrite->CreateTextFormat(string.IsNullOrWhiteSpace(font) ? TextFont : font, null, weight, style,
            DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, MathF.Max(1f, size), "", &created);
        created->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        return created;
    }

    private static D2D_POINT_2F P(PointF2 p) => new() { x = p.X, y = p.Y };

    private void ReleaseCopy((AnnotationKind Kind, int Strength) key)
    {
        if (_copies.Remove(key, out var copy)) ((ID2D1BitmapBrush*)copy.Brush)->Release();
    }

    private static void ReleaseCurves(Dictionary<Annotation, nint> curves)
    {
        foreach (nint curve in curves.Values) ((ID2D1PathGeometry*)curve)->Release();
        curves.Clear();
    }

    public void Dispose()
    {
        foreach (var key in _copies.Keys.ToArray()) ReleaseCopy(key);
        ReleaseCurves(_curves);
        ReleaseCurves(_curvesBefore);
        foreach (nint format in _formats.Values) ((IDWriteTextFormat*)format)->Release();
        _formats.Clear();
        foreach (var style in (nint[])[(nint)_round, (nint)_dashed, (nint)_dotted])
            if (style != 0) ((ID2D1StrokeStyle*)style)->Release();
        _round = _dashed = _dotted = null;
        if (_brush is not null) _brush->Release();
        _brush = null;
    }
}
