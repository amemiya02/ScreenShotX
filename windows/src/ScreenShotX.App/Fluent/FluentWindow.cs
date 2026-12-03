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
    private static readonly SolidColorBrush LogoBlue = new(WinUiColor.FromArgb(0xFF, 0x2D, 0x7F, 0xF9));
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
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            float scale = ScaleAt(Bounds.X + 40, Bounds.Y + 10);
            presenter.PreferredMinimumWidth = (int)(minWidthDip * scale);
            presenter.PreferredMinimumHeight = (int)(minHeightDip * scale);
            presenter.IsResizable = resizable;
            presenter.IsMaximizable = resizable;
            presenter.IsMinimizable = resizable;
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

    /// <summary>Centred on the pointer's screen, or at the given top-left corner, in that screen's scale.</summary>
    private void Place(int widthDip, int heightDip, PointI? topLeft)
    {
        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(topLeft ?? new PointI(pt.X, pt.Y)), monitors[0]);
        int width = (int)MathF.Round(widthDip * monitor.Scale), height = (int)MathF.Round(heightDip * monitor.Scale);
        // Never larger than the screen's work area allows.
        width = Math.Min(width, monitor.Bounds.Width - 32);
        height = Math.Min(height, monitor.Bounds.Height - 64);
        var at = topLeft ?? new PointI(monitor.Bounds.X + (monitor.Bounds.Width - width) / 2, monitor.Bounds.Y + (monitor.Bounds.Height - height) / 2);
        AppWindow.MoveAndResize(new global::Windows.Graphics.RectInt32(at.X, at.Y, width, height));
    }

    private static float ScaleAt(int x, int y)
    {
        var monitors = Monitors.Enumerate();
        return monitors.FirstOrDefault(m => m.Bounds.Contains(new PointI(x, y)), monitors[0]).Scale;
    }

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
