using Microsoft.UI.Xaml.Controls;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App;

/// <summary>Shown while an update is downloaded: how far it is, and Cancel (06 §6.7).</summary>
internal sealed class UpdateProgressWindow
{
    private readonly FluentForm _form;
    private readonly TextBlock _text;
    private readonly ProgressBar _bar = new() { IsIndeterminate = true };
    private readonly string _version;
    private bool _done;

    private UpdateProgressWindow(string version, Action cancelled)
    {
        XamlHost.Ensure();
        _version = version;
        _text = FluentWindow.Text(string.Format(Strings.UpdateDownloading, version, ""), "BodyTextBlockStyle");
        var column = new StackPanel { Spacing = 12 };
        column.Children.Add(_text);
        column.Children.Add(_bar);
        _form = new FluentForm(Strings.UpdateTitle, 400, 180, column, main: null, confirm: null, closed: _ =>
        {
            if (!_done) cancelled();
        });
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_bar, Strings.UpdateTitle);
        if (!Dialogs.Silent) _form.Show();
    }

    /// <summary>Null when WinUI cannot be loaded: the update, which may put that right, goes on without a window.</summary>
    /// <param name="cancelled">Called when the window is closed before <see cref="Close"/> was.</param>
    public static UpdateProgressWindow? Open(string version, Action cancelled)
    {
        try
        {
            return new UpdateProgressWindow(version, cancelled);
        }
        catch (Exception ex)
        {
            Log.Error("The progress of the update cannot be shown", ex);
            return null;
        }
    }

    public void Close()
    {
        _done = true;
        _form.Close();
    }

    public HWND Handle => _form.Handle;

    /// <summary>How far the download is; without a total only the amount received is shown.</summary>
    public void Show(long received, long total)
    {
        const double megabyte = 1048576;
        string amount = total > 0
            ? string.Format(Strings.UpdateProgressOf, received / megabyte, total / megabyte)
            : string.Format(Strings.UpdateProgressSoFar, received / megabyte);
        _text.Text = string.Format(Strings.UpdateDownloading, _version, amount);
        _bar.IsIndeterminate = total <= 0;
        if (total > 0) _bar.Value = Math.Clamp(received * 100.0 / total, 0, 100);
    }

    /// <summary>The package is checked and put in place: this cannot be cancelled.</summary>
    public void ShowInstalling()
    {
        _text.Text = string.Format(Strings.UpdateInstalling, _version);
        _bar.IsIndeterminate = true;
        _form.CanCancel = false;
    }
}
