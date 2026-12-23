namespace ScreenShotX.Core;

public static class Dip
{
    /// <summary>A length in logical units as whole physical pixels, at least one.</summary>
    public static int Px(float dip, float scale) => Math.Max(1, (int)MathF.Round(dip * scale));
}

/// <summary>
/// Where the annotation toolbar and its buttons go (spec 02 §2.6): one row of buttons, and a
/// second row with colour swatches and the tool's options while a tool is selected. Pure
/// geometry; drawing is elsewhere.
/// </summary>
public sealed class ToolbarLayout
{
    private ToolbarLayout(RectI bar, RectI[] buttons, RectI[] swatches, RectI[] options)
    {
        Bar = bar;
        Buttons = buttons;
        Swatches = swatches;
        Options = options;
    }

    /// <summary>The whole toolbar including padding and, if present, the second row.</summary>
    public RectI Bar { get; }
    public RectI[] Buttons { get; }
    public RectI[] Swatches { get; }
    /// <summary>The cells after the swatches in the second row.</summary>
    public RectI[] Options { get; }

    /// <param name="selection">The selection the toolbar belongs to.</param>
    /// <param name="screen">The monitor the toolbar must stay inside.</param>
    /// <param name="buttonCount">Number of buttons in the first row.</param>
    /// <param name="swatchCount">Number of colour swatches in the second row.</param>
    /// <param name="button">Side of a button in pixels.</param>
    /// <param name="padding">Space around and between rows in pixels.</param>
    /// <param name="gap">Distance between the selection and the toolbar in pixels.</param>
    /// <param name="optionCount">Number of option cells after the swatches. No swatches and no options: no second row.</param>
    /// <param name="optionSpans">How many cells wide each option is; one each when not given.</param>
    public static ToolbarLayout Compute(RectI selection, RectI screen, int buttonCount, int swatchCount,
        int button, int padding, int gap, int optionCount = 0, IReadOnlyList<int>? optionSpans = null)
    {
        buttonCount = Math.Max(0, buttonCount);
        swatchCount = Math.Max(0, swatchCount);
        optionCount = Math.Max(0, optionCount);
        button = Math.Max(1, button);
        padding = Math.Max(0, padding);
        int Span(int i) => optionSpans is not null && i < optionSpans.Count ? Math.Max(1, optionSpans[i]) : 1;
        int optionCells = 0;
        for (int i = 0; i < optionCount; i++) optionCells += Span(i);
        int second = swatchCount + optionCells;
        int width = Math.Max(buttonCount, second) * button + padding * 2;
        int height = button + padding * 2 + (second > 0 ? button + padding : 0);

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

        var options = new RectI[optionCount];
        for (int i = 0, cell = swatchCount; i < optionCount; cell += Span(i), i++)
            options[i] = new RectI(x + padding + cell * button, y + padding * 2 + button, button * Span(i), button);

        return new ToolbarLayout(new RectI(x, y, width, height), buttons, swatches, options);
    }

    public int ButtonAt(PointI p) => Array.FindIndex(Buttons, r => r.Contains(p));

    public int SwatchAt(PointI p) => Array.FindIndex(Swatches, r => r.Contains(p));

    public int OptionAt(PointI p) => Array.FindIndex(Options, r => r.Contains(p));
}

/// <summary>Where a panel that must keep out of the way goes: the key hints of spec 01 §1.4.</summary>
public static class PanelPlacement
{
    /// <summary>
    /// The first corner of the screen, starting bottom-left and going round anticlockwise, where a
    /// panel of this size touches none of the rectangles to avoid; bottom-left when every corner
    /// is taken.
    /// </summary>
    public static RectI Place(RectI screen, int width, int height, int margin, IReadOnlyList<RectI> avoid)
    {
        int left = screen.Left + margin, right = screen.Right - margin - width;
        int top = screen.Top + margin, bottom = screen.Bottom - margin - height;
        RectI[] corners =
        [
            new(left, bottom, width, height), new(right, bottom, width, height),
            new(right, top, width, height), new(left, top, width, height),
        ];
        foreach (var corner in corners)
            if (avoid.All(r => r.Intersect(corner).IsEmpty)) return corner;
        return corners[0];
    }
}
