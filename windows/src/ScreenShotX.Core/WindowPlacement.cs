namespace ScreenShotX.Core;

/// <summary>Where the app's ordinary windows open.</summary>
public static class WindowPlacement
{
    // Air between the window and the edges of the screen, when the size asked for has to give way.
    private const int Margin = 16;

    /// <summary>
    /// A window of the size asked for, or as much of it as the screen has room for, wholly inside the
    /// work area (the screen without the taskbar): in its middle, or as near as possible to a given corner.
    /// </summary>
    public static RectI Fit(RectI workArea, int width, int height, PointI? topLeft = null)
    {
        width = Math.Min(width, Math.Max(1, workArea.Width - 2 * Margin));
        height = Math.Min(height, Math.Max(1, workArea.Height - 2 * Margin));
        var at = topLeft ?? PinPlacement.Centered(workArea, width, height);
        return new RectI(
            Math.Clamp(at.X, workArea.Left, workArea.Right - width),
            Math.Clamp(at.Y, workArea.Top, workArea.Bottom - height), width, height);
    }
}
