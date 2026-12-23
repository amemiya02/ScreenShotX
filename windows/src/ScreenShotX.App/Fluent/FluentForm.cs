using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace ScreenShotX.App.Fluent;

/// <summary>
/// A small window that asks one thing: a column of content, a main button (also Enter) and Cancel
/// (also Esc). As high as its content, also when that changes.
/// </summary>
internal sealed partial class FluentForm
{
    private readonly FluentWindow _window;
    private readonly Button _main = new() { Style = FluentWindow.Style("AccentButtonStyle"), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Button _cancel = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer _scroller;
    private bool _confirmed;

    /// <param name="main">The main button's text; null for a window that only has Cancel.</param>
    /// <param name="confirm">What the main button does; the window closes when it returns true.</param>
    /// <param name="closed">Called when the window has gone, with whether it was confirmed.</param>
    public FluentForm(string title, int width, int height, FrameworkElement content, string? main, Func<bool>? confirm, Action<bool>? closed = null, bool topMost = false)
    {
        _window = new FluentWindow(title, width, height, width, 120, resizable: false);
        if (topMost && _window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;

        var buttons = new Grid { ColumnSpacing = 8, Margin = new Thickness(0, 8, 0, 0) };
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        buttons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // In the order the Tab key goes through them.
        if (main is not null)
        {
            _main.Content = main;
            _main.Click += (_, _) => Confirm();
            buttons.Children.Add(_main);
        }
        _cancel.Content = Strings.SettingsCancel;
        _cancel.Click += (_, _) => _window.Close();
        Grid.SetColumn(_cancel, 1);
        buttons.Children.Add(_cancel);

        var column = new StackPanel { Spacing = 12, Padding = new Thickness(24, 4, 24, 24), VerticalAlignment = VerticalAlignment.Top };
        column.Children.Add(content);
        column.Children.Add(buttons);
        column.SizeChanged += (_, e) => _window.FitHeight(e.NewSize.Height);
        column.KeyDown += (_, e) =>
        {
            if (e.Handled || e.Key is not (VirtualKey.Enter or VirtualKey.Escape)) return;
            e.Handled = true;
            if (e.Key == VirtualKey.Enter) Confirm();
            else if (_cancel.IsEnabled) _window.Close();
        };
        _window.Body = _scroller = new ScrollViewer { Content = column, HorizontalScrollMode = ScrollMode.Disabled, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, IsTabStop = false };
        // The title bar's button is one more way to cancel.
        _window.AppWindow.Closing += (_, e) => e.Cancel = !_cancel.IsEnabled;
        _window.Closed += () => closed?.Invoke(_confirmed);

        void Confirm()
        {
            if (confirm is null || !confirm()) return;
            _confirmed = true;
            _window.Close();
        }
    }

    public HWND Handle => _window.IsClosed ? default : _window.Handle;

    /// <summary>Whether Cancel, Esc and the title bar close the window.</summary>
    public bool CanCancel
    {
        set => _cancel.IsEnabled = value;
    }

    public void Show() => _window.Show();

    public void BringToFront() => _window.BringToFront();

    public void Close() => _window.Close();

    /// <summary>A label above a control, as Fluent forms have it.</summary>
    public static StackPanel Labelled(string label, FrameworkElement control)
    {
        var panel = new StackPanel { Spacing = 4 };
        panel.Children.Add(FluentWindow.Text(label, "BodyTextBlockStyle", wrap: false));
        panel.Children.Add(control);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, label);
        return panel;
    }
}
