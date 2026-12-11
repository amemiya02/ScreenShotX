using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App;

/// <summary>
/// The preferences window (spec 05 §5.1, §5.6), in WinUI: a navigation pane with the seven pages,
/// each page a column of setting cards built from the table in <see cref="Pages"/>. Nothing is
/// applied until OK is pressed.
/// </summary>
internal sealed partial class SettingsWindow
{
    // Sizes in device-independent units.
    private const int WindowWidth = 1000, WindowHeight = 720, MinWidth = 560, MinHeight = 480;
    private const double ContentMaxWidth = 1000, NarrowWidth = 560;

    /// <summary>A row as built: its card, its control, and what its value looked like when it was last shown.</summary>
    private sealed class Built(Row row, int page)
    {
        public Row Row { get; set; } = row;
        /// <summary>Where the row is in its page of the table, to find it again in a table made in another language.</summary>
        public int Index;
        public TextBlock? LabelText, DescriptionText;
        public int Page { get; } = page;
        /// <summary>The control that holds the value (or the row's only element).</summary>
        public FrameworkElement Main = null!;
        public HotkeyBox? Hotkey;
        /// <summary>A second control with a text of its own (the browse button of a folder row).</summary>
        public Button? Extra;
        /// <summary>The grid inside a card, laid out again when the window gets narrow.</summary>
        public Grid? Layout;
        public FrameworkElement? Side;
        /// <summary>What the control showed when it was filled; null when its value must be written whatever it is.</summary>
        public string? ShownState;
    }

    // Where the window was and which page it showed, for as long as the app runs (spec 05 §5.1).
    private static PointI? _lastPosition;
    private static int _lastPage;

    private readonly Action _applied;
    private readonly Action? _checkUpdates;
    private Page[] _pages = BuildPages();
    private readonly List<Built> _rows = new();
    private readonly List<NavigationViewItem> _navigationItems = new();
    private Button _defaultsButton = null!, _okButton = null!, _cancelButton = null!;
    private readonly List<StackPanel> _pageContent = new();
    private readonly AutostartMode _autostartWas;
    private readonly FluentWindow _window;
    private readonly NavigationView _navigation;
    private readonly ScrollViewer _scroller;
    private readonly TextBlock _pageTitle;
    private bool _narrow, _busy;
    private int _page = -1;

    private SettingsWindow(Action applied, Action? checkUpdates)
    {
        _applied = applied;
        _checkUpdates = checkUpdates;
        long start = Stopwatch.GetTimestamp();

        // Back where it was, unless that is no longer on any screen.
        var at = _lastPosition is { } last && Monitors.Enumerate().Any(m => m.Bounds.Contains(new PointI(last.X + 40, last.Y + 10))) ? _lastPosition : null;
        _window = new FluentWindow(Strings.SettingsTitle, WindowWidth, WindowHeight, MinWidth, MinHeight, at);
        _window.Closed += OnClosed;
        Lang.Changed += OnLanguageChanged;

        _pageTitle = FluentWindow.Text("", "TitleTextBlockStyle", wrap: false);
        _scroller = new ScrollViewer { HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false };
        _navigation = BuildNavigation();
        _window.Body = _navigation;
        Build();
        ApplyTexts(rebuild: false);

        Show(AppSettings.Current, _rows);
        _autostartWas = Autostart.Current;
        ShowAutostart(_autostartWas);
        SelectPage(Math.Clamp(_lastPage, 0, _pages.Length - 1));
        _window.Show();
        Log.Info($"Preferences built in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
    }

    public static SettingsWindow? Current { get; private set; }

    /// <summary>The window's handle, for the Win32 side and for the self-test's pictures.</summary>
    public HWND Handle => _window.IsClosed ? default : _window.Handle;

    /// <summary>Opens the window, or brings it to the front if it is already open.</summary>
    /// <param name="applied">Called after OK, when the new settings are in effect and written.</param>
    /// <param name="checkUpdates">What the "check now" button does.</param>
    public static void Open(Action applied, Action? checkUpdates = null)
    {
        if (Current is { } existing)
        {
            existing._window.BringToFront();
            return;
        }
        try
        {
            Current = new SettingsWindow(applied, checkUpdates);
        }
        catch (Exception ex)
        {
            Log.Error("The preferences window could not be opened", ex);
            Current = null;
            Dialogs.Warn(default, Strings.SettingsTitle, Strings.FluentFailed);
        }
    }

    public static void CloseIfOpen() => Current?._window.Close();

    // ---- Layout ----

    private NavigationView BuildNavigation()
    {
        var navigation = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            IsSettingsVisible = false,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsPaneToggleButtonVisible = true,
            IsTitleBarAutoPaddingEnabled = false,
            OpenPaneLength = 260,
            CompactModeThresholdWidth = 0,
            ExpandedModeThresholdWidth = 860,
        };
        for (int i = 0; i < _pages.Length; i++)
        {
            var item = new NavigationViewItem { Icon = FluentWindow.Glyph(_pages[i].Glyph), Tag = i };
            _navigationItems.Add(item);
            navigation.MenuItems.Add(item);
        }
        navigation.SelectionChanged += (_, e) =>
        {
            if (e.SelectedItem is NavigationViewItem { Tag: int page } && page != _page) SelectPage(page);
        };

        var footer = new Grid { ColumnSpacing = 8 };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var defaults = _defaultsButton = new Button();
        defaults.Click += (_, _) => RestoreDefaults();
        var ok = _okButton = new Button { Style = FluentWindow.Style("AccentButtonStyle"), MinWidth = 120 };
        ok.Click += (_, _) => Confirm();
        var cancel = _cancelButton = new Button { MinWidth = 120 };
        cancel.Click += (_, _) => _window.Close();
        footer.Children.Add(defaults);
        Grid.SetColumn(ok, 1);
        footer.Children.Add(ok);
        Grid.SetColumn(cancel, 2);
        footer.Children.Add(cancel);

        var content = new Grid();
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var title = new Border { Child = _pageTitle, Padding = new Thickness(36, 24, 36, 4), MaxWidth = ContentMaxWidth + 72, HorizontalAlignment = HorizontalAlignment.Stretch };
        content.Children.Add(title);
        Grid.SetRow(_scroller, 1);
        content.Children.Add(_scroller);
        var bar = new Border { Style = FluentWindow.Style("SsxFooterStyle"), Child = footer };
        Grid.SetRow(bar, 2);
        content.Children.Add(bar);
        content.SizeChanged += (_, e) => Relayout(e.NewSize.Width < NarrowWidth + 72);
        navigation.Content = content;

        // Esc drops the changes, unless a control used it first (an open list, a dialog).
        content.KeyDown += (_, e) =>
        {
            if (e.Key == global::Windows.System.VirtualKey.Escape && !e.Handled)
            {
                e.Handled = true;
                _window.Close();
            }
        };
        return navigation;
    }

    private void Build()
    {
        for (int page = 0; page < _pages.Length; page++)
        {
            var column = new StackPanel { Spacing = 4, Padding = new Thickness(36, 8, 36, 32), MaxWidth = ContentMaxWidth + 72 };
            bool first = true;
            var rows = _pages[page].Rows;
            for (int index = 0; index < rows.Length; index++)
            {
                var row = rows[index];
                if (row.When is { } when && !when()) continue;
                var built = new Built(row, page) { Index = index };
                column.Children.Add(BuildRow(built, first));
                _rows.Add(built);
                first = false;
            }
            _pageContent.Add(column);
        }
    }

    private FrameworkElement BuildRow(Built built, bool first)
    {
        var row = built.Row;
        switch (row.Kind)
        {
            case Kind.Section:
            {
                var panel = new StackPanel { Spacing = 2, Margin = new Thickness(1, first ? 4 : 26, 0, 6) };
                panel.Children.Add(built.LabelText = FluentWindow.Text("", "BodyStrongTextBlockStyle"));
                panel.Children.Add(built.DescriptionText = FluentWindow.Text("", "SsxDescriptionStyle"));
                built.Main = panel;
                return panel;
            }
            case Kind.Warning:
            {
                var bar = new InfoBar { Severity = InfoBarSeverity.Warning, IsOpen = true, IsClosable = false, Margin = new Thickness(0, 4, 0, 4) };
                built.Main = bar;
                return bar;
            }
            case Kind.Button:
            {
                var button = new Button { Style = FluentWindow.Style("SsxCardButtonStyle") };
                var grid = CardGrid(built);
                var glyph = FluentWindow.Glyph(row.Glyph, 14);
                glyph.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(glyph, 1);
                grid.Children.Add(glyph);
                button.Content = grid;
                button.Click += (_, _) => built.Row.Click?.Invoke(this);
                built.Main = button;
                return button;
            }
        }

        FrameworkElement side;
        switch (row.Kind)
        {
            case Kind.Check:
                var toggle = new ToggleSwitch { MinWidth = 0, OnContent = "", OffContent = "", Margin = new Thickness(0, 0, -12, 0) };
                if (row.Key == AutostartKey)
                    toggle.Toggled += (_, _) =>
                    {
                        if (Find(AutostartAdminKey) is not { Main: ToggleSwitch admin }) return;
                        admin.IsEnabled = toggle.IsOn;
                        if (!toggle.IsOn) admin.IsOn = false;
                    };
                built.Main = side = toggle;
                break;
            case Kind.Number:
                var number = new NumberBox
                {
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                    ValidationMode = NumberBoxValidationMode.InvalidInputOverwritten,
                    SmallChange = 1,
                    LargeChange = 10,
                    Width = 150,
                };
                built.Main = side = number;
                break;
            case Kind.Text:
                var box = new TextBox { Width = row.Wide ? 340 : 240 };
                built.Main = side = box;
                break;
            case Kind.Folder:
                var field = new TextBox { Width = 300 };
                var browse = built.Extra = new Button();
                browse.Click += async (_, _) => await BrowseAsync(field);
                var pair = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                pair.Children.Add(field);
                pair.Children.Add(browse);
                built.Main = field;
                side = pair;
                break;
            case Kind.Choice:
                var combo = new ComboBox { MinWidth = 200 };
                foreach (var _ in row.Choices) combo.Items.Add("");
                built.Main = side = combo;
                break;
            case Kind.Hotkey:
                built.Hotkey = new HotkeyBox();
                built.Main = side = built.Hotkey.Root;
                break;
            case Kind.ReadOnly:
                var value = FluentWindow.Text(row.Content?.Invoke() ?? "", "SsxDescriptionStyle");
                value.IsTextSelectionEnabled = true;
                value.TextWrapping = TextWrapping.Wrap;
                var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
                stack.Children.Add(built.LabelText = FluentWindow.Text("", "SsxHeaderStyle"));
                stack.Children.Add(value);
                built.Main = value;
                return new Border { Style = FluentWindow.Style("SsxCardStyle"), Child = stack };
            default:
                throw new InvalidOperationException(row.Kind.ToString());
        }

        var layout = CardGrid(built);
        side.VerticalAlignment = VerticalAlignment.Center;
        side.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetColumn(side, 1);
        layout.Children.Add(side);
        built.Layout = layout;
        built.Side = side;
        return new Border { Style = FluentWindow.Style("SsxCardStyle"), Child = layout };
    }

    /// <summary>The inside of a card: label and description on the left, room for a control on the right.</summary>
    private static Grid CardGrid(Built built)
    {
        var grid = new Grid { ColumnSpacing = 24 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(built.LabelText = FluentWindow.Text("", "SsxHeaderStyle"));
        text.Children.Add(built.DescriptionText = FluentWindow.Text("", "SsxDescriptionStyle"));
        grid.Children.Add(text);
        return grid;
    }

    /// <summary>
    /// Puts every text of the window in place: called when the window is built, and again with a
    /// table made anew when the interface language changes while it is open.
    /// </summary>
    private void ApplyTexts(bool rebuild = true)
    {
        if (rebuild) _pages = BuildPages();
        _window.Title = Strings.SettingsTitle;
        for (int i = 0; i < _navigationItems.Count; i++) _navigationItems[i].Content = _pages[i].Title;
        if (_page >= 0) _pageTitle.Text = _pages[_page].Title;
        _defaultsButton.Content = Strings.SettingsDefaultsPage;
        _okButton.Content = Strings.SettingsOk;
        _cancelButton.Content = Strings.SettingsCancel;
        foreach (var built in _rows)
        {
            built.Row = _pages[built.Page].Rows[built.Index];
            ApplyTexts(built);
        }
    }

    private static void ApplyTexts(Built built)
    {
        var row = built.Row;
        if (built.LabelText is { } label) label.Text = row.Label;
        if (built.DescriptionText is { } description)
        {
            description.Text = row.Description ?? "";
            description.Visibility = row.Description is null ? Visibility.Collapsed : Visibility.Visible;
        }
        switch (built.Main)
        {
            case InfoBar bar:
                bar.Message = row.Label;
                break;
            case TextBox box:
                box.PlaceholderText = row.Placeholder ?? "";
                break;
            case ComboBox combo:
                // Replacing the entries clears the choice; it is put back.
                int selected = combo.SelectedIndex;
                for (int i = 0; i < row.Choices.Length && i < combo.Items.Count; i++)
                    if (!Equals(combo.Items[i], row.Choices[i].Label)) combo.Items[i] = row.Choices[i].Label;
                combo.SelectedIndex = selected;
                break;
        }
        if (built.Extra is Button browse) browse.Content = Strings.SettingsBrowse;
        built.Hotkey?.SetTitle(row.Label);
        if (built.Main is not (Panel or InfoBar)) Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(built.Main, row.Label);
    }

    /// <summary>A narrow window puts each control under its label instead of beside it.</summary>
    private void Relayout(bool narrow)
    {
        if (narrow == _narrow) return;
        _narrow = narrow;
        foreach (var built in _rows)
        {
            if (built.Layout is null || built.Side is null) continue;
            Grid.SetColumn(built.Side, narrow ? 0 : 1);
            Grid.SetRow(built.Side, narrow ? 1 : 0);
            built.Side.HorizontalAlignment = HorizontalAlignment.Left;
            if (!narrow) built.Side.HorizontalAlignment = HorizontalAlignment.Right;
            built.Side.Margin = new Thickness(0, narrow ? 10 : 0, 0, 0);
        }
    }

    public int PageCount => _pages.Length;

    public int CurrentPage => _page;

    public void SelectPage(int page)
    {
        _page = page;
        _pageTitle.Text = _pages[page].Title;
        _scroller.Content = _pageContent[page];
        _scroller.ChangeView(null, 0, null, disableAnimation: true);
        if (_navigation.MenuItems[page] is NavigationViewItem item && !ReferenceEquals(_navigation.SelectedItem, item)) _navigation.SelectedItem = item;
    }

    // ---- Values ----

    private static bool IsSetting(Row row) => row.Key.Length > 0 && row.Key[0] != '@';

    /// <summary>Puts the values of the given settings into the given rows.</summary>
    private void Show(Settings s, IEnumerable<Built> rows)
    {
        foreach (var built in rows)
        {
            var row = built.Row;
            if (!IsSetting(row)) continue;
            var value = s.Value(row.Key);
            // A key the settings do not know: the row stays, greyed out, so the mistake is seen.
            SetEnabled(built, value is not null);
            if (value is null) continue;

            switch (built.Main)
            {
                case ToggleSwitch toggle:
                    toggle.IsOn = value.GetValueKind() == JsonValueKind.True;
                    break;
                case NumberBox number:
                    SetNumber(number, Plain(value));
                    break;
                case TextBox box:
                    box.Text = Plain(value);
                    break;
                case ComboBox combo:
                    combo.SelectedIndex = Math.Max(0, Array.FindIndex(row.Choices, c => c.Value == Plain(value)));
                    break;
                default:
                    if (built.Hotkey is { } hotkey) hotkey.Value = Plain(value);
                    break;
            }
            built.ShownState = State(built);
        }
    }

    private static void SetEnabled(Built built, bool enabled)
    {
        if (built.Hotkey is { } hotkey) hotkey.IsEnabled = enabled;
        else if (built.Main is Control control) control.IsEnabled = enabled;
    }

    private static bool IsEnabled(Built built) => built.Hotkey?.IsEnabled ?? (built.Main as Control)?.IsEnabled ?? true;

    private static void SetNumber(NumberBox box, string text)
    {
        if (double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double number)) box.Value = number;
        else box.Text = text;
    }

    private static string NumberText(NumberBox box) =>
        double.IsNaN(box.Value) ? box.Text : Math.Round(box.Value).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>What a row's control holds right now, as text, to tell whether the user changed it.</summary>
    private static string State(Built built) => built.Main switch
    {
        ToggleSwitch toggle => toggle.IsOn ? "1" : "0",
        ComboBox combo => combo.SelectedIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
        NumberBox number => NumberText(number),
        TextBox box => box.Text,
        _ => built.Hotkey?.Value ?? "",
    };

    /// <summary>A JSON value as the text a field shows: a string without its quotes, anything else as written.</summary>
    private static string Plain(JsonNode value) =>
        value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

    /// <summary>
    /// What the user changed in the controls, as changes to the settings. Rows that were not
    /// touched are left out, so a setting changed elsewhere while the window was open (in the
    /// file, by hand) is not put back; so are fields that cannot be read.
    /// </summary>
    private Dictionary<string, JsonNode?> Read()
    {
        var current = AppSettings.Current;
        var standard = new Settings();
        var changes = new Dictionary<string, JsonNode?>();
        foreach (var built in _rows)
        {
            var row = built.Row;
            if (!IsSetting(row) || current.Value(row.Key) is not { } was) continue;
            if (built.ShownState is { } shown && shown == State(built)) continue;

            switch (built.Main)
            {
                case ToggleSwitch toggle:
                    changes[row.Key] = toggle.IsOn;
                    break;
                case NumberBox number:
                    if (int.TryParse(NumberText(number).Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int value))
                        changes[row.Key] = value;
                    break;
                case TextBox box:
                    string text = box.Text.Trim();
                    changes[row.Key] = text.Length == 0 && row.EmptyMeansDefault ? standard.Value(row.Key) : text;
                    break;
                case ComboBox combo:
                    int index = combo.SelectedIndex;
                    if (index >= 0 && index < row.Choices.Length) changes[row.Key] = Typed(row.Choices[index].Value, was);
                    break;
                default:
                    // A shortcut the field was given and the user did not change keeps its text as it was.
                    if (built.Hotkey is { } hotkey) changes[row.Key] = hotkey.Value;
                    break;
            }
        }
        return changes;
    }

    /// <summary>A choice's value in the JSON type the setting has.</summary>
    private static JsonNode? Typed(string value, JsonNode like) => like.GetValueKind() switch
    {
        JsonValueKind.Number when int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int number) => number,
        JsonValueKind.True or JsonValueKind.False => value == "true",
        _ => value,
    };

    private Built? Find(string key) => _rows.FirstOrDefault(r => r.Row.Key == key);

    private void ShowAutostart(AutostartMode mode)
    {
        if (Find(AutostartKey) is not { Main: ToggleSwitch start } || Find(AutostartAdminKey) is not { Main: ToggleSwitch admin }) return;
        start.IsOn = mode != AutostartMode.Off;
        admin.IsOn = mode == AutostartMode.Elevated;
        admin.IsEnabled = mode != AutostartMode.Off;
    }

    private AutostartMode AutostartWanted =>
        Find(AutostartKey) is not { Main: ToggleSwitch start } || Find(AutostartAdminKey) is not { Main: ToggleSwitch admin } ? _autostartWas
        : !start.IsOn ? AutostartMode.Off
        : admin.IsOn ? AutostartMode.Elevated
        : AutostartMode.Plain;

    // ---- Actions ----

    /// <summary>OK: checks what was typed, puts the settings into effect, writes them, and closes.</summary>
    private async void Confirm()
    {
        // A second press while a message is up does nothing.
        if (_busy) return;
        _busy = true;
        try
        {
            await ConfirmAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Applying the preferences failed", ex);
        }
        finally
        {
            _busy = false;
        }
    }

    private async Task ConfirmAsync()
    {
        var changes = Read();

        // A corner's command that cannot be understood is better fixed now than found dead later.
        foreach (var built in _rows)
        {
            if (!built.Row.Key.StartsWith("hotCorners.", StringComparison.Ordinal) || !changes.TryGetValue(built.Row.Key, out var text)) continue;
            HotCorner.ParseCommand(text?.GetValue<string>(), AppSettings.Home, out string? error);
            if (error is null) continue;
            SelectPage(built.Page);
            await MessageAsync(Strings.SettingsTitle, string.Format(Strings.SettingsCornerInvalid, built.Row.Label, error));
            if (!_window.IsClosed) built.Main.Focus(FocusState.Programmatic);
            return;
        }

        AppSettings.Replace(AppSettings.Current.With(changes));
        // Never lose settings silently (spec 05 §5.2): say so here, where the user is looking.
        if (!AppSettings.Save())
        {
            await MessageAsync(Strings.SettingsNotWritableTitle, AppSettings.Unreadable
                ? Strings.SettingsUnreadable
                : string.Format(Strings.SettingsNotWritableDetail, AppSettings.FilePath));
            // The app may have been told to exit while the message was up.
            if (_window.IsClosed) return;
        }

        var wanted = AutostartWanted;
        if (wanted != _autostartWas)
        {
            string? problem = Autostart.Apply(wanted) switch
            {
                AutostartResult.Done => null,
                AutostartResult.Declined => Strings.AutostartDeclined,
                AutostartResult.NotAdministrator => Strings.AutostartNotAdministrator,
                _ => Strings.AutostartFailed,
            };
            if (problem is not null) await MessageAsync(Strings.SettingsTitle, problem);
            if (_window.IsClosed) return;
        }

        var applied = _applied;
        _window.Close();
        applied();
    }

    /// <summary>A message inside the window; recorded instead while the self-test runs.</summary>
    private async Task MessageAsync(string title, string text)
    {
        if (Dialogs.Silent || _window.XamlRoot is null)
        {
            Dialogs.Warn(_window.Handle, title, text);
            return;
        }
        var dialog = new ContentDialog
        {
            XamlRoot = _window.XamlRoot,
            Style = FluentWindow.Style("DefaultContentDialogStyle"),
            Title = title,
            Content = FluentWindow.Text(text, "BodyTextBlockStyle"),
            CloseButtonText = Strings.SettingsOk,
            DefaultButton = ContentDialogButton.Close,
        };
        await dialog.ShowAsync();
    }

    /// <summary>Resets the controls of the page in view; like any other change it needs OK.</summary>
    private void RestoreDefaults()
    {
        var page = _rows.Where(r => r.Page == _page).ToList();
        Show(new Settings(), page);
        // Every row on the page now counts as changed, whatever it shows.
        foreach (var built in page) built.ShownState = null;
        if (page.Any(r => r.Row.Key == AutostartKey)) ShowAutostart(AutostartMode.Off);
    }

    private void OnLanguageChanged()
    {
        if (_window.IsClosed) return;
        _window.ApplyLanguage();
        ApplyTexts();
    }

    /// <summary>Every text the window shows, the title first, in a fixed order: for the self-test's language checks.</summary>
    public List<string> Texts()
    {
        var texts = new List<string> { Strings.SettingsTitle };
        texts.AddRange(_navigationItems.Select(i => i.Content as string ?? ""));
        texts.Add(_pageTitle.Text);
        texts.AddRange(new[] { _defaultsButton, _okButton, _cancelButton }.Select(b => b.Content as string ?? ""));
        foreach (var built in _rows)
        {
            if (built.LabelText is { } label) texts.Add(label.Text);
            if (built.DescriptionText is { Visibility: Visibility.Visible } description) texts.Add(description.Text);
            switch (built.Main)
            {
                case InfoBar bar: texts.Add(bar.Message); break;
                case TextBox { PlaceholderText.Length: > 0 } box: texts.Add(box.PlaceholderText); break;
                case ComboBox combo: texts.AddRange(combo.Items.Select(i => i as string ?? "")); break;
            }
            if (built.Extra is Button { Content: string browse }) texts.Add(browse);
        }
        return texts;
    }

    private void OnClosed()
    {
        Lang.Changed -= OnLanguageChanged;
        // Remember it for the next time.
        var bounds = _window.Bounds;
        _lastPosition = new PointI(bounds.X, bounds.Y);
        _lastPage = Math.Max(0, _page);
        if (ReferenceEquals(Current, this)) Current = null;
    }

    private static void OpenFile()
    {
        if (!File.Exists(AppSettings.FilePath)) AppSettings.Save();
        if (Dialogs.Silent)
        {
            Dialogs.Open(AppSettings.FilePath);
            return;
        }
        try
        {
            // Always a text editor, whatever program the user has set for .json files.
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppSettings.FilePath}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not open the settings file: {ex.GetType().Name}");
        }
    }

    private async Task BrowseAsync(TextBox target)
    {
        try
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FolderPicker(_window.AppWindow.Id);
            var folder = await picker.PickSingleFolderAsync();
            if (folder is not null && !_window.IsClosed) target.Text = folder.Path;
        }
        catch (Exception ex)
        {
            Log.Warn($"The folder picker failed: {ex.GetType().Name}");
        }
    }

    // ---- For the self-test ----

    /// <summary>Light, dark or the system's theme, for pictures of the window in both.</summary>
    public ElementTheme Theme
    {
        get => _window.Theme;
        set => _window.Theme = value;
    }

    /// <summary>The setting keys with a control on a page, in order.</summary>
    public IReadOnlyList<string> KeysOn(int page) => [.. _rows.Where(r => r.Page == page && IsSetting(r.Row)).Select(r => r.Row.Key)];

    /// <summary>How many rows the pages have, sections and messages included.</summary>
    public int RowCount => _rows.Count;

    /// <summary>True when the key has a control that is bound to a setting this build knows.</summary>
    public bool IsBound(string key) => Find(key) is { } built && IsEnabled(built);

    /// <summary>True when the key's control is part of what the window shows right now.</summary>
    /// <summary>Whether the page in view has been laid out and is on the screen, for the self-test's pictures.</summary>
    public bool PageReady => !_window.IsClosed && _page >= 0 && _pageContent[_page].IsLoaded && _pageContent[_page].ActualHeight > 0;

    public bool IsShown(string key) => Find(key) is { } built && !_window.IsClosed && PInvoke.IsWindowVisible(_window.Handle)
        && ReferenceEquals(_scroller.Content, _pageContent[built.Page]) && built.Main.Visibility == Visibility.Visible;

    /// <summary>What the key's control shows, in the form the settings file would hold it.</summary>
    public string? Shown(string key)
    {
        if (Find(key) is not { } built) return null;
        return built.Main switch
        {
            ToggleSwitch toggle => toggle.IsOn ? "true" : "false",
            ComboBox combo => combo.SelectedIndex is var i && i >= 0 && i < built.Row.Choices.Length ? built.Row.Choices[i].Value : null,
            NumberBox number => NumberText(number),
            TextBox box => box.Text,
            _ => built.Hotkey?.Value,
        };
    }

    /// <summary>Changes the key's control the way a person would, without touching the settings.</summary>
    public bool Enter(string key, string value)
    {
        if (Find(key) is not { } built) return false;
        switch (built.Main)
        {
            case ToggleSwitch toggle:
                toggle.IsOn = value == "true";
                return true;
            case ComboBox combo:
                int index = Array.FindIndex(built.Row.Choices, c => c.Value == value);
                if (index < 0) return false;
                combo.SelectedIndex = index;
                return true;
            case NumberBox number:
                SetNumber(number, value);
                return true;
            case TextBox box:
                box.Text = value;
                return true;
            default:
                if (built.Hotkey is not { } hotkey) return false;
                // The field only ever holds shortcuts it could have recorded.
                if (value.Length > 0 && !Hotkey.TryParse(value, out _)) return false;
                hotkey.Value = value.Length == 0 ? "" : (Hotkey.TryParse(value, out var parsed) ? parsed.ToString() : value);
                return true;
        }
    }

    public void PressOk() => Confirm();

    public void PressDefaults() => RestoreDefaults();
}
