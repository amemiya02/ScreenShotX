using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;

namespace ScreenShotX.App.Capture;

// What the capture window draws on top of the picture besides the selection: the key hints,
// the cross lines, short notices, the handles of an annotation that is picked up, and the
// option cells of the toolbar's second row.
internal sealed unsafe partial class OverlayWindow
{
    /// <summary>Full-screen lines through the pointer, to line things up by (spec 01 §1.6). Never part of the picture.</summary>
    private void DrawCrossLines()
    {
        if (!_session.CrossLines) return;
        var cursor = _session.Cursor;
        float line = OverlayStyle.Px(1f, Monitor.Scale);
        var brush = (ID2D1Brush*)_brush;
        _brush->SetColor(Graphics.Color(OverlayStyle.AccentRgb, OverlayStyle.CrossLineAlpha));
        // Each window draws its part: the lines run across every screen they reach.
        if (cursor.Y >= Bounds.Top && cursor.Y < Bounds.Bottom)
            _target->FillRectangle(Graphics.Rect(0, cursor.Y - Bounds.Top, Bounds.Width, cursor.Y - Bounds.Top + line), brush);
        if (cursor.X >= Bounds.Left && cursor.X < Bounds.Right)
            _target->FillRectangle(Graphics.Rect(cursor.X - Bounds.Left, 0, cursor.X - Bounds.Left + line, Bounds.Height), brush);
    }

    /// <summary>
    /// The key hints (spec 01 §1.4, §1.13): on the screen the pointer is on, bottom-left unless
    /// that would cover the size label, the toolbar or the pointer; then another corner.
    /// </summary>
    private void DrawKeyTips()
    {
        var cursor = _session.Cursor;
        if (!Bounds.Contains(cursor)) return;
        var rows = _session.KeyTipsVisible ? _session.KeyTipRows() : [];
        if (rows.Count == 0)
        {
            _session.KeyTips = null;
            return;
        }

        float scale = Monitor.Scale;
        float font = OverlayStyle.TipFontDip * scale;
        int pad = OverlayStyle.Px(OverlayStyle.TipPadDip, scale), keyPad = OverlayStyle.Px(OverlayStyle.TipKeyPadDip, scale);
        int rowGap = OverlayStyle.Px(OverlayStyle.TipRowGapDip, scale), columnGap = OverlayStyle.Px(OverlayStyle.TipColumnGapDip, scale);

        var keys = new nint[rows.Count];
        var texts = new nint[rows.Count];
        var keyWidths = new float[rows.Count];
        float keyColumn = 0, textColumn = 0, rowHeight = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            keys[i] = (nint)Layout(rows[i].Keys, OverlayStyle.UiFont, font, out keyWidths[i], out float kh);
            texts[i] = (nint)Layout(rows[i].Text, AnnotationRenderer.TextFont, font, out float tw, out float th);
            keyColumn = MathF.Max(keyColumn, keyWidths[i] + keyPad * 2);
            textColumn = MathF.Max(textColumn, tw);
            rowHeight = MathF.Max(rowHeight, MathF.Max(kh, th) + keyPad);
        }
        int width = (int)(pad * 2 + keyColumn + columnGap + textColumn);
        int height = (int)(pad * 2 + rows.Count * rowHeight + (rows.Count - 1) * rowGap);

        var avoid = new List<RectI>(3);
        if (_session.SizeLabel is { } label) avoid.Add(label);
        if (_session.ToolbarLayout is { } toolbar) avoid.Add(toolbar.Bar);
        // The pointer, and the magnifier hanging off it when it is up.
        int reach = OverlayStyle.Px(24f, scale);
        int magnifierWidth = OverlayStyle.Px(OverlayStyle.MagnifierCellDip, scale) * OverlayStyle.MagnifierColumns + OverlayStyle.Px(OverlayStyle.MagnifierOffsetXDip, scale) + reach;
        int magnifierHeight = OverlayStyle.Px(OverlayStyle.MagnifierCellDip, scale) * OverlayStyle.MagnifierRows + OverlayStyle.Px(OverlayStyle.MagnifierInfoHeightDip + OverlayStyle.MagnifierOffsetYDip, scale) + reach;
        avoid.Add(_session.MagnifierVisible
            ? RectI.FromEdges(cursor.X - magnifierWidth, cursor.Y - magnifierHeight, cursor.X + magnifierWidth, cursor.Y + magnifierHeight)
            : RectI.FromEdges(cursor.X - reach, cursor.Y - reach, cursor.X + reach, cursor.Y + reach));

        var place = PanelPlacement.Place(Bounds, width, height, OverlayStyle.Px(OverlayStyle.TipMarginDip, scale), avoid);
        _session.KeyTips = place;

        var brush = (ID2D1Brush*)_brush;
        float x = place.Left - Bounds.Left, y = place.Top - Bounds.Top;
        _brush->SetColor(Graphics.Color(OverlayStyle.PanelBackRgb, OverlayStyle.PanelBackAlpha));
        _target->FillRectangle(Graphics.Rect(x, y, x + width, y + height), brush);
        for (int i = 0; i < rows.Count; i++)
        {
            float top = y + pad + i * (rowHeight + rowGap);
            var key = (IDWriteTextLayout*)keys[i];
            var text = (IDWriteTextLayout*)texts[i];
            key->GetMetrics(out var keyMetrics);
            text->GetMetrics(out var textMetrics);
            _brush->SetColor(Graphics.Color(OverlayStyle.PanelTextRgb, OverlayStyle.TipKeyBackAlpha));
            _target->FillRectangle(Graphics.Rect(x + pad, top, x + pad + keyWidths[i] + keyPad * 2, top + rowHeight), brush);
            _brush->SetColor(Graphics.Color(OverlayStyle.PanelTextRgb));
            _target->DrawTextLayout(new D2D_POINT_2F { x = x + pad + keyPad, y = top + (rowHeight - keyMetrics.height) / 2 }, key, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            _target->DrawTextLayout(new D2D_POINT_2F { x = x + pad + keyColumn + columnGap, y = top + (rowHeight - textMetrics.height) / 2 }, text, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            key->Release();
            text->Release();
        }
    }

    /// <summary>A short notice near the top of the screen the pointer is on.</summary>
    private void DrawMessage()
    {
        if (_session.Message is not { } message || !Bounds.Contains(_session.Cursor)) return;
        float scale = Monitor.Scale;
        var layout = Layout(message, AnnotationRenderer.TextFont, OverlayStyle.NoticeFontDip * scale, out float tw, out float th);
        float padX = OverlayStyle.Px(14f, scale), padY = OverlayStyle.Px(8f, scale);
        float x = MathF.Round((Bounds.Width - tw) / 2 - padX), y = MathF.Round(Bounds.Height * 0.12f);
        var brush = (ID2D1Brush*)_brush;
        _brush->SetColor(Graphics.Color(OverlayStyle.PanelBackRgb, OverlayStyle.PanelBackAlpha));
        _target->FillRectangle(Graphics.Rect(x, y, x + tw + padX * 2, y + th + padY * 2), brush);
        _brush->SetColor(Graphics.Color(OverlayStyle.PanelTextRgb));
        _target->DrawTextLayout(new D2D_POINT_2F { x = x + padX, y = y + padY }, layout, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
        layout->Release();
    }

    /// <summary>The frame and handles of the annotation that is picked up (spec 02 §2.5). On screen only.</summary>
    private void DrawPickedUp(Annotation a)
    {
        float scale = Monitor.Scale;
        float line = OverlayStyle.Px(1f, scale), half = OverlayStyle.Px(3f, scale);
        var brush = (ID2D1Brush*)_brush;
        float ox = Bounds.Left, oy = Bounds.Top;

        // A rectangle's own outline is its frame; one drawn over it would hide its colour.
        if (a.Kind is not (AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Rectangle))
        {
            var (l, t, r, b) = AnnotationGeometry.Bounds(a, AnnotationEditor.TextSize(a));
            float grow = a.Kind is AnnotationKind.Text or AnnotationKind.Number ? half : 0;
            _brush->SetColor(Graphics.Color(OverlayStyle.AccentRgb, 0.9f));
            _target->DrawRectangle(Graphics.Rect(MathF.Round(l - grow - ox) + 0.5f, MathF.Round(t - grow - oy) + 0.5f, MathF.Round(r + grow - ox) - 0.5f, MathF.Round(b + grow - oy) - 0.5f), brush, line, null);
        }
        foreach (var (_, at) in AnnotationGeometry.Grips(a))
        {
            float x = MathF.Round(at.X - ox), y = MathF.Round(at.Y - oy);
            _brush->SetColor(Graphics.Color(OverlayStyle.AccentRgb));
            _target->FillRectangle(Graphics.Rect(x - half - line, y - half - line, x + half + line, y + half + line), brush);
            _brush->SetColor(Graphics.Color(OverlayStyle.HandleOutlineRgb));
            _target->FillRectangle(Graphics.Rect(x - half, y - half, x + half, y + half), brush);
        }
    }

    /// <summary>One cell of the toolbar's second row after the swatches (spec 02 §2.7).</summary>
    private void DrawOption(AnnotationEditor editor, ToolOption option, D2D_RECT_F box, float line, float scale)
    {
        var rt = _target;
        var brush = (ID2D1Brush*)_brush;
        float side = box.right - box.left, inset = side * 0.26f;
        float l = box.left + inset, t = box.top + inset, r = box.right - inset, b = box.bottom - inset;
        float cx = (box.left + box.right) / 2, cy = (box.top + box.bottom) / 2;
        var style = editor.Style;

        bool on = option switch
        {
            ToolOption.Filled => style.Filled,
            ToolOption.Rounded => style.CornerRadius > 0,
            ToolOption.LineStyle => style.Line != LineStyle.Solid,
            _ => false,
        };
        if (on)
        {
            _brush->SetColor(Graphics.Color(OverlayStyle.AccentRgb));
            rt->FillRectangle(box, brush);
        }
        _brush->SetColor(Graphics.Color(0xFFFFFF));

        switch (option)
        {
            case ToolOption.MoreColors:
            {
                // The current colour as a disc: round, to tell it from the square presets.
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
                float radius = side * 0.3f;
                rt->FillEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = radius + line, radiusY = radius + line }, brush);
                _brush->SetColor(Graphics.Color(style.Color));
                rt->FillEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = radius, radiusY = radius }, brush);
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
                break;
            }
            case ToolOption.SizeDown or ToolOption.SizeUp or ToolOption.SizeValue:
            {
                string text = option switch { ToolOption.SizeDown => "−", ToolOption.SizeUp => "+", _ => $"{editor.StrokeDip:0}" };
                float size = (option == ToolOption.SizeValue ? OverlayStyle.LabelFontDip : OverlayStyle.LabelFontDip * 1.35f) * scale;
                var layout = Layout(text, OverlayStyle.UiFont, size, out _, out _);
                layout->GetMetrics(out var metrics);
                rt->DrawTextLayout(new D2D_POINT_2F { x = cx - metrics.width / 2, y = cy - metrics.height / 2 }, layout, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
                layout->Release();
                break;
            }
            case ToolOption.LineStyle:
            {
                // A sample of the line as it will be drawn.
                float y = MathF.Round(cy - line / 2), length = r - l;
                int pieces = style.Line switch { LineStyle.Dashed => 3, LineStyle.Dotted => 5, _ => 1 };
                float piece = style.Line switch { LineStyle.Dashed => length / 4.2f, LineStyle.Dotted => line, _ => length };
                for (int i = 0; i < pieces; i++)
                {
                    float x = pieces == 1 ? l : l + i * (length - piece) / (pieces - 1);
                    rt->FillRectangle(Graphics.Rect(MathF.Round(x), y, MathF.Round(x + piece), y + MathF.Max(1f, MathF.Round(line))), brush);
                }
                break;
            }
            case ToolOption.Filled:
                if (style.Filled) rt->FillRectangle(Graphics.Rect(l, t, r, b), brush);
                else
                {
                    rt->DrawRectangle(Graphics.Rect(l, t, r, b), brush, line, null);
                    rt->FillRectangle(Graphics.Rect(l + (r - l) * 0.3f, t + (b - t) * 0.3f, r - (r - l) * 0.3f, b - (b - t) * 0.3f), brush);
                }
                break;
            case ToolOption.Rounded:
            {
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
                var rounded = new D2D1_ROUNDED_RECT { rect = Graphics.Rect(l, t + inset * 0.2f, r, b - inset * 0.2f), radiusX = side * 0.16f, radiusY = side * 0.16f };
                rt->DrawRoundedRectangle(&rounded, brush, line, null);
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
                break;
            }
        }
    }
}
