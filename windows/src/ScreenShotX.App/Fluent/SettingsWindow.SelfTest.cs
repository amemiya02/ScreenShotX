using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App;

// What the self-test does to the preferences, and asks of them.
internal sealed partial class SettingsWindow
{
    /// <summary>Light, dark or the system's theme, for pictures of the window in both.</summary>
    public ElementTheme Theme
    {
        set => _window.Theme = value;
    }

    public int PageCount => _pages.Length;

    public int CurrentPage => _page;

    /// <summary>Whether the page in view has been laid out and is on the screen.</summary>
    public bool PageReady => _pages[_page].Content is { IsLoaded: true, ActualHeight: > 0 };

    /// <summary>The settings that have a control on a page, in order.</summary>
    public IReadOnlyList<string> KeysOn(int page) => [.. _pages[page].Rows.SelectMany(r => r.Keys)];

    /// <summary>Opens the folded groups of the page in view.</summary>
    public void OpenFolded()
    {
        foreach (var folded in _pages[_page].Content!.Children.OfType<Expander>()) folded.IsExpanded = true;
    }

    /// <summary>Shows the end of the page in view; false when all of it is in view already.</summary>
    public bool ScrollDown()
    {
        _scroller.UpdateLayout();
        return _scroller.ScrollableHeight > 0 && _scroller.ChangeView(null, _scroller.ScrollableHeight, null, disableAnimation: true);
    }

    public void Resize(int width, int height) => _window.AppWindow.Resize(new global::Windows.Graphics.SizeInt32(width, height));

    /// <summary>The rows of the page in view whose control does not get the room it needs, with its folded groups open.</summary>
    public IReadOnlyList<string> CutOff()
    {
        OpenFolded();
        _scroller.UpdateLayout();
        return [.. _pages[_page].Rows.Where(row => Ends(row.Control) > ((Grid)row.Control.Parent).ActualWidth).Select(row => row.Label)];

        // A parent hides what goes beyond it, and says nothing.
        static double Ends(FrameworkElement control) => (control as Panel)?.Children.OfType<FrameworkElement>().Append(control).Max(Right) ?? Right(control);
        static double Right(FrameworkElement part)
        {
            var line = part;
            while (line is not Grid { Parent: StackPanel }) line = (FrameworkElement)line.Parent;
            return part.TransformToVisual(line).TransformPoint(new(part.ActualWidth + Math.Min(part.Margin.Right, 0), 0)).X + ((Grid)line).Padding.Right;
        }
    }

    /// <summary>What the message bar says, or null when it is not there.</summary>
    public string? Notice => _notice.IsOpen ? _notice.Message : null;

    /// <summary>Every text of the window: titles, labels, second lines and choices.</summary>
    public IEnumerable<string> Texts() => _pages.SelectMany(p => p.Groups.SelectMany(g => g.Rows
            .SelectMany(r => new[] { r.Label, r.Describe().Text ?? "" }.Concat((r.Control as ComboBox)?.Items.OfType<string>() ?? []))
            .Prepend(g.Title)).Prepend(p.Title))
        .Append(Strings.SettingsTitle);

    /// <summary>What the control of a setting shows.</summary>
    public string? Shown(string key) => Find(key)?.Get();

    /// <summary>What stands in the number field of a setting, letter by letter.</summary>
    public string? Typed(string key) => NumberField.Inside(Find(key)!.Control)?.Text;

    /// <summary>Changes the control of a setting the way a person would.</summary>
    public void Enter(string key, string value)
    {
        Commit(Type(key, value));
    }

    /// <summary>Fills in the control of a setting without leaving it.</summary>
    private Row Type(string key, string value)
    {
        var row = Find(key) ?? throw new KeyNotFoundException(key);
        if (row.Control is NumberBox box)
        {
            OpenFolded();
            _scroller.UpdateLayout();
            NumberField.Inside(box)!.Text = value;
        }
        else row.Set(value);
        return row;
    }

    /// <summary>What a press of the buttons in a number field, or of an arrow key, does.</summary>
    public void Step(string key, double value) => ((NumberBox)Find(key)!.Control).Value = value;

    /// <summary>Closes the window while the field of a setting is still being typed in.</summary>
    public void CloseWhileTyping(string key, string value)
    {
        _editing = Type(key, value);
        _window.Close();
    }

    public void PressDefaults() => RestoreDefaults();

    public void PressUndo()
    {
        if (_notice is { IsOpen: true, ActionButton: Button undo })
            ((IInvokeProvider)new ButtonAutomationPeer(undo).GetPattern(PatternInterface.Invoke)).Invoke();
    }

    private Row? Find(string key)
    {
        int page = Array.FindIndex(_pages, p => p.Rows.Any(r => r.Keys.Contains(key) || r.Name == key));
        if (page < 0) return null;
        SelectPage(page);
        return _pages[page].Rows.First(r => r.Keys.Contains(key) || r.Name == key);
    }
}
