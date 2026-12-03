namespace ScreenShotX.Core;

/// <summary>
/// Where the annotation toolbar and its buttons go (spec 02 §2.6): one row of buttons, and a
/// second row of colour swatches while a tool is selected. Pure geometry; drawing is elsewhere.
/// </summary>
public sealed class ToolbarLayout
{
    private ToolbarLayout(RectI bar, RectI[] buttons, RectI[] swatches)
    {
        Bar = bar;
        Buttons = buttons;
        Swatches = swatches;
    }

    /// <summary>The whole toolbar including padding and, if present, the swatch row.</summary>
    public RectI Bar { get; }
    public RectI[] Buttons { get; }
    public RectI[] Swatches { get; }

    /// <param name="selection">The selection the toolbar belongs to.</param>
    /// <param name="screen">The monitor the toolbar must stay inside.</param>
    /// <param name="buttonCount">Number of buttons in the first row.</param>
    /// <param name="swatchCount">Number of colour swatches in the second row; 0 for no second row.</param>
    /// <param name="button">Side of a button in pixels.</param>
    /// <param name="padding">Space around and between rows in pixels.</param>
    /// <param name="gap">Distance between the selection and the toolbar in pixels.</param>
    public static ToolbarLayout Compute(RectI selection, RectI screen, int buttonCount, int swatchCount,
        int button, int padding, int gap)
    {
        int width = buttonCount * button + padding * 2;
        int height = button + padding * 2 + (swatchCount > 0 ? button + padding : 0);

        // Right-aligned under the selection; above it when there is no room below; inside the
        // selection's bottom-right corner when there is no room above either.
        int x = selection.Right - width;
        int y = selection.Bottom + gap;
        if (y + height > screen.Bottom)
        {
            y = selection.Top - gap - height;
            if (y < screen.Top) y = selection.Bottom - gap - height;
        }
        x = Math.Clamp(x, screen.Left, Math.Max(screen.Left, screen.Right - width));
        y = Math.Clamp(y, screen.Top, Math.Max(screen.Top, screen.Bottom - height));

        var buttons = new RectI[buttonCount];
        for (int i = 0; i < buttonCount; i++)
            buttons[i] = new RectI(x + padding + i * button, y + padding, button, button);

        var swatches = new RectI[swatchCount];
        for (int i = 0; i < swatchCount; i++)
            swatches[i] = new RectI(x + padding + i * button, y + padding * 2 + button, button, button);

        return new ToolbarLayout(new RectI(x, y, width, height), buttons, swatches);
    }

    public int ButtonAt(PointI p) => Array.FindIndex(Buttons, r => r.Contains(p));

    public int SwatchAt(PointI p) => Array.FindIndex(Swatches, r => r.Contains(p));
}
