using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ScreenShotX.App.Fluent;

namespace ScreenShotX.App;

internal sealed partial class CustomCaptureWindow
{
    public void Fill(CaptureRegion region, RectI area, double delay, bool copy)
    {
        _region.SelectedIndex = Array.IndexOf(Regions, region);
        _form.UpdateLayout();
        foreach (var (box, value) in new[] { (_x, area.X), (_y, area.Y), (_width, area.Width), (_height, area.Height), (_delay, delay) }) Type(box, value);
        _copy.IsChecked = copy;

        // Typed in, and the field not left yet.
        static void Type(NumberBox box, double value)
        {
            if (NumberField.Inside(box) is { } text) text.Text = value.ToString(CultureInfo.InvariantCulture);
            else box.Value = value;
        }
    }

    public (bool Position, bool Size) Asks => (_position.Visibility == Visibility.Visible, _size.Visibility == Visibility.Visible);

    public string? Problem => _problem.Visibility == Visibility.Visible ? _problem.Text : null;

    public double Overflow => _form.Overflow;

    /// <summary>Goes from the delay to the next control: that is when a number field looks at what was typed.</summary>
    public void LeaveField()
    {
        NumberField.Inside(_delay)?.Focus(FocusState.Keyboard);
        _copy.Focus(FocusState.Keyboard);
    }

    public void PressOk() => _form.PressMain();
}
