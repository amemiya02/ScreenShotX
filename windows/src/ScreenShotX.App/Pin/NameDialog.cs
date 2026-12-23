using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App.Pin;

/// <summary>Asks for the name of a pin group, new or existing (spec 03 §3.5).</summary>
internal static partial class NameDialog
{
    private const int MaxLength = 60;

    // One question at a time: a new one replaces one that was left open.
    private static FluentForm? _open;

    /// <param name="problem">Why a name cannot be taken, or null. Said under the field while it is typed.</param>
    /// <param name="named">Called with the name, trimmed; not when the window was cancelled.</param>
    public static void Ask(string title, string initial, Func<string, string?> problem, Action<string> named)
    {
        bool answered = false;
        Intercept(initial, problem, named, ref answered);
        if (answered) return;
        XamlHost.Open(title, () => Open(title, initial, problem, named));
    }

    private static void Open(string title, string initial, Func<string, string?> problem, Action<string> named)
    {
        _open?.Close();
        XamlHost.Ensure();
        var name = new TextBox { Text = initial, MaxLength = MaxLength };
        var wrong = FluentWindow.Text("", "SsxProblemStyle");
        wrong.Visibility = Visibility.Collapsed;
        var content = new StackPanel { Spacing = 4 };
        content.Children.Add(FluentForm.Labelled(Strings.GroupNameLabel, name));
        content.Children.Add(wrong);

        var form = new FluentForm(title, 360, 190, content, Strings.SettingsOk,
            confirm: IsUsable, closed: confirmed =>
            {
                _open = null;
                // Later: what follows may show something of its own, and this window is still closing.
                string typed = name.Text.Trim();
                if (confirmed) UiThread.Post(() => named(typed));
            }, topMost: true);
        name.TextChanged += (_, _) => IsUsable();
        name.Loaded += (_, _) =>
        {
            name.Focus(FocusState.Programmatic);
            name.SelectAll();
        };
        _open = form;
        form.Show();

        bool IsUsable()
        {
            string typed = name.Text.Trim();
            string? why = typed.Length > 0 ? problem(typed) : null;
            wrong.Text = why ?? "";
            wrong.Visibility = why is null ? Visibility.Collapsed : Visibility.Visible;
            return typed.Length > 0 && why is null;
        }
    }

    static partial void Intercept(string initial, Func<string, string?> problem, Action<string> named, ref bool answered);
}
