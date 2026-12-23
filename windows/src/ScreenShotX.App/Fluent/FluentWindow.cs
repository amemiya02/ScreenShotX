using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using WinUiColor = Windows.UI.Color;

namespace ScreenShotX.App.Fluent;

/// <summary>
/// A WinUI window as the app's ordinary windows look: Mica behind everything, the title bar drawn
/// as part of the content, caption buttons that follow the theme, the app's icon, sized in
/// device-independent units on the screen it opens on. The content goes into <see cref="Body"/>.
/// </summary>
internal sealed unsafe class FluentWindow
{
    private const double TitleBarHeight = 48;
    private static SolidColorBrush? _logoBlue;
    private static SolidColorBrush LogoBlue => _logoBlue ??= new(WinUiColor.FromArgb(0xFF, 0x2D, 0x7F, 0xF9));
    private static HICON _icon;

    private readonly Grid _root;
    private readonly ContentControl _body;
    private readonly TitleBar _bar;
    private bool _closed;

    /// <summary>The language tag XAML gets, for fonts, the input method and the controls' own texts.</summary>
    public static string UiLanguage => Lang.Current == InterfaceLanguage.SimplifiedChinese ? "zh-CN" : "en-US";

    /// <summary>Follows a change of the interface language.</summary>
    public void ApplyLanguage() => _root.Language = UiLanguage;

    public Window Window { get; }

    public AppWindow AppWindow => Window.AppWindow;

    /// <summary>The window's handle, for the Win32 side (owners, focus, pictures of the window).</summary>
    public HWND Handle { get; }

    public bool IsClosed => _closed;

    /// <summary>Raised once, when the window has gone.</summary>
    public event Action? Closed;

    public FluentWindow(string title, int widthDip, int heightDip, int minWidthDip, int minHeightDip, PointI? topLeft = null, bool resizable = true)
    {
        XamlHost.Ensure();
        Window = new Window { Title = title };
        Window.ExtendsContentIntoTitleBar = true;
        Window.SystemBackdrop = new MicaBackdrop();
        Handle = (HWND)(nint)Win32Interop.GetWindowFromWindowId(AppWindow.Id);

        var bar = _bar = new TitleBar
        {
            Title = title,
            LeftHeader = Logo(),
            IsBackButtonVisible = false,
            IsPaneToggleButtonVisible = false,
        };
        _body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch, IsTabStop = false };
        _root = new Grid { Language = UiLanguage };
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(TitleBarHeight) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.Children.Add(bar);
        Grid.SetRow(_body, 1);
        _root.Children.Add(_body);
        _root.ActualThemeChanged += (_, _) => ColourCaptionButtons();
        Window.Content = _root;
        Window.SetTitleBar(bar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        ColourCaptionButtons();

        if (_icon.IsNull) _icon = TrayIcon.Create(PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_CXICON));
        AppWindow.SetIcon(Win32Interop.GetIconIdFromIcon((nint)_icon.Value));

        Place(widthDip, heightDip, topLeft);
        if (!resizable) AppWindow.SetPresenter(OverlappedPresenter.CreateForDialog());
        else if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            float scale = ScaleAt(Bounds.X + 40, Bounds.Y + 10);
            presenter.PreferredMinimumWidth = (int)(minWidthDip * scale);
            presenter.PreferredMinimumHeight = (int)(minHeightDip * scale);
        }

        Window.Closed += (_, _) =>
        {
            if (_closed) return;
            _closed = true;
            Closed?.Invoke();
        };
    }

    /// <summary>The window's title, in the title bar and the taskbar.</summary>
    public string Title
    {
        get => Window.Title;
        set
        {
            Window.Title = value;
            _bar.Title = value;
        }
    }

    public FrameworkElement Body
    {
        set => _body.Content = value;
    }

    /// <summary>Light, dark, or the system's (default); for pictures in both themes.</summary>
    public ElementTheme Theme
    {
        get => _root.RequestedTheme;
        set => _root.RequestedTheme = value;
    }

    public XamlRoot? XamlRoot => _root.XamlRoot;

    /// <summary>The window's outer rectangle in physical pixels of the virtual screen.</summary>
    public RectI Bounds => new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height);

    public void Show()
    {
        Window.Activate();
        PInvoke.SetForegroundWindow(Handle);
    }

    public void BringToFront()
    {
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
        PInvoke.SetForegroundWindow(Handle);
    }

    public void Close()
    {
        if (!_closed) Window.Close();
    }

    /// <summary>Centred on the pointer's screen, or at the given top-left corner, in that screen's scale and clear of its taskbar.</summary>
    private void Place(int widthDip, int heightDip, PointI? topLeft)
    {
        var monitor = Monitors.At(topLeft);
        var place = WindowPlacement.Fit(Monitors.WorkArea(monitor), (int)MathF.Round(widthDip * monitor.Scale), (int)MathF.Round(heightDip * monitor.Scale), topLeft);
        AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(place.X, place.Y, place.Width, place.Height));
    }

    /// <summary>Makes the window as high as its content (in device-independent units), and keeps all of it on its screen.</summary>
    public void FitHeight(double contentDip)
    {
        if (_closed) return;
        var now = Bounds;
        var work = Monitors.WorkArea(Monitors.At(new PointI(now.X + 40, now.Y + 10)));
        // The top line of what counts as inside the window is its border.
        uint line = 0;
        PInvoke.DwmGetWindowAttribute(Handle, global::Windows.Win32.Graphics.Dwm.DWMWINDOWATTRIBUTE.DWMWA_VISIBLE_FRAME_BORDER_THICKNESS, &line, sizeof(uint));
        int frame = AppWindow.Size.Height - AppWindow.ClientSize.Height + (int)line;
        int height = Math.Min((int)Math.Ceiling((TitleBarHeight + contentDip) * ScaleAt(now.X + 40, now.Y + 10)) + frame, work.Height);
        if (height == now.Height) return;
        int y = Math.Clamp(now.Y, work.Top, work.Bottom - height);
        AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(now.X, y, now.Width, height));
    }

    private static float ScaleAt(int x, int y) => Monitors.At(new PointI(x, y)).Scale;

    /// <summary>The minimise, maximise and close glyphs are drawn by the system: they need the theme's colours.</summary>
    private void ColourCaptionButtons()
    {
        var bar = AppWindow.TitleBar;
        bool dark = _root.ActualTheme == ElementTheme.Dark;
        var foreground = dark ? Colors.White : WinUiColor.FromArgb(0xFF, 0x1A, 0x1A, 0x1A);
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = foreground;
        bar.ButtonInactiveForegroundColor = dark ? WinUiColor.FromArgb(0xFF, 0x7A, 0x7A, 0x7A) : WinUiColor.FromArgb(0xFF, 0x9A, 0x9A, 0x9A);
        bar.ButtonHoverBackgroundColor = dark ? WinUiColor.FromArgb(0x10, 0xFF, 0xFF, 0xFF) : WinUiColor.FromArgb(0x0A, 0x00, 0x00, 0x00);
        bar.ButtonHoverForegroundColor = foreground;
        bar.ButtonPressedBackgroundColor = dark ? WinUiColor.FromArgb(0x0A, 0xFF, 0xFF, 0xFF) : WinUiColor.FromArgb(0x06, 0x00, 0x00, 0x00);
        bar.ButtonPressedForegroundColor = foreground;
    }

    /// <summary>The app's mark, drawn the way the tray icon is: a blue rounded square with the corners of a selection.</summary>
    private static FrameworkElement Logo()
    {
        const double size = 16, inset = 4.2, thick = 1.6, arm = 3.2;
        var canvas = new Canvas { Width = size, Height = size };
        canvas.Children.Add(new Rectangle { Width = size, Height = size, RadiusX = 3.5, RadiusY = 3.5, Fill = LogoBlue });
        var white = new SolidColorBrush(Colors.White);
        foreach (var (x, y, w, h) in new (double, double, double, double)[]
        {
            (inset, inset, arm, thick), (inset, inset, thick, arm),
            (size - inset - arm, inset, arm, thick), (size - inset - thick, inset, thick, arm),
            (inset, size - inset - thick, arm, thick), (inset, size - inset - arm, thick, arm),
            (size - inset - arm, size - inset - thick, arm, thick), (size - inset - thick, size - inset - arm, thick, arm),
        })
        {
            var piece = new Rectangle { Width = w, Height = h, Fill = white };
            Canvas.SetLeft(piece, x);
            Canvas.SetTop(piece, y);
            canvas.Children.Add(piece);
        }
        return new Border { Child = canvas, Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    // ---- Small helpers for building content in code ----

    /// <summary>A resource of the Fluent theme or of the app's own dictionary, by key.</summary>
    public static T Resource<T>(string key) where T : class =>
        Application.Current.Resources.TryGetValue(key, out object? value) && value is T typed
            ? typed
            : throw new KeyNotFoundException($"XAML resource '{key}' of type {typeof(T).Name}");

    public static Style Style(string key) => Resource<Style>(key);

    public static TextBlock Text(string text, string style, bool wrap = true) => new()
    {
        Text = text,
        Style = Style(style),
        TextWrapping = wrap ? TextWrapping.WrapWholeWords : TextWrapping.NoWrap,
    };

    public static FontIcon Glyph(string glyph, double size = 16) => new() { Glyph = glyph, FontSize = size };
}
