using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;

namespace ScreenShotX.App.Capture;

// What the capture window draws on top of the picture besides the selection and the toolbar:
// the key hints, the cross lines, short notices and the handles of an annotation that is picked up.
internal sealed unsafe partial class OverlayWindow
{
    // Reused from frame to frame by the key hints.
    private readonly List<RectI> _avoid = new(3);
    private float[] _tipKeyWidths = new float[16];
    private float[] _tipTextWidths = new float[16];

    /// <summary>Full-screen lines through the pointer, to line things up by (spec 01 §1.6). Never part of the picture.</summary>
    private void DrawCrossLines()
    {
        if (!_session.CrossLines) return;
        var cursor = _session.Cursor;
        float line = OverlayStyle.Px(1f, Monitor.Scale);
        var brush = (ID2D1Brush*)_brush;
        _brush->SetColor(Graphics.Color(Theme.Accent, OverlayStyle.CrossLineAlpha));
        // Each window draws its part: the lines run across every screen they reach.
        if (cursor.Y >= Bounds.Top && cursor.Y < Bounds.Bottom)
            _target->FillRectangle(Graphics.Rect(0, cursor.Y - Bounds.Top, Bounds.Width, cursor.Y - Bounds.Top + line), brush);
        if (cursor.X >= Bounds.Left && cursor.X < Bounds.Right)
            _target->FillRectangle(Graphics.Rect(cursor.X - Bounds.Left, 0, cursor.X - Bounds.Left + line, Bounds.Height), brush);
    }

    /// <summary>
    /// The key hints (spec 01 §1.4, §1.13): on the screen the pointer is on, bottom-left unless
    /// that would cover the size label, the toolbar or the pointer; then another corner. A
    /// rounded acrylic card; the keys as key caps, what they do in the secondary colour.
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
        int keyPadY = OverlayStyle.Px(2f, scale);

        if (_tipKeyWidths.Length < rows.Count)
        {
            _tipKeyWidths = new float[rows.Count];
            _tipTextWidths = new float[rows.Count];
        }
        float keyColumn = 0, textColumn = 0, rowHeight = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            Text(rows[i].Keys, Theme.UiFont, font, false, out _tipKeyWidths[i], out float kh);
            Text(rows[i].Text, Theme.UiFont, font, false, out _tipTextWidths[i], out float th);
            keyColumn = MathF.Max(keyColumn, _tipKeyWidths[i] + keyPad * 2);
            textColumn = MathF.Max(textColumn, _tipTextWidths[i]);
            rowHeight = MathF.Max(rowHeight, MathF.Max(kh, th) + keyPadY * 2);
        }
        int width = (int)(pad * 2 + keyColumn + columnGap + textColumn);
        int height = (int)(pad * 2 + rows.Count * rowHeight + (rows.Count - 1) * rowGap);

        var avoid = _avoid;
        avoid.Clear();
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

        float x = place.Left - Bounds.Left, y = place.Top - Bounds.Top;
        float radius = Theme.OverlayRadiusDip * scale, keyRadius = Theme.ControlRadiusDip * scale;
        float hairline = OverlayStyle.Px(Theme.HairlineDip, scale);
        Card(Graphics.Rect(x, y, x + width, y + height), radius, scale, ref _tipsBackdrop, place, true);
        for (int i = 0; i < rows.Count; i++)
        {
            float top = y + pad + i * (rowHeight + rowGap);
            var key = Text(rows[i].Keys, Theme.UiFont, font, false, out _, out float kh);
            var text = Text(rows[i].Text, Theme.UiFont, font, false, out _, out float th);
            var cap = Graphics.Rect(x + pad, top, x + pad + _tipKeyWidths[i] + keyPad * 2, top + rowHeight);
            Fill(cap, keyRadius, Theme.ControlFill);
            Stroke(cap, keyRadius, Theme.ControlStroke, hairline);
            // A key cap is a little heavier at the bottom, as a real one.
            Fill(Graphics.Rect(cap.left + keyRadius, cap.bottom - hairline, cap.right - keyRadius, cap.bottom), 0, Theme.ControlStroke);
            DrawLayout(key, x + pad + keyPad, MathF.Round(top + (rowHeight - kh) / 2), Theme.Text);
            DrawLayout(text, x + pad + keyColumn + columnGap, MathF.Round(top + (rowHeight - th) / 2), Theme.TextSecondary);
        }
    }

    /// <summary>A short notice near the top of the screen the pointer is on, as a rounded card.</summary>
    private void DrawMessage()
    {
        if (_session.Message is not { } message || !Bounds.Contains(_session.Cursor)) return;
        float scale = Monitor.Scale;
        var layout = Text(message, Theme.UiFont, OverlayStyle.NoticeFontDip * scale, false, out float tw, out float th);
        float padX = OverlayStyle.Px(16f, scale), padY = OverlayStyle.Px(10f, scale);
        float x = MathF.Round((Bounds.Width - tw) / 2 - padX), y = MathF.Round(Bounds.Height * 0.12f);
        Card(Graphics.Rect(x, y, x + tw + padX * 2, y + th + padY * 2), Theme.OverlayRadiusDip * scale, scale);
        DrawLayout(layout, x + padX, y + padY, Theme.Text);
    }

    /// <summary>The frame and handles of the annotation that is picked up (spec 02 §2.5). On screen only.</summary>
    private void DrawPickedUp(Annotation a)
    {
        float scale = Monitor.Scale;
        float line = OverlayStyle.Px(1f, scale), half = OverlayStyle.Px(3f, scale);
        var brush = (ID2D1Brush*)_brush;
        float ox = Bounds.Left, oy = Bounds.Top;

        // A rectangle's own outline is its frame; one drawn over it would hide its colour.
        if (a.Kind is not (AnnotationKind.Line or AnnotationKind.Arrow or AnnotationKind.Rectangle) || (a.Kind is AnnotationKind.Line or AnnotationKind.Arrow && a.Points.Count > 2))
        {
            var (l, t, r, b) = AnnotationGeometry.Bounds(a, AnnotationRenderer.MeasureText(a));
            // Around a stroke or a polyline, clear of the line itself.
            float grow = a.Kind is AnnotationKind.Text or AnnotationKind.Number ? half
                : AnnotationGeometry.IsStroke(a) || a.Kind is AnnotationKind.Line or AnnotationKind.Arrow ? a.StrokeWidth / 2 + half : 0;
            _brush->SetColor(Graphics.Color(Theme.Accent, 0.9f));
            _target->DrawRectangle(Graphics.Rect(MathF.Round(l - grow - ox) + 0.5f, MathF.Round(t - grow - oy) + 0.5f, MathF.Round(r + grow - ox) - 0.5f, MathF.Round(b + grow - oy) - 0.5f), brush, line, null);
        }
        // Round grips like the selection's handles, a size smaller.
        _target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        float radius = half + line, ring = OverlayStyle.HandleRingDip * scale;
        var accent = new Ink(Theme.Accent);
        foreach (var (_, at) in AnnotationGeometry.Grips(a))
        {
            float x = MathF.Round(at.X - ox), y = MathF.Round(at.Y - oy);
            Disc(x, y, radius + scale, new Ink(0x000000, Theme.HighContrast ? 0 : 0.22f));
            Disc(x, y, radius, accent);
            Disc(x, y, radius - ring, new Ink(OverlayStyle.HandleOutlineRgb));
        }
        _target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
    }
}
