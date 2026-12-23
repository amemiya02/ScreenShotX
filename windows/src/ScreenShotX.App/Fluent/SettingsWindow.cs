using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Shapes;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App;

/// <summary>What the preferences window needs from the running app.</summary>
/// <param name="Applied">Puts changed settings into effect: shortcuts and hot corners.</param>
/// <param name="CheckUpdates">Looks for a newer version now, and answers in any case.</param>
/// <param name="HotkeyProblem">Why the shortcut of an action does not work, or null.</param>
internal sealed record SettingsHost(Action Applied, Action CheckUpdates, Func<string, string?> HotkeyProblem);

/// <summary>
/// The preferences window (spec 05 §5.6), in WinUI: a navigation pane with the pages, each a
/// column of groups made from the table in <see cref="MakePages"/> when it is first shown.
/// A change is in effect and saved as soon as it is made.
/// </summary>
internal sealed partial class SettingsWindow
{
    // Sizes in device-independent units.
    private const int WindowWidth = 920, WindowHeight = 700, MinWidth = 480, MinHeight = 400;
    private const double ContentMaxWidth = 780, StackedWidth = 460;

    // Where the window was and which page it showed, for as long as the app runs.
    private static PointI? _lastPosition;
    private static int _lastPage;

    private readonly SettingsHost _host;
    private readonly FluentWindow _window;
    private Page[] _pages = [];
    private NavigationView _navigation = null!;
    private ScrollViewer _scroller = null!;
    private TextBlock _title = null!;
    private InfoBar _notice = null!;
    private int _page;
    /// <summary>The row whose field the user is typing in: not overwritten, and taken over when the window closes.</summary>
    private Row? _editing;

    private SettingsWindow(SettingsHost host)
    {
        _host = host;
        long start = Stopwatch.GetTimestamp();
        // Back where it was, unless that is no longer on any screen.
        var at = _lastPosition is { } last && Monitors.Enumerate().Any(m => m.Bounds.Contains(new PointI(last.X + 40, last.Y + 10))) ? _lastPosition : null;
        _window = new FluentWindow(Strings.SettingsTitle, WindowWidth, WindowHeight, MinWidth, MinHeight, at);
        _window.Closed += OnClosed;
        Lang.Changed += OnLanguageChanged;
        _page = _lastPage;
        Build();
        LoadAutostart();
        _window.Show();
        Log.Info($"Preferences built in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
    }

    public static SettingsWindow? Current { get; private set; }

    /// <summary>The window's handle, for the Win32 side and for the self-test's pictures.</summary>
    public HWND Handle => _window.IsClosed ? default : _window.Handle;

    /// <summary>Opens the window, or brings it to the front if it is already open.</summary>
    public static void Open(SettingsHost host)
    {
        if (Current is { } existing)
        {
            existing._window.BringToFront();
            return;
        }
        XamlHost.Open(Strings.SettingsTitle, () => Current = new SettingsWindow(host), Strings.SettingsFailed);
    }

    public static void CloseIfOpen() => Current?._window.Close();

    // ---- Layout ----

    /// <summary>Makes everything in the window, in the current language.</summary>
    private void Build()
    {
        _editing = null;
        _pages = MakePages();
        _title = FluentWindow.Text("", "TitleTextBlockStyle", wrap: false);
        _title.Margin = new Thickness(36, 20, 36, 8);
        _notice = new InfoBar { IsOpen = false, Margin = new Thickness(36, 0, 36, 8), MaxWidth = ContentMaxWidth, HorizontalAlignment = HorizontalAlignment.Left };
        _scroller = new ScrollViewer { HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false };

        var content = new Grid();
        foreach (var child in new FrameworkElement[] { _title, _notice, _scroller })
        {
            content.RowDefinitions.Add(new RowDefinition { Height = child == _scroller ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetRow(child, content.Children.Count);
            content.Children.Add(child);
        }
        _navigation = new NavigationView
        {
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            IsSettingsVisible = false,
            IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
            IsTitleBarAutoPaddingEnabled = false,
            OpenPaneLength = 220,
            CompactModeThresholdWidth = 0,
            ExpandedModeThresholdWidth = 760,
            Content = content,
        };
        // Esc closes the window, unless a control used it first (a field being edited, an open list, a dialog).
        _navigation.KeyDown += (_, e) =>
        {
            if (e.Key != global::Windows.System.VirtualKey.Escape || e.Handled) return;
            e.Handled = true;
            _window.Close();
        };
        foreach (var page in _pages)
            _navigation.MenuItems.Add(new NavigationViewItem { Icon = FluentWindow.Glyph(page.Glyph), Content = page.Title });
        _navigation.SelectionChanged += (_, _) => ShowPage(_navigation.MenuItems.IndexOf(_navigation.SelectedItem));
        _window.Body = _navigation;
        SelectPage(Math.Clamp(_page, 0, _pages.Length - 1));
        if (!AppSettings.CanWrite()) SayNotSaved();
    }

    public void SelectPage(int page) => _navigation.SelectedItem = _navigation.MenuItems[page];

    private void ShowPage(int index)
    {
        if (index < 0) return;
        _page = index;
        var page = _pages[index];
        _title.Text = page.Title;
        _scroller.Content = page.Content ??= Column(page);
        _scroller.ChangeView(null, 0, null, disableAnimation: true);
        // What the last page had to say does not concern this one; that nothing can be saved does.
        if (_notice.IsClosable) _notice.IsOpen = false;
    }

    private StackPanel Column(Page page)
    {
        var column = new StackPanel { Padding = new Thickness(36, 0, 36, 32), MaxWidth = ContentMaxWidth + 72, HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var group in page.Groups)
        {
            var list = new StackPanel();
            foreach (var row in group.Rows)
            {
                if (list.Children.Count > 0) list.Children.Add(new Rectangle { Style = FluentWindow.Style("SsxDividerStyle") });
                list.Children.Add(Line(row));
                Show(row);
            }
            if (group.Folded)
            {
                column.Children.Add(new Expander
                {
                    Header = group.Title, Content = list, Padding = default, Margin = new Thickness(0, 24, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                });
                continue;
            }
            var title = FluentWindow.Text(group.Title, "BodyStrongTextBlockStyle");
            title.Margin = new Thickness(1, column.Children.Count == 0 ? 8 : 24, 0, 8);
            column.Children.Add(title);
            column.Children.Add(new Border { Style = FluentWindow.Style("SsxGroupStyle"), Child = list });
        }
        var defaults = new HyperlinkButton { Content = Strings.SettingsDefaultsPage, Margin = new Thickness(-11, 16, 0, 0) };
        defaults.Click += (_, _) => RestoreDefaults();
        column.Children.Add(defaults);
        return column;
    }

    /// <summary>One row: what it is about on the left, its control on the right, or below when there is little room.</summary>
    private static Grid Line(Row row)
    {
        var line = new Grid { Padding = new Thickness(16, 8, 16, 8), MinHeight = 52, ColumnSpacing = 24, RowSpacing = 8 };
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Auto) });
        line.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(FluentWindow.Text(row.Label, "SsxHeaderStyle"));
        text.Children.Add(row.Note);
        line.Children.Add(text);
        row.Control.VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(row.Control);
        AutomationProperties.SetName(row.Control, row.Label);
        void Arrange(bool stacked)
        {
            Grid.SetRow(row.Control, stacked ? 1 : 0);
            Grid.SetColumn(row.Control, stacked ? 0 : 1);
            // Alone in its row it may have all of it, the gap between the columns included.
            Grid.SetColumnSpan(text, stacked ? 2 : 1);
            Grid.SetColumnSpan(row.Control, stacked ? 2 : 1);
            row.Control.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        }
        Arrange(false);
        // A switch fits beside its text at any width.
        if (row.Control is not ToggleSwitch)
            line.SizeChanged += (_, e) =>
            {
                if (e.NewSize.Width < StackedWidth != e.PreviousSize.Width is > 0 and < StackedWidth) Arrange(e.NewSize.Width < StackedWidth);
            };
        return line;
    }

    // ---- Values ----

    private static void Show(Row row)
    {
        row.Set(row.Read(AppSettings.Current));
        var (note, problem) = row.Describe();
        row.Note.Text = note ?? "";
        row.Note.Style = FluentWindow.Style(problem ? "SsxProblemStyle" : "SsxDescriptionStyle");
        row.Note.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Shows what is in effect now: after a change here, in the file, or by a command.</summary>
    public void Refresh()
    {
        if (_window.IsClosed) return;
        foreach (var row in Rows)
            if (row != _editing) Show(row);
    }

    private IEnumerable<Row> Rows => _pages.Where(p => p.Content is not null).SelectMany(p => p.Rows);

    /// <summary>Takes over what a row's control holds.</summary>
    private void Commit(Row row) => Take(row, row.Get());

    private void Take(Row row, string text)
    {
        if (text == row.Read(AppSettings.Current))
        {
            // Typed another way than it is understood, 5.4 for 5.
            if (_editing != row) Show(row);
            return;
        }
        // What was typed is shown as it was understood, also while the field is still being edited:
        // a number in its range, an emptied folder as the default, and what means nothing as it was.
        bool editing = _editing == row;
        if (editing) _editing = null;
        if (row.Apply is { } apply) apply(text);
        else if (row.Write(text) is { Length: > 0 } changes) Change(changes);
        else Show(row);
        if (editing) _editing = row;
    }

    /// <returns>Whether the change is in the file, too.</returns>
    private bool Change(IEnumerable<KeyValuePair<string, JsonNode?>> changes)
    {
        AppSettings.Replace(AppSettings.Current.With(changes));
        bool saved = AppSettings.Save();
        if (!saved) SayNotSaved();
        else if (!_notice.IsClosable) _notice.IsOpen = false;
        _host.Applied();
        Refresh();
        return saved;
    }

    /// <summary>Puts the page in view back to its defaults, and offers the way back.</summary>
    private void RestoreDefaults()
    {
        var standard = new Settings();
        var keys = _pages[_page].Rows.SelectMany(r => r.Keys).ToList();
        KeyValuePair<string, JsonNode?>[] Values(Settings from) => [.. keys.Select(k => KeyValuePair.Create(k, from.Value(k)?.DeepClone()))];
        var before = Values(AppSettings.Current);
        _editing = null;
        if (!Change(Values(standard))) return;
        // Later: when the language has changed the window is first made anew.
        UiThread.Post(() =>
        {
            if (!_window.IsClosed) Say(Strings.SettingsDefaultsDone, InfoBarSeverity.Success, Strings.SettingsUndo, () => Change(before));
        });
    }

    // ---- Messages ----

    private void Say(string message, InfoBarSeverity severity, string? action = null, Action? click = null, bool stays = false)
    {
        Button? button = null;
        if (action is not null)
        {
            button = new Button { Content = action };
            button.Click += (_, _) =>
            {
                _notice.IsOpen = false;
                click?.Invoke();
            };
        }
        (_notice.Message, _notice.Severity, _notice.ActionButton, _notice.IsClosable) = (message, severity, button, !stays);
        _notice.IsOpen = true;
    }

    /// <summary>Settings are never lost silently (spec 05 §5.1): said for as long as it is so.</summary>
    private void SayNotSaved()
    {
        string why = AppSettings.ReadError is { } error ? Strings.SettingsProblem(error) : string.Format(Strings.SettingsNotWritable, AppSettings.FilePath);
        // What was typed last is taken over when the window closes; then there is no window to say it in.
        if (_window.IsClosed) Feedback.Notifier?.Invoke(Strings.SettingsNotWritableTitle, why, true, null);
        else Say(why, InfoBarSeverity.Warning, stays: true);
    }

    // ---- Start with Windows ----

    private enum AutostartState { Asking, Known, Unknown }

    private AutostartMode? _autostart;
    private AutostartState _autostartState;

    /// <summary>Asks the system, which can take a moment.</summary>
    private async void LoadAutostart()
    {
        _autostart = await OnWorker(Autostart.Read);
        _autostartState = _autostart is null ? AutostartState.Unknown : AutostartState.Known;
        Refresh();
    }

    private async void ApplyAutostart(AutostartMode wanted)
    {
        if (_autostart is not { } was) return;
        // The user may be asked for administrator rights meanwhile.
        (_autostart, _autostartState) = (wanted, AutostartState.Asking);
        Refresh();
        var result = await OnWorker(() => Autostart.Apply(was, wanted));
        // A change that failed may have been made by half.
        if (result != AutostartResult.Done) _autostart = await OnWorker(Autostart.Read);
        _autostartState = _autostart is null ? AutostartState.Unknown : AutostartState.Known;
        if (_window.IsClosed) return;
        Refresh();
        string? problem = result switch
        {
            AutostartResult.Done => null,
            AutostartResult.Declined => Strings.AutostartDeclined,
            AutostartResult.NotAdministrator => Strings.AutostartNotAdministrator,
            _ => Strings.AutostartFailed,
        };
        if (problem is not null) Say(problem, InfoBarSeverity.Error);
    }

    /// <summary>Does something slow away from this thread, and goes on on it.</summary>
    private static Task<T> OnWorker<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            var result = work();
            UiThread.Post(() => done.SetResult(result));
        });
        return done.Task;
    }

    // ---- The window ----

    // Later, because the change can come from one of the controls that are made anew.
    private void OnLanguageChanged() => UiThread.Post(() =>
    {
        if (_window.IsClosed) return;
        _window.Title = Strings.SettingsTitle;
        _window.ApplyLanguage();
        Build();
    });

    private void OnClosed()
    {
        if (_editing is { } row) Commit(row);
        _editing = null;
        Lang.Changed -= OnLanguageChanged;
        var bounds = _window.Bounds;
        _lastPosition = new PointI(bounds.X, bounds.Y);
        _lastPage = _page;
        Current = null;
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
            Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "notepad.exe"), $"\"{AppSettings.FilePath}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not open the settings file: {ex.GetType().Name}");
        }
    }

    private async Task BrowseAsync(TextBox field, Row row)
    {
        try
        {
            var picker = new Microsoft.Windows.Storage.Pickers.FolderPicker(_window.AppWindow.Id);
            string? folder = (await picker.PickSingleFolderAsync())?.Path;
            // The answer arrives on a thread of its own.
            UiThread.Post(() =>
            {
                if (folder is null || _window.IsClosed) return;
                field.Text = folder;
                Commit(row);
            });
        }
        catch (Exception ex)
        {
            Log.Warn($"The folder picker failed: {ex.GetType().Name}");
        }
    }
}
