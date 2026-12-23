using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using ScreenShotX.App.Fluent;
using Windows.System;

namespace ScreenShotX.App;

// The kinds of rows the pages are made of.
internal sealed partial class SettingsWindow
{
    private sealed class Page(string title, string glyph, Func<Group[]> make)
    {
        private Group[]? _groups;
        public string Title => title;
        public string Glyph => glyph;
        /// <summary>What is on the page, made when the page is first shown.</summary>
        public Group[] Groups => _groups ??= make();
        public IEnumerable<Row> Rows => Groups.SelectMany(g => g.Rows);
        public StackPanel? Content;
    }

    /// <summary>Rows that belong together. A folded group shows only its title until it is opened.</summary>
    private sealed record Group(string Title, bool Folded, Row[] Rows);

    /// <summary>
    /// One line of a page. What its control holds is handled as text, in the form the settings
    /// file would hold it: <see cref="Get"/> and <see cref="Set"/> are the control's side,
    /// <see cref="Read"/> and <see cref="Write"/> the settings' side.
    /// </summary>
    private sealed class Row(string label, FrameworkElement control, params string[] keys)
    {
        public string Label => label;
        public FrameworkElement Control => control;
        /// <summary>What the self-test calls a row that stands for no setting.</summary>
        public string? Name;
        /// <summary>The settings the row stands for, as the file names them.</summary>
        public string[] Keys => keys;
        /// <summary>The smaller second line of text.</summary>
        public TextBlock Note { get; } = FluentWindow.Text("", "SsxDescriptionStyle");
        /// <summary>The second line as it is now, and whether it says that something is wrong.</summary>
        public Func<(string? Text, bool Problem)> Describe = () => (null, false);
        public Func<string> Get = () => "";
        public Action<string> Set = _ => { };
        public Func<Settings, string> Read = _ => "";
        public Func<string, KeyValuePair<string, JsonNode?>[]> Write = _ => [];
        /// <summary>For a value that is not kept in the settings: what a change does.</summary>
        public Action<string>? Apply;
    }

    private static Group Section(string title, params Row[] rows) => new(title, false, rows);
    private static Group Folded(string title, params Row[] rows) => new(title, true, rows);

    /// <summary>A row for one setting.</summary>
    private static Row Bound(string key, string label, string? description, FrameworkElement control) => new(label, control, key)
    {
        Describe = () => (description, false),
        Read = s => Plain(s.Value(key)),
        Write = text => Typed(text, AppSettings.Current.Value(key)) is { } value ? [new(key, value)] : [],
    };

    private Row Check(string key, string label, string? description = null)
    {
        var toggle = new ToggleSwitch { MinWidth = 0, OnContent = "", OffContent = "", Margin = new Thickness(0, 0, -12, 0) };
        var row = Bound(key, label, description, toggle);
        row.Get = () => toggle.IsOn ? "true" : "false";
        row.Set = text => toggle.IsOn = text == "true";
        toggle.Toggled += (_, _) => Commit(row);
        return row;
    }

    private Row Number(string key, string label, string? description = null)
    {
        var (min, max) = Settings.Range(key);
        var box = NumberField.Make(min, max, NumberBoxSpinButtonPlacementMode.Compact);
        box.Width = 120;
        var row = Bound(key, label, description, box);
        row.Get = () => Whole(NumberField.Typed(box));
        row.Set = text => NumberField.Show(box, double.Parse(text, CultureInfo.InvariantCulture));
        box.ValueChanged += (_, e) => Take(row, Whole(double.IsNaN(e.NewValue) ? null : e.NewValue));
        WhileTyping(box, row);
        return row;

        static string Whole(double? number) => number is { } n ? Math.Round(n).ToString("0", CultureInfo.InvariantCulture) : "";
    }

    /// <param name="emptyMeansDefault">An emptied field means the default, not an empty text.</param>
    private Row Text(string key, string label, string? description = null, bool emptyMeansDefault = false)
    {
        var box = new TextBox { Width = 280 };
        return Field(box, Bound(key, label, description, box), emptyMeansDefault);
    }

    /// <param name="section">What is saved there: read out with the label, which is the same for every folder.</param>
    private Row Folder(string key, string section)
    {
        var box = new TextBox { Width = 220 };
        var browse = new Button { Content = Strings.SettingsBrowse };
        var row = Field(box, Bound(key, Strings.SettingsFolder, null, Beside(box, browse)), emptyMeansDefault: true);
        AutomationProperties.SetName(box, $"{section}: {row.Label}");
        AutomationProperties.SetName(browse, $"{section}: {Strings.SettingsBrowse}");
        browse.Click += async (_, _) => await BrowseAsync(box, row);
        return row;
    }

    private Row Field(TextBox box, Row row, bool emptyMeansDefault)
    {
        var write = row.Write;
        if (emptyMeansDefault) row.Write = text => text.Length > 0 ? write(text) : [new(row.Keys[0], new Settings().Value(row.Keys[0]))];
        row.Get = () => box.Text.Trim();
        row.Set = text => box.Text = text;
        AutomationProperties.SetName(box, row.Label);
        WhileTyping(box, row);
        return row;
    }

    private Row Choice(string key, string label, string? description, params (string Value, string Label)[] choices)
    {
        var combo = new ComboBox { MinWidth = 180, MaxWidth = 280 };
        return Choosing(combo, Bound(key, label, description, combo), choices);
    }

    /// <summary>One choice that stands for the values of several settings, which only make sense together.</summary>
    /// <param name="values">For each choice the values of the keys, in their order.</param>
    private Row Combined(string[] keys, string label, params (string[] Values, string Label)[] choices)
    {
        var combo = new ComboBox { MinWidth = 180, MaxWidth = 280 };
        var row = new Row(label, combo, keys)
        {
            Read = s =>
            {
                string[] now = [.. keys.Select(k => Plain(s.Value(k)))];
                // Values that no choice stands for: the first setting switches the matter on or off.
                var choice = choices.FirstOrDefault(c => c.Values.SequenceEqual(now), choices.First(c => c.Values[0] == now[0]));
                return string.Join(' ', choice.Values);
            },
            Write = text => [.. keys.Zip(text.Split(' '), (key, value) => KeyValuePair.Create(key, Typed(value, AppSettings.Current.Value(key))))],
        };
        return Choosing(combo, row, [.. choices.Select(c => (string.Join(' ', c.Values), c.Label))]);
    }

    private Row Choosing(ComboBox combo, Row row, (string Value, string Label)[] choices)
    {
        var values = choices.Select(c => c.Value).ToList();
        foreach (var choice in choices) combo.Items.Add(choice.Label);
        row.Get = () => combo.SelectedIndex >= 0 ? values[combo.SelectedIndex] : "";
        row.Set = text =>
        {
            // A value written into the file by hand that is none of the choices is one more.
            if (text.Length > 0 && !values.Contains(text))
            {
                values.Add(text);
                combo.Items.Add(text);
            }
            combo.SelectedIndex = values.IndexOf(text);
        };
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedIndex >= 0) Commit(row);
        };
        return row;
    }

    private Row Shortcut(string action, string label)
    {
        var field = new HotkeyBox(label);
        var row = Bound("hotkeys." + action, label, null, field.Root);
        row.Get = () => field.Value;
        row.Set = text => field.Value = text;
        row.Describe = () => _host.HotkeyProblem(action) is { } problem ? (problem, true) : (null, false);
        field.Changed += () => Commit(row);
        return row;
    }

    /// <summary>A row without a value: buttons, and a second line that says what they are about.</summary>
    private static Row Buttons(string label, Func<string?> note, params (string Label, Action Click)[] buttons)
    {
        var made = new List<Button>();
        foreach (var (text, click) in buttons)
        {
            var button = new Button { Content = text };
            button.Click += (_, _) => click();
            AutomationProperties.SetName(button, $"{label}: {text}");
            made.Add(button);
        }
        return new Row(label, Beside([.. made])) { Describe = () => (note(), false) };
    }

    private static StackPanel Beside(params FrameworkElement[] controls)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls) panel.Children.Add(control);
        return panel;
    }

    /// <summary>What is typed counts when the field is left, with Enter, or when the window closes; Esc takes it back.</summary>
    private void WhileTyping(Control field, Row row)
    {
        field.GotFocus += (_, _) => _editing = row;
        field.LostFocus += (_, _) =>
        {
            if (_editing != row) return;
            _editing = null;
            Commit(row);
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Enter)
            {
                Commit(row);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Escape && row.Get() != row.Read(AppSettings.Current))
            {
                Show(row);
                e.Handled = true;
            }
        };
    }

    /// <summary>A JSON value as the text a field shows: a string without its quotes, anything else as written.</summary>
    private static string Plain(JsonNode? value) =>
        value is null ? "" : value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

    /// <summary>A control's text in the JSON type the setting has; null when it is not of that type.</summary>
    private static JsonNode? Typed(string text, JsonNode? like) => like?.GetValueKind() switch
    {
        JsonValueKind.Number => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : null,
        JsonValueKind.True or JsonValueKind.False => text == "true",
        _ => text,
    };
}
