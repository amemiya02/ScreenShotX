using System.Diagnostics;
using ScreenShotX.App.Capture;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi.Common;

namespace ScreenShotX.App.Pin;

/// <summary>
/// A one-line message near the pointer that goes away by itself: which group is now shown,
/// that click-through was switched, and the like (spec 03 §3.3, §3.5). It never takes the focus
/// or the mouse. Drawn as a small rounded toast with a soft shadow in the system's light or dark
/// colours (Theme), fading in and out unless the system's animation effects are off.
/// </summary>
internal sealed unsafe class PinHint : Win32Window
{
    private const string ClassName = "ScreenShotX.Hint";
    private const uint ShownMilliseconds = 1400;
    private const nuint CloseTimer = 1, FadeTimer = 2;
    private const uint FadeTickMilliseconds = 15;
    private const float FontDip = 14f, PadXDip = 12f, PadYDip = 8f, OffsetDip = 18f, ShadowMarginDip = 10f;

    private static PinHint? _current;
    private Frame? _surface;
    private readonly bool _fade;
    private readonly long _start;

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
        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        var cursor = new PointI(pt.X, pt.Y);
        var screen = monitors.FirstOrDefault(m => m.Bounds.Contains(cursor), monitors[0]);
        float scale = screen.Scale;
        Theme.EnsureLoaded();

        // The text, laid out once.
        IDWriteTextFormat* format;
        Graphics.DWrite->CreateTextFormat(Theme.CjkFont, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL,
            DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, FontDip * scale, "zh-CN", &format);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        IDWriteTextLayout* layout;
        Graphics.DWrite->CreateTextLayout(text, (uint)text.Length, format, 4096, 4096, &layout);
        format->Release();
        layout->GetMetrics(out var metrics);

        int padX = Px(PadXDip, scale), padY = Px(PadYDip, scale), margin = Px(ShadowMarginDip, scale);
        int cardW = (int)MathF.Ceiling(metrics.width) + padX * 2, cardH = (int)MathF.Ceiling(metrics.height) + padY * 2;
        int width = cardW + margin * 2, height = cardH + margin * 2;
        int offset = Px(OffsetDip, scale);
        // The card below and right of the pointer, kept on its screen; the window is larger by the shadow.
        int x = Math.Clamp(cursor.X + offset, screen.Bounds.Left, Math.Max(screen.Bounds.Left, screen.Bounds.Right - cardW));
        int y = Math.Clamp(cursor.Y + offset, screen.Bounds.Top, Math.Max(screen.Bounds.Top, screen.Bounds.Bottom - cardH));
        var bounds = new RectI(x - margin, y - margin, width, height);

        Create(ClassName, Strings.AppName, WINDOW_STYLE.WS_POPUP,
            WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE |
            WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_LAYERED,
            bounds);

        try
        {
            _surface = Frame.Create(new RectI(0, 0, width, height));
            Paint(_surface, layout, margin, padX, padY, cardW, cardH, scale);
        }
        finally
        {
            layout->Release();
        }

        _fade = Theme.Motion;
        _start = Stopwatch.GetTimestamp();
        Present(bounds, _fade ? (byte)0 : (byte)255);
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        if (_fade) PInvoke.SetTimer(Handle, FadeTimer, FadeTickMilliseconds, null);
        else PInvoke.SetTimer(Handle, CloseTimer, ShownMilliseconds, null);
    }

    private static int Px(float dip, float scale) => Math.Max(1, (int)MathF.Round(dip * scale));

    // The toast into a premultiplied bitmap: shadow, rounded card, hairline, text.
    private static void Paint(Frame surface, IDWriteTextLayout* layout, int margin, int padX, int padY, int cardW, int cardH, float scale)
    {
        new Span<byte>(surface.Pixels, surface.Width * surface.Height * 4).Clear();
        var props = new D2D1_RENDER_TARGET_PROPERTIES
        {
            type = D2D1_RENDER_TARGET_TYPE.D2D1_RENDER_TARGET_TYPE_DEFAULT,
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED },
            dpiX = 96,
            dpiY = 96,
        };
        ID2D1DCRenderTarget* target;
        Graphics.D2D->CreateDCRenderTarget(&props, &target);
        ID2D1SolidColorBrush* brush = null;
        try
        {
            var area = new RECT { right = surface.Width, bottom = surface.Height };
            target->BindDC(surface.DC, &area);
            target->BeginDraw();
            target->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
            target->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            target->CreateSolidColorBrush(Graphics.Color(0, 0), null, &brush);

            float radius = Theme.OverlayRadiusDip * scale;
            var card = Graphics.Rect(margin, margin, margin + cardW, margin + cardH);

            // Soft shadow: layers growing outwards, a little lower than the card.
            var shadow = Theme.Shadow;
            int steps = 5;
            float spread = margin * 0.8f, lower = 2f * scale;
            for (int i = steps; i >= 1; i--)
            {
                float grow = spread * i / steps;
                Rounded(target, brush, Graphics.Rect(card.left - grow, card.top - grow + lower, card.right + grow, card.bottom + grow + lower), radius + grow,
                    new Ink(shadow.Rgb, shadow.Alpha * 1.4f / steps * (1 - (i - 1f) / steps)));
            }
            Rounded(target, brush, card, radius, Theme.Surface with { Alpha = 1f });
            float hairline = Px(Theme.HairlineDip, scale);
            brush->SetColor(Theme.SurfaceStroke.D2D);
            var edge = new D2D1_ROUNDED_RECT { rect = Graphics.Rect(card.left + hairline / 2, card.top + hairline / 2, card.right - hairline / 2, card.bottom - hairline / 2), radiusX = radius - hairline / 2, radiusY = radius - hairline / 2 };
            target->DrawRoundedRectangle(&edge, (ID2D1Brush*)brush, hairline, null);

            brush->SetColor(Theme.Text.D2D);
            target->DrawTextLayout(new D2D_POINT_2F { x = card.left + padX, y = card.top + padY }, layout, (ID2D1Brush*)brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            var hr = target->EndDraw();
            if (hr.Failed) Log.Warn($"A hint could not be drawn 0x{hr.Value:X8}");
        }
        finally
        {
            if (brush is not null) brush->Release();
            target->Release();
        }
        PInvoke.GdiFlush();
    }

    private static void Rounded(ID2D1DCRenderTarget* target, ID2D1SolidColorBrush* brush, D2D_RECT_F r, float corner, Ink ink)
    {
        brush->SetColor(ink.D2D);
        var rounded = new D2D1_ROUNDED_RECT { rect = r, radiusX = corner, radiusY = corner };
        target->FillRoundedRectangle(&rounded, (ID2D1Brush*)brush);
    }

    private void Present(RectI bounds, byte alpha)
    {
        if (_surface is null) return;
        var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
        var size = new SIZE { cx = bounds.Width, cy = bounds.Height };
        var origin = new System.Drawing.Point(0, 0);
        var at = new System.Drawing.Point(bounds.X, bounds.Y);
        PInvoke.UpdateLayeredWindow(Handle, default, &at, &size, _surface.DC, &origin, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
    }

    // In, hold, out: the opacity at a given time since the hint appeared, or null when it is over.
    private static byte? AlphaAt(double ms)
    {
        double fadeIn = Theme.FadeInMilliseconds, hold = ShownMilliseconds, fadeOut = Theme.FadeOutMilliseconds;
        if (ms < fadeIn) return (byte)Math.Round(255 * Theme.EaseOut((float)(ms / fadeIn)));
        if (ms < fadeIn + hold) return 255;
        if (ms < fadeIn + hold + fadeOut) return (byte)Math.Round(255 * (1 - Theme.EaseOut((float)((ms - fadeIn - hold) / fadeOut))));
        return null;
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_PAINT:
                // A layered window with its own bitmap: the system draws it.
                PInvoke.BeginPaint(Handle, out var ps);
                PInvoke.EndPaint(Handle, in ps);
                return default;

            case PInvoke.WM_ERASEBKGND:
                return (LRESULT)1;

            case PInvoke.WM_TIMER:
                if (wParam.Value == FadeTimer && _fade)
                {
                    if (AlphaAt(Stopwatch.GetElapsedTime(_start).TotalMilliseconds) is { } alpha)
                    {
                        var blend = new BLENDFUNCTION { BlendOp = 0, SourceConstantAlpha = alpha, AlphaFormat = 1 };
                        PInvoke.UpdateLayeredWindow(Handle, default, null, null, default, null, default, &blend, UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA);
                        return default;
                    }
                }
                PInvoke.KillTimer(Handle, wParam.Value);
                Destroy();
                return default;

            case PInvoke.WM_NCDESTROY:
                _surface?.Dispose();
                _surface = null;
                if (ReferenceEquals(_current, this)) _current = null;
                break;
        }
        return Default(msg, wParam, lParam);
    }
}
