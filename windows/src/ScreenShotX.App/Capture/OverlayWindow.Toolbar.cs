using System.Diagnostics;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

// The annotation toolbar (spec 02 §2.6, §2.7) in the Windows 11 look: a floating rounded
// acrylic surface, icons from the system icon font, four groups set off by thin dividers, and a
// second row of compact controls (swatches, a stepper, a slider, toggle chips). Where each
// cell is comes from ToolbarLayout; only the drawing is here.
internal sealed unsafe partial class OverlayWindow
{
    // Glyphs of Segoe Fluent Icons; Segoe MDL2 Assets has the same code points.
    private const string GlyphRectangle = "", GlyphCircle = "", GlyphLine = "", GlyphArrow = "";
    private const string GlyphPencil = "", GlyphHighlighter = "", GlyphFont = "", GlyphEraser = "";
    private const string GlyphUndo = "", GlyphRedo = "", GlyphClose = "", GlyphRecognize = "", GlyphScroll = "";
    private const string GlyphCheck = "", GlyphPin = "", GlyphSave = "", GlyphCopy = "";
    private const string GlyphMinus = "", GlyphPlus = "", GlyphBold = "", GlyphItalic = "";
    private const string GlyphFilled = "", GlyphInk = "";

    // The hues round the "more colours" cell, worked out once.
    private static readonly uint[] HueRing = MakeHueRing(24);
    // Sizes shown on the toolbar, as text, so that drawing them allocates nothing.
    private static readonly string?[] Numbers = new string?[1000];
    // The tooltip last split into its name and its shortcut.
    private (string Text, string Name, string? Detail) _tooltipParts = ("", "", null);

    private void DrawToolbar(RectI selection)
    {
        var editor = _session.Editor;
        if (editor is null || _session.ToolbarLayout is not { } layout || layout.Bar.Intersect(Bounds).IsEmpty)
        {
            _toolbarSince = 0;
            return;
        }

        float scale = _session.MonitorAt(new PointI(layout.Bar.Left, layout.Bar.Top)).Scale;
        // The toolbar fades in and rises into place when it appears.
        if (_toolbarSince == 0) _toolbarSince = Stopwatch.GetTimestamp();
        float shown = Progress(_toolbarSince, Theme.FadeInMilliseconds);
        bool fading = shown < 1f;
        if (fading)
        {
            PushLayer(shown);
            var slide = Graphics.Translation(0, MathF.Round((1 - shown) * Theme.SlideDip * scale));
            _target->SetTransform(&slide);
        }

        var bar = Local(layout.Bar);
        float radius = Theme.OverlayRadiusDip * scale, control = Theme.ControlRadiusDip * scale;
        float hairline = OverlayStyle.Px(Theme.HairlineDip, scale);
        Card(bar, radius, scale, ref _toolbarBackdrop, layout.Bar, true);

        // A line between the two rows.
        bool secondRow = layout.Swatches.Length + layout.Options.Length > 0;
        if (secondRow && layout.Buttons.Length > 0)
        {
            int secondTop = layout.Swatches.Length > 0 ? layout.Swatches[0].Top : layout.Options[0].Top;
            float y = MathF.Round((layout.Buttons[0].Bottom + secondTop) / 2f) - Bounds.Top;
            Fill(Graphics.Rect(bar.left + radius, y, bar.right - radius, y + hairline), 0, Theme.Divider);
        }

        bool pressed = IsKeyDown(VIRTUAL_KEY.VK_LBUTTON);
        float divider = Theme.IconDip * scale;
        for (int i = 0; i < layout.Buttons.Length; i++)
        {
            var button = AnnotationEditor.Buttons[i];
            var box = Local(layout.Buttons[i]);
            var pill = Inset(box, Theme.CellInsetDip * scale);
            bool selected = AnnotationEditor.ToolOf(button) is { } tool && tool == editor.Tool;
            bool hover = i == _session.HoverButton;
            bool enabled = button switch
            {
                ToolbarButton.Undo => editor.Document.CanUndo,
                ToolbarButton.Redo => editor.Document.CanRedo,
                ToolbarButton.Scroll => _session.CanScroll,
                _ => true,
            };

            // Undo and redo, what reads the region, and the ways to end are groups of their own.
            if (button is ToolbarButton.Undo or ToolbarButton.Ocr or ToolbarButton.Cancel)
            {
                float cy = (box.top + box.bottom) / 2;
                Fill(Graphics.Rect(box.left, MathF.Round(cy - divider / 2), box.left + hairline, MathF.Round(cy + divider / 2)), 0, Theme.Divider);
            }

            bool main = enabled && button == _session.MainButton;
            if (main) Fill(pill, control, hover ? Theme.AccentFill.WithAlpha(pressed ? 0.8f : 0.9f) : Theme.AccentFill);
            else if (selected) Fill(pill, control, Theme.SelectedFill);
            if (hover && enabled && !main) Fill(pill, control, pressed ? Theme.PressedFill : Theme.HoverFill);
            if (selected)
            {
                // The mark of the selected tool, as under the selected tab of a Windows 11 window.
                float half = 6 * scale, thick = MathF.Max(2f, MathF.Round(2 * scale)), middle = (box.left + box.right) / 2;
                Fill(Graphics.Rect(middle - half, pill.bottom - thick, middle + half, pill.bottom), thick / 2, Theme.OnSelected);
            }
            var ink = main ? Theme.OnAccent : selected ? Theme.OnSelected : !enabled ? Theme.TextDisabled : hover && pressed ? Theme.TextSecondary : Theme.Text;
            DrawIcon(button, box, scale, ink);
        }

        DrawSecondRow(editor, layout, scale, pressed);

        if (fading)
        {
            var identity = Graphics.Identity;
            _target->SetTransform(&identity);
            _target->PopLayer();
        }
    }

    /// <summary>Tool and action icons from the system icon font; the few it lacks are drawn from simple shapes at the same weight.</summary>
    private void DrawIcon(ToolbarButton button, D2D_RECT_F box, float scale, Ink ink)
    {
        float cx = (box.left + box.right) / 2, cy = (box.top + box.bottom) / 2;
        float size = Theme.IconDip * scale, line = scale;
        string? glyph = button switch
        {
            ToolbarButton.Rectangle => GlyphRectangle,
            ToolbarButton.Ellipse => GlyphCircle,
            ToolbarButton.Arrow => GlyphArrow,
            ToolbarButton.Pen => GlyphPencil,
            ToolbarButton.Marker => GlyphHighlighter,
            ToolbarButton.Text => GlyphFont,
            ToolbarButton.Eraser => GlyphEraser,
            ToolbarButton.Undo => GlyphUndo,
            ToolbarButton.Redo => GlyphRedo,
            ToolbarButton.Cancel => GlyphClose,
            ToolbarButton.Ocr => GlyphRecognize,
            ToolbarButton.Scroll => GlyphScroll,
            ToolbarButton.Pin => _session.IsPinEditing ? GlyphCheck : GlyphPin,
            ToolbarButton.Save => GlyphSave,
            ToolbarButton.Copy => GlyphCopy,
            _ => null,
        };
        if (glyph is not null)
        {
            Glyph(glyph, cx, cy, size, ink);
            return;
        }

        switch (button)
        {
            case ToolbarButton.Line:
                // The font's minus sign, turned: the same stroke as the other icons.
                Glyph(GlyphLine, cx, cy, size, ink, -45);
                break;
            case ToolbarButton.Number:
            {
                Glyph(GlyphCircle, cx, cy, size, ink);
                var one = Text("1", Theme.UiFont, 9f * scale, true, out float w, out float h);
                DrawLayout(one, MathF.Round(cx - w / 2), MathF.Round(cy - h / 2), ink);
                break;
            }
            case ToolbarButton.Mosaic:
            {
                // A square of three by three blocks, every other one filled.
                float side = MathF.Round(13f * scale), l = MathF.Round(cx - side / 2), t = MathF.Round(cy - side / 2);
                float cell = side / 3;
                var outline = Graphics.Rect(l, t, l + side, t + side);
                Stroke(outline, 2 * scale, ink, line);
                for (int j = 0; j < 3; j++)
                for (int i = 0; i < 3; i++)
                    if ((i + j) % 2 == 0)
                        Fill(Graphics.Rect(l + i * cell, t + j * cell, l + (i + 1) * cell, t + (j + 1) * cell), 0, ink);
                break;
            }
            case ToolbarButton.Blur:
                // A sharp core fading out in rings.
                Disc(cx, cy, 2.5f * scale, ink);
                Ring(cx, cy, 4.75f * scale, ink.WithAlpha(0.65f), line);
                Ring(cx, cy, 7f * scale, ink.WithAlpha(0.32f), line);
                break;
        }
    }

    /// <summary>The second row: swatches, then the tool's controls (spec 02 §2.7).</summary>
    private void DrawSecondRow(AnnotationEditor editor, ToolbarLayout layout, float scale, bool pressed)
    {
        float control = Theme.ControlRadiusDip * scale, hairline = OverlayStyle.Px(Theme.HairlineDip, scale);
        float divider = Theme.IconDip * scale;

        for (int i = 0; i < layout.Swatches.Length; i++)
        {
            var box = Local(layout.Swatches[i]);
            float cx = (box.left + box.right) / 2, cy = (box.top + box.bottom) / 2, half = MathF.Round(8f * scale);
            var chip = Graphics.Rect(cx - half, cy - half, cx + half, cy + half);
            uint rgb = AnnotationEditor.Palette[i];
            if (rgb == editor.Color)
            {
                // The colour in use has a ring round it, clear of the swatch.
                float gap = MathF.Round(2.5f * scale);
                Stroke(Inset(chip, -gap - hairline), control + gap, Theme.Text, MathF.Max(1.5f, 1.5f * scale));
            }
            Fill(chip, control, new Ink(rgb));
            Stroke(chip, control, SwatchEdge, hairline);
        }

        var options = editor.Options;
        for (int i = 0; i < layout.Options.Length && i < options.Count; i++)
        {
            var option = options[i];
            var box = Local(layout.Options[i]);
            bool hover = i == _session.HoverOption;

            // The stepper is one control over its three cells.
            if (option == ToolOption.SizeDown && i + 2 < layout.Options.Length)
            {
                var whole = Graphics.Rect(box.left + Theme.CellInsetDip * scale, box.top + Theme.ControlInsetDip * scale,
                    Local(layout.Options[i + 2]).right - Theme.CellInsetDip * scale, box.bottom - Theme.ControlInsetDip * scale);
                Fill(whole, control, Theme.ControlFill);
                Stroke(whole, control, Theme.ControlStroke, hairline);
            }
            // Dividers before the stepper and before the first toggle, when something comes before them.
            if (i > 0 || layout.Swatches.Length > 0)
            {
                bool previousIsToggle = i > 0 && IsToggle(options[i - 1]);
                if (option == ToolOption.SizeDown || (IsToggle(option) && !previousIsToggle))
                {
                    float cy = (box.top + box.bottom) / 2;
                    Fill(Graphics.Rect(box.left, MathF.Round(cy - divider / 2), box.left + hairline, MathF.Round(cy + divider / 2)), 0, Theme.Divider);
                }
            }
            DrawOption(editor, option, layout.Options[i], box, scale, hover, hover && pressed);
        }
    }

    private static bool IsToggle(ToolOption option) => option is ToolOption.LineStyle or ToolOption.Filled or ToolOption.Rounded
        or ToolOption.Mode or ToolOption.Bold or ToolOption.Italic or ToolOption.Outline or ToolOption.Font;

    // The edge of a swatch: enough to tell white from a light surface and black from a dark one.
    private static Ink SwatchEdge => Theme.HighContrast ? Theme.ControlStroke : new Ink(Theme.Dark ? 0xFFFFFFu : 0x000000u, Theme.Dark ? 0.28f : 0.18f);

    /// <summary>One cell of the toolbar's second row after the swatches (spec 02 §2.7).</summary>
    private void DrawOption(AnnotationEditor editor, ToolOption option, RectI cell, D2D_RECT_F box, float scale, bool hover, bool pressed)
    {
        float control = Theme.ControlRadiusDip * scale, line = scale;
        float cx = (box.left + box.right) / 2, cy = (box.top + box.bottom) / 2;
        var style = editor.Style;

        switch (option)
        {
            case ToolOption.MoreColors:
            {
                // The current colour as a disc inside a ring of hues: "any colour".
                if (hover) Fill(Inset(box, Theme.CellInsetDip * scale), control, pressed ? Theme.PressedFill : Theme.HoverFill);
                float ring = 8.5f * scale, width = 2f * scale;
                _brush->SetColor(default);
                for (int k = 0; k < HueRing.Length; k++)
                {
                    float a0 = MathF.Tau * k / HueRing.Length - MathF.PI / 2, a1 = MathF.Tau * (k + 1.15f) / HueRing.Length - MathF.PI / 2;
                    _brush->SetColor(Graphics.Color(HueRing[k]));
                    _target->DrawLine(new D2D_POINT_2F { x = cx + ring * MathF.Cos(a0), y = cy + ring * MathF.Sin(a0) },
                        new D2D_POINT_2F { x = cx + ring * MathF.Cos(a1), y = cy + ring * MathF.Sin(a1) }, (ID2D1Brush*)_brush, width, null);
                }
                Disc(cx, cy, 5.5f * scale, new Ink(style.Color));
                Ring(cx, cy, 5.5f * scale, SwatchEdge, line);
                return;
            }
            case ToolOption.SizeDown or ToolOption.SizeUp:
                if (hover) Fill(Inset(box, (Theme.ControlInsetDip + 2) * scale), control, pressed ? Theme.PressedFill : Theme.HoverFill);
                Glyph(option == ToolOption.SizeDown ? GlyphMinus : GlyphPlus, cx, cy, Theme.SmallIconDip * scale, pressed ? Theme.TextSecondary : Theme.Text);
                return;
            case ToolOption.SizeValue:
            {
                var value = Text(Number(editor.StrokeDip), Theme.UiFont, OverlayStyle.LabelFontDip * scale, true, out float w, out float h);
                DrawLayout(value, MathF.Round(cx - w / 2), MathF.Round(cy - h / 2), Theme.Text);
                return;
            }
            case ToolOption.Opacity:
            {
                // A Windows 11 slider: a thin track, filled in the accent colour up to the thumb.
                var (trackLeft, trackRight) = AnnotationEditor.OpacityTrack(cell);
                float left = trackLeft - Bounds.Left, right = trackRight - Bounds.Left;
                float knob = left + (right - left) * style.Opacity, half = MathF.Max(1f, 2f * scale);
                Fill(Graphics.Rect(left, cy - half, right, cy + half), half, Theme.TrackFill);
                Fill(Graphics.Rect(left, cy - half, knob, cy + half), half, Theme.AccentFill);
                float outer = 8f * scale, inner = (pressed ? 4.5f : hover ? 6f : 5f) * scale;
                Disc(knob, cy, outer, Theme.ThumbFill);
                Ring(knob, cy, outer - line / 2, Theme.ControlStroke with { Alpha = MathF.Max(0.16f, Theme.ControlStroke.Alpha) }, line);
                Disc(knob, cy, inner, Theme.AccentFill);
                return;
            }
        }

        // The rest are toggles, marked like a selected tool while they are on.
        bool on = option switch
        {
            ToolOption.Filled => style.Filled,
            ToolOption.Rounded => style.CornerRadius > 0,
            ToolOption.LineStyle => style.Line != LineStyle.Solid,
            ToolOption.Bold => style.Bold,
            ToolOption.Italic => style.Italic,
            ToolOption.Outline => style.Outline,
            ToolOption.Font => style.FontName is not null,
            _ => false,
        };
        var chip = Inset(box, Theme.ControlInsetDip * scale);
        if (on) Fill(chip, control, Theme.SelectedFill);
        if (hover) Fill(chip, control, pressed ? Theme.PressedFill : Theme.HoverFill);
        var ink = on ? Theme.OnSelected : pressed ? Theme.TextSecondary : Theme.Text;
        float icon = Theme.IconDip * scale;

        switch (option)
        {
            case ToolOption.LineStyle:
            {
                // A sample of the line as it will be drawn.
                float length = MathF.Round(14f * scale), l = MathF.Round(cx - length / 2), weight = MathF.Max(1f, MathF.Round(1.5f * scale));
                float y = MathF.Round(cy - weight / 2);
                int pieces = style.Line switch { LineStyle.Dashed => 3, LineStyle.Dotted => 5, _ => 1 };
                float piece = style.Line switch { LineStyle.Dashed => MathF.Round(length / 4.2f), LineStyle.Dotted => weight, _ => length };
                for (int i = 0; i < pieces; i++)
                {
                    float x = pieces == 1 ? l : MathF.Round(l + i * (length - piece) / (pieces - 1));
                    Fill(Graphics.Rect(x, y, x + piece, y + weight), 0, ink);
                }
                break;
            }
            case ToolOption.Filled:
                Glyph(GlyphFilled, cx, cy, icon, ink);
                break;
            case ToolOption.Rounded:
            {
                float w = MathF.Round(14f * scale), h = MathF.Round(11f * scale);
                var shape = Graphics.Rect(MathF.Round(cx - w / 2), MathF.Round(cy - h / 2), MathF.Round(cx - w / 2) + w, MathF.Round(cy - h / 2) + h);
                Stroke(shape, 4f * scale, ink, line);
                break;
            }
            case ToolOption.Mode:
                if (editor.ToolIsStroke) Glyph(GlyphInk, cx, cy, icon, ink);
                else
                {
                    // A box drawn with a dashed line: what a press draws now.
                    float w = MathF.Round(14f * scale), h = MathF.Round(11f * scale);
                    var shape = Graphics.Rect(MathF.Round(cx - w / 2) + 0.5f, MathF.Round(cy - h / 2) + 0.5f, MathF.Round(cx - w / 2) + w - 0.5f, MathF.Round(cy - h / 2) + h - 0.5f);
                    _brush->SetColor(ink.D2D);
                    _target->DrawRectangle(shape, (ID2D1Brush*)_brush, line, Dash);
                }
                break;
            case ToolOption.Bold:
                Glyph(GlyphBold, cx, cy, icon, ink);
                break;
            case ToolOption.Italic:
                Glyph(GlyphItalic, cx, cy, icon, ink);
                break;
            case ToolOption.Font:
                Glyph(GlyphFont, cx, cy, icon, ink);
                break;
            case ToolOption.Outline:
            {
                // An outlined letter: a letter inside a rounded square.
                var letter = Text("A", Theme.UiFont, 11f * scale, true, out float w, out float h);
                DrawLayout(letter, MathF.Round(cx - w / 2), MathF.Round(cy - h / 2), ink);
                float side = MathF.Round(15f * scale);
                Stroke(Graphics.Rect(MathF.Round(cx - side / 2), MathF.Round(cy - side / 2), MathF.Round(cx - side / 2) + side, MathF.Round(cy - side / 2) + side), 3f * scale, ink, line);
                break;
            }
        }
    }

    /// <summary>
    /// The label of the toolbar button the pointer rests on (spec 02 §2.7), as a Windows 11
    /// tooltip: rounded, with a shadow, the name in the text colour and the shortcut after it in
    /// the secondary colour. Drawn by the window the toolbar is on; fades in.
    /// </summary>
    private void DrawTooltip()
    {
        if (_session.TooltipText is not { } text || _session.ToolbarLayout is not { } layout || !Bounds.Contains(new PointI(layout.Bar.Left, layout.Bar.Top)))
        {
            _tooltipSince = 0;
            return;
        }
        int button = _session.HoverButton, option = _session.HoverOption;
        RectI anchor;
        if (button >= 0 && button < layout.Buttons.Length) anchor = layout.Buttons[button];
        else if (option >= 0 && option < layout.Options.Length) anchor = layout.Options[option];
        else return;

        float scale = Monitor.Scale;
        var (name, detail) = TooltipParts(text);
        float font = OverlayStyle.LabelFontDip * scale;
        var first = Text(name, Theme.UiFont, font, false, out float nameW, out float th);
        float detailW = 0, gap = OverlayStyle.Px(8f, scale);
        IDWriteTextLayout* second = null;
        if (detail is not null) second = Text(detail, Theme.UiFont, font, false, out detailW, out _);
        float tw = nameW + (second is null ? 0 : gap + detailW);

        int padX = OverlayStyle.Px(9f, scale), padY = OverlayStyle.Px(5f, scale);
        var place = TooltipPlacement.Place(anchor, layout.Bar, (int)tw + padX * 2, (int)th + padY * 2, OverlayStyle.Px(6f, scale), Bounds);
        float x = place.Left - Bounds.Left, y = place.Top - Bounds.Top;

        if (_tooltipSince == 0) _tooltipSince = Stopwatch.GetTimestamp();
        float shown = Progress(_tooltipSince, Theme.TooltipFadeMilliseconds);
        if (shown < 1f) PushLayer(shown);
        var box = Graphics.Rect(x, y, x + place.Width, y + place.Height);
        float radius = Theme.ControlRadiusDip * scale;
        Elevate(box, radius, scale, 0.7f);
        Fill(box, radius, Theme.Surface with { Alpha = 1f });
        Stroke(box, radius, Theme.SurfaceStroke, OverlayStyle.Px(Theme.HairlineDip, scale));
        DrawLayout(first, x + padX, y + padY, Theme.Text);
        if (second is not null) DrawLayout(second, x + padX + nameW + gap, y + padY, Theme.TextSecondary);
        if (shown < 1f) _target->PopLayer();
    }

    // A tooltip's name and the shortcut in brackets after it, with any rest joined to the shortcut:
    // "Save (Ctrl+S) · Shift+click: quick save" is "Save" and "Ctrl+S · Shift+click: quick save".
    // Full-width brackets, as in the Chinese strings, count the same as ASCII ones.
    private (string Name, string? Detail) TooltipParts(string text)
    {
        if (_tooltipParts.Text == text) return (_tooltipParts.Name, _tooltipParts.Detail);
        int open = text.IndexOfAny(['（', '(']);
        char closing = open >= 0 && text[open] == '(' ? ')' : '）';
        int close = open > 0 ? text.IndexOf(closing, open) : -1;
        (string, string?) parts = open <= 0 || close < 0
            ? (text, null)
            : (text[..open].TrimEnd(), (text[(open + 1)..close] + text[(close + 1)..]).Trim());
        _tooltipParts = (text, parts.Item1, parts.Item2);
        return parts;
    }

    private static string Number(float value)
    {
        int n = Math.Clamp((int)MathF.Round(value), 0, Numbers.Length - 1);
        return Numbers[n] ??= n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    private static uint[] MakeHueRing(int count)
    {
        var hues = new uint[count];
        for (int i = 0; i < count; i++)
        {
            float h = i * 6f / count, x = 1 - MathF.Abs(h % 2 - 1);
            (float r, float g, float b) = (int)h switch
            {
                0 => (1f, x, 0f),
                1 => (x, 1f, 0f),
                2 => (0f, 1f, x),
                3 => (0f, x, 1f),
                4 => (x, 0f, 1f),
                _ => (1f, 0f, x),
            };
            // Slightly softened, as the system colour picker's wheel.
            hues[i] = ((uint)(40 + r * 200) << 16) | ((uint)(40 + g * 200) << 8) | (uint)(40 + b * 200);
        }
        return hues;
    }
}
