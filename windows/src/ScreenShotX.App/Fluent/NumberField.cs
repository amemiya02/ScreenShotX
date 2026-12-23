using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Globalization.NumberFormatting;

namespace ScreenShotX.App.Fluent;

/// <summary>
/// The number a <see cref="NumberBox"/> shows. The box takes over what is typed only when it is
/// left, and says that its value has changed before its text has: whoever needs the number while
/// it is typed has to look into the text box inside.
/// </summary>
internal static class NumberField
{
    private static readonly DecimalFormatter Format = new() { IntegerDigits = 1, FractionDigits = 0, IsGrouped = false };

    /// <param name="place">Where the buttons for one more and one less are.</param>
    /// <param name="corrects">Whether a number out of range becomes the nearest one in it; otherwise it stays, for the window to say so.</param>
    public static NumberBox Make(double min, double max, NumberBoxSpinButtonPlacementMode place = NumberBoxSpinButtonPlacementMode.Hidden, bool corrects = true) => new()
    {
        Minimum = min, Maximum = max, SmallChange = 1, LargeChange = 10, SpinButtonPlacementMode = place,
        ValidationMode = corrects ? NumberBoxValidationMode.InvalidInputOverwritten : NumberBoxValidationMode.Disabled, NumberFormatter = Format,
    };

    /// <summary>The number as it stands in the field, not checked against its limits; null when it is none.</summary>
    public static double? Typed(NumberBox box) =>
        Inside(box) is { } text ? Format.ParseDouble(text.Text.Trim()) : double.IsNaN(box.Value) ? null : box.Value;

    /// <summary>Shows a number, also in place of something typed that the box has not taken over.</summary>
    public static void Show(NumberBox box, double value)
    {
        box.Value = value;
        if (Inside(box) is { } text) text.Text = box.Text;
    }

    /// <summary>The text box inside; null before the box was on the screen.</summary>
    public static TextBox? Inside(DependencyObject box)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(box); i++)
        {
            var child = VisualTreeHelper.GetChild(box, i);
            if ((child as TextBox ?? Inside(child)) is { } text) return text;
        }
        return null;
    }
}
