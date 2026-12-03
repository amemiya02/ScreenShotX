using ScreenShotX.App.Capture;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Turns plain text into an image so it can be pinned (spec 03 §3.2).
/// The look (font, colours, margin, maximum width) is provisional: the spec lists these as
/// settings without giving defaults.
/// </summary>
internal static unsafe class TextImage
{
    private const string Font = "Microsoft YaHei UI";
    private const float FontDip = 14f;
    private const float MarginDip = 10f;
    private const float MaxWidthDip = 900f;
    private const uint Background = 0x00FFFFFF; // COLORREF, 0x00BBGGRR
    private const uint Foreground = 0x00202020;

    /// <summary>Returns a top-down opaque BGRA image, or null for text that is empty once trimmed.</summary>
    public static byte[]? Render(string text, float scale, out int width, out int height)
    {
        width = height = 0;
        // Leading and trailing blank space is dropped for the picture only (spec 03 §3.2).
        text = text.Trim();
        if (text.Length == 0) return null;

        int margin = (int)MathF.Round(MarginDip * scale);
        int maxWidth = (int)MathF.Round(MaxWidthDip * scale);
        var format = DRAW_TEXT_FORMAT.DT_NOPREFIX | DRAW_TEXT_FORMAT.DT_WORDBREAK | DRAW_TEXT_FORMAT.DT_EXPANDTABS | DRAW_TEXT_FORMAT.DT_EDITCONTROL;

        var font = PInvoke.CreateFont(-(int)MathF.Round(FontDip * scale), 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, Font);

        var measureDc = PInvoke.CreateCompatibleDC(default);
        var oldFont = PInvoke.SelectObject(measureDc, font);
        var bounds = new RECT { right = maxWidth };
        fixed (char* p = text)
            PInvoke.DrawText(measureDc, p, text.Length, &bounds, format | DRAW_TEXT_FORMAT.DT_CALCRECT);
        PInvoke.SelectObject(measureDc, oldFont);
        PInvoke.DeleteDC(measureDc);

        width = Math.Clamp(bounds.right - bounds.left, 1, maxWidth) + margin * 2;
        height = Math.Clamp(bounds.bottom - bounds.top, 1, 16000) + margin * 2;

        using var frame = Frame.Create(new RectI(0, 0, width, height));
        var all = new RECT { right = width, bottom = height };
        var brush = PInvoke.CreateSolidBrush(new COLORREF(Background));
        PInvoke.FillRect(frame.DC, &all, brush);
        PInvoke.DeleteObject(brush);

        oldFont = PInvoke.SelectObject(frame.DC, font);
        PInvoke.SetBkMode(frame.DC, BACKGROUND_MODE.TRANSPARENT);
        PInvoke.SetTextColor(frame.DC, new COLORREF(Foreground));
        var area = new RECT { left = margin, top = margin, right = width - margin, bottom = height - margin };
        fixed (char* p = text)
            PInvoke.DrawText(frame.DC, p, text.Length, &area, format);
        PInvoke.SelectObject(frame.DC, oldFont);
        PInvoke.DeleteObject(font);
        PInvoke.GdiFlush();

        return frame.CopyOpaque(frame.Bounds);
    }
}
