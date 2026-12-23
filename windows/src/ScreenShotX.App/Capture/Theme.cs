using Microsoft.Win32;
using Windows.UI.ViewManagement;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace ScreenShotX.App.Capture;

/// <summary>A colour with its opacity, as the self-drawn parts use it.</summary>
internal readonly record struct Ink(uint Rgb, float Alpha = 1f)
{
    public D2D1_COLOR_F D2D => Graphics.Color(Rgb, Alpha);

    public Ink WithAlpha(float alpha) => this with { Alpha = Alpha * alpha };
}

/// <summary>
/// Design tokens of everything the app draws itself (capture screen, toolbar, hints, pins, tray
/// icon), in the Windows 11 idiom: the colours of the system's light or dark app mode, its accent
/// colour and, when high contrast is on, its high-contrast colours. Lengths with a Dip suffix are
/// multiplied by the scale factor of the screen they are drawn on. The values are read once at
/// startup and again when the system says a setting changed (<see cref="Refresh"/>), never while
/// a frame is drawn.
/// </summary>
internal static unsafe class Theme
{
    // ---- Shape ----
    /// <summary>Buttons, chips, swatches, tooltips, key caps, the size label.</summary>
    public const float ControlRadiusDip = 4f;
    /// <summary>Floating surfaces: the toolbar, the key hints, the magnifier, notices and hints.</summary>
    public const float OverlayRadiusDip = 8f;
    /// <summary>Hover and selection fills sit this far inside a toolbar cell.</summary>
    public const float CellInsetDip = 2f;
    /// <summary>Controls of the second row (stepper, chips) sit this far inside their cells.</summary>
    public const float ControlInsetDip = 3f;
    public const float HairlineDip = 1f;

    // ---- Type ramp (Windows 11: caption 12, body 14) ----
    public const float CaptionDip = 12f;
    public const float IconDip = 16f;
    public const float SmallIconDip = 12f;

    // ---- Elevation: a soft shadow under a floating surface, drawn as stacked rounded layers ----
    public const float ShadowDip = 6f;
    public const float ShadowOffsetDip = 2f;

    // ---- Motion ----
    public const int FadeInMilliseconds = 120;
    public const int FadeOutMilliseconds = 160;
    public const int TooltipFadeMilliseconds = 100;
    public const float SlideDip = 4f;

    // What was read from the system last; not Accent, which in high contrast is another colour.
    private static (bool Dark, bool HighContrast, bool Animations, uint Accent, uint Fill)? _read;

    /// <summary>Changes each time the colours change, so that cached drawings can tell.</summary>
    public static int Version { get; private set; }

    public static bool Dark { get; private set; } = true;
    public static bool HighContrast { get; private set; }
    /// <summary>The system's "animation effects" setting; off also while the self-test runs.</summary>
    public static bool Animations { get; private set; }
    /// <summary>Set by the self-test, so that what it photographs is never half faded in.</summary>
    public static bool MotionSuppressed { get; set; }
    public static bool Motion => Animations && !MotionSuppressed && !HighContrast;

    /// <summary>The system accent colour: the selection border, the active pin, the cross lines.</summary>
    public static uint Accent { get; private set; } = 0x0067C0;
    /// <summary>
    /// The shade of the accent that Windows 11 puts under text and icons in this mode. Kept
    /// for the one button that does what Enter does, and for the filled part of a slider.
    /// </summary>
    public static Ink AccentFill { get; private set; }
    /// <summary>Text and icons on <see cref="AccentFill"/>.</summary>
    public static Ink OnAccent { get; private set; }
    /// <summary>Behind what is selected or switched on: a tool, an option.</summary>
    public static Ink SelectedFill { get; private set; }
    /// <summary>Icons on <see cref="SelectedFill"/>.</summary>
    public static Ink OnSelected { get; private set; }

    /// <summary>Tint of floating surfaces over a blurred copy of what is behind them.</summary>
    public static Ink Acrylic { get; private set; }
    /// <summary>Floating surfaces without a blur behind them (tooltips, notices, hints).</summary>
    public static Ink Surface { get; private set; }
    /// <summary>Hairline round a floating surface.</summary>
    public static Ink SurfaceStroke { get; private set; }
    public static Ink Divider { get; private set; }
    public static Ink Text { get; private set; }
    public static Ink TextSecondary { get; private set; }
    public static Ink TextDisabled { get; private set; }
    public static Ink HoverFill { get; private set; }
    public static Ink PressedFill { get; private set; }
    /// <summary>A control inside a surface: the stepper, key caps.</summary>
    public static Ink ControlFill { get; private set; }
    public static Ink ControlStroke { get; private set; }
    /// <summary>The unfilled part of a slider's track.</summary>
    public static Ink TrackFill { get; private set; }
    /// <summary>The outer disc of a slider thumb.</summary>
    public static Ink ThumbFill { get; private set; }
    public static Ink Shadow { get; private set; }

    /// <summary>
    /// All text of the interface: Segoe UI Variable where Windows has it (Windows 11), else Segoe
    /// UI. For Chinese the system goes on to Microsoft YaHei UI by itself.
    /// </summary>
    public static string UiFont { get; private set; } = "Segoe UI";
    /// <summary>Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10; both ship with Windows.</summary>
    public static string IconFont { get; private set; } = "Segoe MDL2 Assets";
    public const string MonoFont = "Consolas";

    // The first use reads everything; the capture windows make that use while idle, at startup.
    static Theme() => Refresh();

    /// <summary>Makes the first use, if nobody has yet. Called while idle, never on the capture path.</summary>
    public static void EnsureLoaded()
    {
    }

    /// <summary>Reads the system's colours and settings again. Returns whether anything visible changed.</summary>
    public static bool Refresh()
    {
        if (_read is null) PickFonts();

        bool dark = ReadDark(), highContrast = ReadHighContrast(), animations = ReadAnimations();
        var (accent, fill) = ReadAccent(dark);
        // The colours of high contrast are read while they are applied, so they may always have changed.
        if (!highContrast && _read == (dark, highContrast, animations, accent, fill)) return false;
        _read = (dark, highContrast, animations, accent, fill);

        (Dark, HighContrast, Animations, Accent) = (dark, highContrast, animations, accent);
        if (highContrast) ApplyHighContrast();
        else if (dark) ApplyDark(fill);
        else ApplyLight(fill);
        Version++;
        return true;
    }

    private static void ApplyDark(uint accent)
    {
        SetAccent(accent, 0x202020);
        SelectedFill = new Ink(0xFFFFFF, 0.12f);
        Acrylic = new Ink(0x202020, 0.82f);
        Surface = new Ink(0x2C2C2C, 0.98f);
        SurfaceStroke = new Ink(0xFFFFFF, 0.10f);
        Divider = new Ink(0xFFFFFF, 0.10f);
        Text = new Ink(0xFFFFFF);
        TextSecondary = new Ink(0xFFFFFF, 0.79f);
        TextDisabled = new Ink(0xFFFFFF, 0.36f);
        HoverFill = new Ink(0xFFFFFF, 0.08f);
        PressedFill = new Ink(0xFFFFFF, 0.05f);
        ControlFill = new Ink(0xFFFFFF, 0.06f);
        ControlStroke = new Ink(0xFFFFFF, 0.09f);
        TrackFill = new Ink(0xFFFFFF, 0.45f);
        ThumbFill = new Ink(0x454545);
        Shadow = new Ink(0x000000, 0.26f);
    }

    private static void ApplyLight(uint accent)
    {
        SetAccent(accent, 0xF3F3F3);
        SelectedFill = new Ink(0x000000, 0.08f);
        Acrylic = new Ink(0xF3F3F3, 0.86f);
        Surface = new Ink(0xF9F9F9, 0.98f);
        SurfaceStroke = new Ink(0x000000, 0.10f);
        Divider = new Ink(0x000000, 0.09f);
        Text = new Ink(0x1A1A1A);
        TextSecondary = new Ink(0x000000, 0.62f);
        TextDisabled = new Ink(0x000000, 0.36f);
        HoverFill = new Ink(0x000000, 0.05f);
        PressedFill = new Ink(0x000000, 0.03f);
        ControlFill = new Ink(0xFFFFFF, 0.70f);
        ControlStroke = new Ink(0x000000, 0.08f);
        TrackFill = new Ink(0x000000, 0.45f);
        ThumbFill = new Ink(0xFFFFFF);
        Shadow = new Ink(0x000000, 0.16f);
    }

    // Whatever accent colour the user has: what is drawn on it, and in it, can be made out.
    private static void SetAccent(uint fill, uint surface)
    {
        AccentFill = new Ink(Contrast.Against(fill, surface, 3));
        OnAccent = new Ink(Contrast.Background(AccentFill.Rgb));
        OnSelected = new Ink(Contrast.Against(fill, surface, 4.5));
    }

    // High contrast: the user's own colours, solid, with full-strength lines.
    private static void ApplyHighContrast()
    {
        uint window = SysColor(SYS_COLOR_INDEX.COLOR_WINDOW), text = SysColor(SYS_COLOR_INDEX.COLOR_WINDOWTEXT);
        uint highlight = SysColor(SYS_COLOR_INDEX.COLOR_HIGHLIGHT), onHighlight = SysColor(SYS_COLOR_INDEX.COLOR_HIGHLIGHTTEXT);
        uint gray = SysColor(SYS_COLOR_INDEX.COLOR_GRAYTEXT);
        Accent = highlight;
        AccentFill = SelectedFill = new Ink(highlight);
        OnAccent = OnSelected = new Ink(onHighlight);
        Acrylic = new Ink(window);
        Surface = new Ink(window);
        SurfaceStroke = new Ink(text);
        Divider = new Ink(text);
        Text = new Ink(text);
        TextSecondary = new Ink(text);
        TextDisabled = new Ink(gray);
        HoverFill = new Ink(highlight, 0.5f);
        PressedFill = new Ink(highlight, 0.7f);
        ControlFill = new Ink(window);
        ControlStroke = new Ink(text);
        TrackFill = new Ink(text);
        ThumbFill = new Ink(window);
        Shadow = new Ink(0x000000, 0f);
    }

    // ---- Reading the system ----

    // A developer switch for photographing both modes without changing the user's system:
    // SCREENSHOTX_THEME=light or dark.
    private static bool ReadDark()
    {
        switch (Environment.GetEnvironmentVariable("SCREENSHOTX_THEME"))
        {
            case "light": return false;
            case "dark": return true;
        }
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int light || light == 0;
        }
        catch (Exception)
        {
            return true;
        }
    }

    private static bool ReadHighContrast()
    {
        var info = new HIGHCONTRASTW { cbSize = (uint)sizeof(HIGHCONTRASTW) };
        return PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETHIGHCONTRAST, info.cbSize, &info, 0)
               && (info.dwFlags & HIGHCONTRASTW_FLAGS.HCF_HIGHCONTRASTON) != 0;
    }

    private static bool ReadAnimations()
    {
        BOOL on = true;
        return !PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETCLIENTAREAANIMATION, 0, &on, 0) || on;
    }

    // The user's accent colour, and the shade of it under text and icons that the system's own
    // windows have. What DwmGetColorizationColor gives is that of window frames, which is another one.
    private static (uint Accent, uint Fill) ReadAccent(bool dark)
    {
        try
        {
            var system = new UISettings();
            return (Readable(Rgb(system.GetColorValue(UIColorType.Accent))), Rgb(system.GetColorValue(dark ? UIColorType.AccentLight2 : UIColorType.AccentDark1)));
        }
        catch (Exception ex)
        {
            Log.Warn($"The accent colour cannot be read: {ex.Message}");
            return (0x0067C0, dark ? 0x4CC2FFu : 0x005FB8u);
        }

        static uint Rgb(global::Windows.UI.Color colour) => (uint)(colour.R << 16 | colour.G << 8 | colour.B);
    }

    private static uint Readable(uint rgb)
    {
        // A very dark or very light colorization reads poorly as a border on either mode.
        float l = Luminance(rgb);
        if (l < 0.04f) rgb = Contrast.Mix(rgb, 0xFFFFFF, 0.25);
        else if (l > 0.85f) rgb = Contrast.Mix(rgb, 0x000000, 0.25);
        return rgb;
    }

    private static uint SysColor(SYS_COLOR_INDEX index) => Graphics.Swap(PInvoke.GetSysColor(index));

    private static void PickFonts()
    {
        UiFont = HasFamily("Segoe UI Variable Text") ? "Segoe UI Variable Text" : "Segoe UI";
        IconFont = HasFamily("Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    }

    private static bool HasFamily(string name)
    {
        IDWriteFontCollection* fonts = null;
        try
        {
            Graphics.DWrite->GetSystemFontCollection(&fonts, false);
            fonts->FindFamilyName(name, out uint _, out BOOL exists);
            return exists;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (fonts is not null) fonts->Release();
        }
    }

    // ---- Colour arithmetic ----

    /// <summary>Relative luminance, 0 to 1.</summary>
    public static float Luminance(uint rgb) =>
        (0.2126f * ((rgb >> 16) & 0xFF) + 0.7152f * ((rgb >> 8) & 0xFF) + 0.0722f * (rgb & 0xFF)) / 255f;

    /// <summary>The ease-out curve of every transition: fast at first, settling gently.</summary>
    public static float EaseOut(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = 1 - t;
        return 1 - u * u * u;
    }
}
