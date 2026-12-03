namespace ScreenShotX.App.Pin;

/// <summary>
/// A one-line message near the pointer that goes away by itself: which group is now shown,
/// that click-through was switched, and the like (spec 03 §3.3, §3.5). It never takes the focus
/// or the mouse.
/// </summary>
internal sealed unsafe class PinHint : Win32Window
{
    private const string ClassName = "ScreenShotX.Hint";
    private const uint ShownMilliseconds = 1400;
    private const nuint CloseTimer = 1;
    private const float FontDip = 13f, PaddingDip = 9f, OffsetDip = 18f;
    private const uint PaperRgb = 0x2B2B2B, InkRgb = 0xFFFFFF;

    private static PinHint? _current;
    private readonly string _text;
    private readonly HFONT _font;

    /// <summary>Off while the self-test runs, so hints do not get into its screenshots.</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>The text of the hint shown last, whether or not hints are enabled.</summary>
    public static string? LastText { get; private set; }

    public static void Show(string text)
    {
        LastText = text;
        if (!Enabled) return;
        _current?.Destroy();
        _current = new PinHint(text);
    }

    private PinHint(string text)
    {
        _text = text;
        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        var cursor = new PointI(pt.X, pt.Y);
        var screen = monitors.FirstOrDefault(m => m.Bounds.Contains(cursor), monitors[0]);
        float scale = screen.Scale;
        int padding = (int)MathF.Round(PaddingDip * scale);
        _font = PInvoke.CreateFont(-(int)MathF.Round(FontDip * scale), 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, HtmlImage.Font);

        var dc = PInvoke.CreateCompatibleDC(default);
        var old = PInvoke.SelectObject(dc, _font);
        var size = new RECT();
        fixed (char* p = text)
            PInvoke.DrawText(dc, p, text.Length, &size, DRAW_TEXT_FORMAT.DT_NOPREFIX | DRAW_TEXT_FORMAT.DT_SINGLELINE | DRAW_TEXT_FORMAT.DT_CALCRECT);
        PInvoke.SelectObject(dc, old);
        PInvoke.DeleteDC(dc);

        int width = size.right - size.left + padding * 2, height = size.bottom - size.top + padding * 2;
        int offset = (int)MathF.Round(OffsetDip * scale);
        // Below and right of the pointer, kept on its screen.
        int x = Math.Clamp(cursor.X + offset, screen.Bounds.Left, Math.Max(screen.Bounds.Left, screen.Bounds.Right - width));
        int y = Math.Clamp(cursor.Y + offset, screen.Bounds.Top, Math.Max(screen.Bounds.Top, screen.Bounds.Bottom - height));
        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE |
            WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED,
            new RectI(x, y, width, height));
        PInvoke.SetLayeredWindowAttributes(Handle, default, 235, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        PInvoke.SetTimer(Handle, CloseTimer, ShownMilliseconds, null);
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_PAINT:
                var dc = PInvoke.BeginPaint(Handle, out var ps);
                PInvoke.GetClientRect(Handle, out var area);
                var brush = PInvoke.CreateSolidBrush(new COLORREF(((PaperRgb & 0xFF) << 16) | (PaperRgb & 0xFF00) | (PaperRgb >> 16)));
                PInvoke.FillRect(dc, &area, brush);
                PInvoke.DeleteObject(brush);
                var old = PInvoke.SelectObject(dc, _font);
                PInvoke.SetBkMode(dc, BACKGROUND_MODE.TRANSPARENT);
                PInvoke.SetTextColor(dc, new COLORREF(InkRgb));
                fixed (char* p = _text)
                    PInvoke.DrawText(dc, p, _text.Length, &area,
                        DRAW_TEXT_FORMAT.DT_NOPREFIX | DRAW_TEXT_FORMAT.DT_SINGLELINE | DRAW_TEXT_FORMAT.DT_CENTER | DRAW_TEXT_FORMAT.DT_VCENTER);
                PInvoke.SelectObject(dc, old);
                PInvoke.EndPaint(Handle, in ps);
                return default;

            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;

            case PInvoke.WM_TIMER:
                PInvoke.KillTimer(Handle, CloseTimer);
                Destroy();
                return default;

            case PInvoke.WM_NCDESTROY:
                PInvoke.DeleteObject(_font);
                if (ReferenceEquals(_current, this)) _current = null;
                break;
        }
        return Default(msg, wParam, lParam);
    }
}
