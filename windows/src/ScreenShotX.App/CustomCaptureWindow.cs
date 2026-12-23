using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App;

/// <summary>
/// The custom capture window (spec 01 §1.1, 04 §4.7): what to capture, when, and whether to copy
/// it at once. Only the numbers the chosen region needs are shown. In physical pixels.
/// </summary>
internal sealed partial class CustomCaptureWindow
{
    // Choosing on the screen after a delay comes first: the way to capture what a key press would close.
    private static readonly CaptureRegion[] Regions =
    [
        CaptureRegion.Interactive, CaptureRegion.Screen, CaptureRegion.Full, CaptureRegion.Window, CaptureRegion.Last, CaptureRegion.Size, CaptureRegion.Area,
    ];

    // What the window showed last time, for as long as the app runs.
    private static CaptureRegion _lastRegion = CaptureRegion.Interactive;
    private static double _lastDelay = 3;
    private static bool _lastCopy;

    private readonly FluentForm _form;
    private readonly HWND _previous;
    private readonly ComboBox _region = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly NumberBox _x, _y, _width, _height, _delay;
    private readonly CheckBox _copy = new() { Content = Strings.CustomCopy, IsChecked = _lastCopy };
    private readonly Grid _position, _size;
    private readonly TextBlock _problem;
    private CaptureCommand? _command;

    private CustomCaptureWindow(RectI region, Action<CaptureCommand> start)
    {
        // The window the user was working in: it gets the focus back, so that "active window"
        // means that one and this window is not in the picture.
        _previous = PInvoke.GetForegroundWindow();
        XamlHost.Ensure();

        const int Farthest = 100000;
        // A width of nothing is not what was meant, but neither is one pixel.
        (_x, _y) = (NumberField.Make(-Farthest, Farthest, corrects: false), NumberField.Make(-Farthest, Farthest, corrects: false));
        (_width, _height) = (NumberField.Make(1, Farthest, corrects: false), NumberField.Make(1, Farthest, corrects: false));
        _delay = NumberField.Make(0, 3600, NumberBoxSpinButtonPlacementMode.Inline, corrects: false);
        (_x.Value, _y.Value, _width.Value, _height.Value, _delay.Value) = (region.X, region.Y, region.Width, region.Height, _lastDelay);
        foreach (var kind in Regions) _region.Items.Add(Name(kind));
        _position = Pair(FluentForm.Labelled(Strings.CustomX, _x), FluentForm.Labelled(Strings.CustomY, _y));
        _size = Pair(FluentForm.Labelled(Strings.CustomWidth, _width), FluentForm.Labelled(Strings.CustomHeight, _height));
        _problem = FluentWindow.Text("", "SsxProblemStyle");
        _region.SelectionChanged += (_, _) => ShowFields();
        _region.SelectedIndex = Array.IndexOf(Regions, _lastRegion);

        var column = new StackPanel { Spacing = 12 };
        foreach (var part in new FrameworkElement[]
        {
            FluentForm.Labelled(Strings.CustomRegion, _region), _position, _size, FluentForm.Labelled(Strings.CustomDelay, _delay), _copy, _problem,
        }) column.Children.Add(part);

        _form = new FluentForm(Strings.CustomTitle, 380, 250, column, Strings.CustomStart, Confirm, _ =>
        {
            Current = null;
            if (!_previous.IsNull && PInvoke.IsWindow(_previous)) PInvoke.SetForegroundWindow(_previous);
            // Once this window has gone from the screen.
            if (_command is { } command) UiThread.Post(() => start(command));
        });
        _form.Show();
    }

    public static CustomCaptureWindow? Current { get; private set; }

    public HWND Handle => _form.Handle;

    /// <summary>Opens the window, or brings it to the front if it is already open.</summary>
    /// <param name="region">What the position and size fields start with.</param>
    /// <param name="start">Called with the capture to make, after the window has gone.</param>
    public static void Open(RectI region, Action<CaptureCommand> start)
    {
        if (Current is { } existing) existing._form.BringToFront();
        else XamlHost.Open(Strings.CustomTitle, () => Current = new CustomCaptureWindow(region, start));
    }

    public static void CloseIfOpen() => Current?._form.Close();

    private static string Name(CaptureRegion kind) => kind switch
    {
        CaptureRegion.Area => Strings.CustomRegionArea,
        CaptureRegion.Size => Strings.CustomRegionSize,
        CaptureRegion.Screen => Strings.CustomRegionScreen,
        CaptureRegion.Full => Strings.CustomRegionFull,
        CaptureRegion.Window => Strings.CustomRegionWindow,
        CaptureRegion.Last => Strings.CustomRegionLast,
        _ => Strings.CustomRegionInteractive,
    };

    private static Grid Pair(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private CaptureRegion Region => Regions[Math.Max(0, _region.SelectedIndex)];

    private void ShowFields()
    {
        _problem.Visibility = Visibility.Collapsed;
        _position.Visibility = Region == CaptureRegion.Area ? Visibility.Visible : Visibility.Collapsed;
        _size.Visibility = Region is CaptureRegion.Area or CaptureRegion.Size ? Visibility.Visible : Visibility.Collapsed;
        // Choosing on the screen is the opposite of copying at once.
        _copy.Visibility = Region == CaptureRegion.Interactive ? Visibility.Collapsed : Visibility.Visible;
    }

    private bool Confirm()
    {
        var needed = new List<NumberBox> { _delay };
        if (_position.Visibility == Visibility.Visible) needed.AddRange([_x, _y]);
        if (_size.Visibility == Visibility.Visible) needed.AddRange([_width, _height]);
        if (needed.Find(box => !(NumberField.Typed(box) >= box.Minimum && NumberField.Typed(box) <= box.Maximum)) is { } wrong)
        {
            _problem.Text = string.Format(Strings.CustomNumberProblem, wrong.Minimum, wrong.Maximum);
            _problem.Visibility = Visibility.Visible;
            wrong.Focus(FocusState.Programmatic);
            return false;
        }
        int Pixels(NumberBox box) => needed.Contains(box) ? (int)Math.Round(NumberField.Typed(box)!.Value) : 0;
        bool copy = _copy.IsChecked == true;
        _command = new CaptureCommand
        {
            Region = Region,
            Area = new RectI(Pixels(_x), Pixels(_y), Pixels(_width), Pixels(_height)),
            DelaySeconds = NumberField.Typed(_delay)!.Value,
            Outputs = copy && Region != CaptureRegion.Interactive ? CaptureOutputs.Clipboard : CaptureOutputs.None,
        };
        (_lastRegion, _lastDelay, _lastCopy) = (Region, _command.DelaySeconds, copy);
        return true;
    }
}
