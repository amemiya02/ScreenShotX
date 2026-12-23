using ScreenShotX.App.Capture;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Turns text into an image so it can be pinned (spec 03 §3.2): plain text, and rich text (what
/// <see cref="HtmlSubset"/> read from copied HTML). One DirectWrite layout holds the whole text;
/// every run sets its weight, style, size, family and colour on its range. Font size, margin and
/// the width at which lines are wrapped come from the settings (spec 05 §5.5).
/// </summary>
internal static unsafe class TextImage
{
    private const string Font = AnnotationRenderer.TextFont;
    private const uint PaperRgb = 0xFFFFFF, InkRgb = 0x202020, InkOnDarkRgb = 0xE6E6E6;

    /// <summary>A picture of text is no taller than this, margins apart (spec 03 §3.2).</summary>
    public const int MaxHeight = 16000;

    /// <summary>
    /// How much of a text the tallest picture can show at the very most. What comes after is not
    /// laid out: for megabytes that can take minutes, only for the result to be cut off.
    /// </summary>
    /// <param name="fontSize">Of the smallest text in it. A line is at least as high, and a character at least a quarter as wide.</param>
    public static int LengthShown(string text, double fontSize, int maxWidth)
    {
        int perLine = (int)(maxWidth * 4 / fontSize) + 1, at = 0;
        for (int lines = (int)(MaxHeight / fontSize) + 1; lines > 0 && at < text.Length; lines--)
        {
            int most = Math.Min(perLine, text.Length - at), end = text.IndexOf('\n', at, most);
            at = end < 0 ? at + most : end + 1;
        }
        return at;
    }

    /// <summary>Plain text; blank space at its ends is left out of the picture. Null when nothing else is in it.</summary>
    public static byte[]? Render(string text, float scale, out int width, out int height) =>
        Render(new RichText { Text = text.Trim() }, scale, out width, out height);

    /// <summary>Returns a top-down opaque BGRA image, or null when there is no text.</summary>
    public static byte[]? Render(RichText rich, float scale, out int width, out int height)
    {
        width = height = 0;
        string text = rich.Text;
        if (text.Length == 0) return null;

        var settings = AppSettings.Current;
        int margin = (int)MathF.Round(settings.TextPinMargin * scale);
        int maxWidth = Math.Max(16, (int)MathF.Round(settings.TextPinMaxWidth * scale));
        uint paper = rich.PageBackground ?? PaperRgb;
        double smallest = rich.Spans.Select(s => s.Style.FontSize).Where(s => s > 0).Append(settings.TextPinFontSize).Min();
        int length = LengthShown(text, smallest * scale, maxWidth);
        var spans = rich.Spans.TakeWhile(s => s.Start < length).ToList();
        // Text without a colour of its own must stay readable on a dark page.
        uint ink = Luma(paper) < 128 ? InkOnDarkRgb : InkRgb;

        IDWriteTextFormat* format = null;
        IDWriteTextLayout* layout = null;
        ID2D1DCRenderTarget* target = null;
        var brushes = new Dictionary<uint, nint>();
        try
        {
            Graphics.DWrite->CreateTextFormat(Font, null,
                DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
                DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, settings.TextPinFontSize * scale, "", &format);
            Graphics.DWrite->CreateTextLayout(text, (uint)length, format, maxWidth, MaxHeight, &layout);

            foreach (var span in spans)
            {
                var range = new DWRITE_TEXT_RANGE { startPosition = (uint)span.Start, length = (uint)span.Length };
                var style = span.Style;
                if (style.Bold) layout->SetFontWeight(DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_BOLD, range);
                if (style.Italic) layout->SetFontStyle(DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_ITALIC, range);
                if (style.Underline) layout->SetUnderline(true, range);
                if (style.Strike) layout->SetStrikethrough(true, range);
                if (style.FontSize > 0) layout->SetFontSize((float)(style.FontSize * scale), range);
                if (style.FontFamily is { Length: > 0 } family) layout->SetFontFamilyName(family, range);
            }

            layout->GetMetrics(out var metrics);
            width = Math.Clamp((int)MathF.Ceiling(metrics.widthIncludingTrailingWhitespace), 1, maxWidth) + margin * 2;
            height = Math.Clamp((int)MathF.Ceiling(metrics.height), 1, MaxHeight) + margin * 2;
            if (metrics.height > MaxHeight || length < text.Length) PinHint.Show(Strings.HintTextCut);

            using var frame = Frame.Create(new RectI(0, 0, width, height));
            var props = new D2D1_RENDER_TARGET_PROPERTIES
            {
                // One picture is not worth a graphics device, and none can draw as high as this may be.
                type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_SOFTWARE,
                pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_IGNORE },
                dpiX = 96,
                dpiY = 96,
            };
            Graphics.D2D->CreateDCRenderTarget(&props, &target);
            var area = new RECT { right = width, bottom = height };
            target->BindDC(frame.DC, &area);
            var rt = (ID2D1RenderTarget*)target;

            ID2D1SolidColorBrush* Brush(uint rgb)
            {
                if (brushes.TryGetValue(rgb, out nint existing)) return (ID2D1SolidColorBrush*)existing;
                ID2D1SolidColorBrush* created;
                rt->CreateSolidColorBrush(Graphics.Color(rgb), null, &created);
                brushes[rgb] = (nint)created;
                return created;
            }

            rt->BeginDraw();
            var paperColor = Graphics.Color(paper);
            rt->Clear(&paperColor);

            // Backgrounds first, then the text over them.
            var boxes = new DWRITE_HIT_TEST_METRICS[16];
            foreach (var span in spans)
            {
                var range = new DWRITE_TEXT_RANGE { startPosition = (uint)span.Start, length = (uint)span.Length };
                if (span.Style.Color is { } color)
                    layout->SetDrawingEffect((Windows.Win32.System.Com.IUnknown*)Brush(color), range);
                if (span.Style.Background is not { } background) continue;

                // A box for every line and direction; the layout says how many it needs.
                uint count = 0;
                while (true)
                {
                    HRESULT result;
                    fixed (DWRITE_HIT_TEST_METRICS* found = boxes)
                        result = layout->HitTestTextRange((uint)span.Start, (uint)span.Length, margin, margin, found, (uint)boxes.Length, &count);
                    if (result.Succeeded) break;
                    if (count <= boxes.Length) result.ThrowOnFailure();
                    boxes = new DWRITE_HIT_TEST_METRICS[count];
                }
                foreach (var found in boxes.AsSpan(0, (int)count))
                {
                    var box = Graphics.Rect(found.left, found.top, found.left + found.width, found.top + found.height);
                    rt->FillRectangle(&box, (ID2D1Brush*)Brush(background));
                }
            }

            rt->DrawTextLayout(new D2D_POINT_2F { x = margin, y = margin }, layout, (ID2D1Brush*)Brush(ink), D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT);
            // Better no pin than a blank one.
            rt->EndDraw().ThrowOnFailure();
            PInvoke.GdiFlush();
            return frame.CopyOpaque(frame.Bounds);
        }
        catch (Exception ex)
        {
            Log.Warn($"Text could not be made a picture: {ex.GetType().Name} 0x{ex.HResult:X8}");
            width = height = 0;
            return null;
        }
        finally
        {
            // The layout holds the brushes as drawing effects: release it first.
            if (layout is not null) layout->Release();
            foreach (nint brush in brushes.Values) ((ID2D1SolidColorBrush*)brush)->Release();
            if (target is not null) target->Release();
            if (format is not null) format->Release();
        }
    }

    private static int Luma(uint rgb) => (int)((((rgb >> 16) & 0xFF) * 299 + ((rgb >> 8) & 0xFF) * 587 + (rgb & 0xFF) * 114) / 1000);
}
