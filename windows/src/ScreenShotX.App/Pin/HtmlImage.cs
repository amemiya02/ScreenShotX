using ScreenShotX.App.Capture;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Turns rich text (what <see cref="HtmlSubset"/> read from copied HTML) into an image so it
/// can be pinned (spec 03 §3.2). One DirectWrite layout holds the whole text; every run sets
/// its weight, style, size, family and colour on its range. Lines longer than the maximum
/// text width are wrapped.
/// </summary>
internal static unsafe class HtmlImage
{
    public const string Font = "Microsoft YaHei UI";
    private const uint PaperRgb = 0xFFFFFF, InkRgb = 0x202020, InkOnDarkRgb = 0xE6E6E6;
    private const float MaxHeight = 16000f;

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
            Graphics.DWrite->CreateTextLayout(text, (uint)text.Length, format, maxWidth, MaxHeight, &layout);

            foreach (var span in rich.Spans)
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
            height = Math.Clamp((int)MathF.Ceiling(metrics.height), 1, (int)MaxHeight) + margin * 2;

            using var frame = Frame.Create(new RectI(0, 0, width, height));
            var props = new D2D1_RENDER_TARGET_PROPERTIES
            {
                type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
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
            const int maxBoxes = 64;
            var boxes = stackalloc DWRITE_HIT_TEST_METRICS[maxBoxes];
            foreach (var span in rich.Spans)
            {
                var range = new DWRITE_TEXT_RANGE { startPosition = (uint)span.Start, length = (uint)span.Length };
                if (span.Style.Color is { } color)
                    layout->SetDrawingEffect((Windows.Win32.System.Com.IUnknown*)Brush(color), range);
                if (span.Style.Background is not { } background) continue;

                uint count;
                try
                {
                    layout->HitTestTextRange((uint)span.Start, (uint)span.Length, margin, margin, boxes, maxBoxes, &count);
                }
                catch (Exception)
                {
                    // More boxes than there is room for: the text goes without this background.
                    continue;
                }
                for (uint i = 0; i < Math.Min(count, maxBoxes); i++)
                {
                    var box = Graphics.Rect(boxes[i].left, boxes[i].top, boxes[i].left + boxes[i].width, boxes[i].top + boxes[i].height);
                    rt->FillRectangle(&box, (ID2D1Brush*)Brush(background));
                }
            }

            rt->DrawTextLayout(new D2D_POINT_2F { x = margin, y = margin }, layout, (ID2D1Brush*)Brush(ink), D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            var end = rt->EndDraw();
            if (end.Failed) Log.Warn($"Drawing rich text failed 0x{end.Value:X8}");
            PInvoke.GdiFlush();
            return frame.CopyOpaque(frame.Bounds);
        }
        catch (Exception ex)
        {
            Log.Warn($"Rich text could not be laid out: {ex.GetType().Name} 0x{ex.HResult:X8}");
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
