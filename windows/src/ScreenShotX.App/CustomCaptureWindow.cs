namespace ScreenShotX.App;

/// <summary>
/// The custom capture dialog (spec 01 §1.1, 04 §4.7): a region, a delay and "copy at once",
/// typed in before the capture starts. Positions and sizes are physical pixels.
/// </summary>
internal sealed unsafe class CustomCaptureWindow : FormWindow
{
    private const string ClassName = "ScreenShotX.CustomCapture";
    private const int IdRegion = 100;

    private static string[] RegionNames =>
    [
        Strings.CustomRegionArea, Strings.CustomRegionSize, Strings.CustomRegionScreen, Strings.CustomRegionFull,
        Strings.CustomRegionWindow, Strings.CustomRegionLast, Strings.CustomRegionInteractive,
    ];

    // What the dialog showed last time, for as long as the app runs.
    private static CaptureRegion _lastRegion = CaptureRegion.Area;
    private static string _lastDelay = "0";
    private static bool _lastCopy;

    private readonly Action<CaptureCommand> _start;
    private readonly HWND _previous;
    private readonly HWND _region, _x, _y, _width, _height, _delay, _copy;

    private CustomCaptureWindow(RectI region, Action<CaptureCommand> start)
    {
        _start = start;
        // The window the user was working in: it gets the focus back, so that "active window"
        // means that one and the dialog is not in the picture.
        _previous = PInvoke.GetForegroundWindow();

        CreateForm(ClassName, () => Strings.CustomTitle, 400, 262);
        Label(() => Strings.CustomRegion, 16, 20, 90, 20);
        _region = Combo(RegionNames, 110, 16, 274, IdRegion);
        Label(() => Strings.CustomX, 16, 56, 90, 20);
        _x = Edit(110, 52, 90, 0);
        Label(() => Strings.CustomY, 220, 56, 60, 20);
        _y = Edit(294, 52, 90, 0);
        Label(() => Strings.CustomWidth, 16, 88, 90, 20);
        _width = Edit(110, 84, 90, 0);
        Label(() => Strings.CustomHeight, 220, 88, 60, 20);
        _height = Edit(294, 84, 90, 0);
        Label(() => Strings.CustomDelay, 16, 120, 90, 20);
        _delay = Edit(110, 116, 90, 0);
        _copy = CheckBox(() => Strings.CustomCopy, 16, 148, 368, 0);
        Label(() => Strings.CustomUnits, 16, 180, 368, 36);
        Button(() => Strings.CustomStart, 192, 222, 92, IdOk, isDefault: true);
        Button(() => Strings.SettingsCancel, 292, 222, 92, IdCancel);

        SelectIndex(_region, Array.IndexOf(CustomCapture.Regions, _lastRegion));
        SetText(_x, region.X.ToString());
        SetText(_y, region.Y.ToString());
        SetText(_width, region.Width.ToString());
        SetText(_height, region.Height.ToString());
        SetText(_delay, _lastDelay);
        SetChecked(_copy, _lastCopy);
        UpdateEnabled();
        ShowForm();
        PInvoke.SetFocus(_region);
    }

    public static CustomCaptureWindow? Current { get; private set; }

    /// <summary>Opens the dialog, or brings it to the front if it is already open.</summary>
    /// <param name="region">What the position and size fields start with.</param>
    /// <param name="start">Called with the capture to make, after the dialog has gone.</param>
    public static void Open(RectI region, Action<CaptureCommand> start)
    {
        if (Current is { } existing)
        {
            PInvoke.SetForegroundWindow(existing.Handle);
            return;
        }
        Current = new CustomCaptureWindow(region, start);
    }

    public static void CloseIfOpen() => Current?.Destroy();

    private CaptureRegion Region
    {
        get
        {
            int index = SelectedIndex(_region);
            return index >= 0 && index < CustomCapture.Regions.Length ? CustomCapture.Regions[index] : CaptureRegion.Area;
        }
    }

    private void UpdateEnabled()
    {
        var region = Region;
        SetEnabled(_x, CustomCapture.NeedsPosition(region));
        SetEnabled(_y, CustomCapture.NeedsPosition(region));
        SetEnabled(_width, CustomCapture.NeedsSize(region));
        SetEnabled(_height, CustomCapture.NeedsSize(region));
        SetEnabled(_copy, region != CaptureRegion.Interactive);
    }

    protected override void OnCommand(int id, int code)
    {
        if (id == IdRegion && code == CbnSelChange) UpdateEnabled();
        else if (id == IdOk && code == BnClicked) Confirm();
    }

    private void Confirm()
    {
        var command = CustomCapture.Build(Region, TextOf(_x), TextOf(_y), TextOf(_width), TextOf(_height), TextOf(_delay), IsChecked(_copy), out string? invalid);
        if (command is null)
        {
            var (field, name) = invalid switch
            {
                "x" => (_x, Strings.CustomX),
                "y" => (_y, Strings.CustomY),
                "width" => (_width, Strings.CustomWidth),
                "height" => (_height, Strings.CustomHeight),
                _ => (_delay, Strings.CustomDelay),
            };
            Dialogs.Warn(Handle, Strings.CustomTitle, string.Format(Strings.CustomInvalid, name));
            PInvoke.SetFocus(field);
            return;
        }
        _lastRegion = command.Region;
        _lastDelay = TextOf(_delay).Trim();
        _lastCopy = IsChecked(_copy);
        var start = _start;
        Destroy();
        start(command);
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        SetEntries(_region, RegionNames);
    }

    protected override void OnClosed()
    {
        if (ReferenceEquals(Current, this)) Current = null;
        if (!_previous.IsNull && PInvoke.IsWindow(_previous)) PInvoke.SetForegroundWindow(_previous);
    }

    // ---- For the self-test ----

    public void SelectRegion(CaptureRegion region)
    {
        SelectIndex(_region, Array.IndexOf(CustomCapture.Regions, region));
        UpdateEnabled();
    }

    public void Fill(string x, string y, string width, string height, string delay, bool copy)
    {
        SetText(_x, x);
        SetText(_y, y);
        SetText(_width, width);
        SetText(_height, height);
        SetText(_delay, delay);
        SetChecked(_copy, copy);
    }

    public (string X, string Y, string Width, string Height) Shown => (TextOf(_x), TextOf(_y), TextOf(_width), TextOf(_height));

    public bool PositionEnabled => PInvoke.IsWindowEnabled(_x) && PInvoke.IsWindowEnabled(_y);

    public bool SizeEnabled => PInvoke.IsWindowEnabled(_width) && PInvoke.IsWindowEnabled(_height);

    public void PressOk() => OnCommand(IdOk, BnClicked);
}
