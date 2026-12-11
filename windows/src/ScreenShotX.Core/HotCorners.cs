namespace ScreenShotX.Core;

public enum ScreenCorner
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight,
}

/// <summary>Hot corners (spec 04 §4.6, §4.7): which corner a point is in, and what a corner's command line means.</summary>
public static class HotCorner
{
    /// <summary>The corner names used as keys in the settings file, in the order of <see cref="ScreenCorner"/>.</summary>
    public static readonly string[] Names = ["topLeft", "topRight", "bottomLeft", "bottomRight"];

    /// <summary>How long the pointer must rest in a corner.</summary>
    public const int DwellMilliseconds = 500;

    public static string Name(ScreenCorner corner) =>
        (uint)corner < (uint)Names.Length ? Names[(int)corner] : throw new ArgumentOutOfRangeException(nameof(corner));

    /// <summary>
    /// The corner the point is in: on one of the screens and within <paramref name="tolerance"/>
    /// pixels of two of its edges. Every screen has four corners, also where two screens meet.
    /// </summary>
    public static ScreenCorner? At(PointI point, IEnumerable<RectI> screens, int tolerance = 2)
    {
        foreach (var screen in screens)
        {
            if (!screen.Contains(point)) continue;
            bool left = point.X - screen.Left <= tolerance, right = screen.Right - 1 - point.X <= tolerance;
            bool top = point.Y - screen.Top <= tolerance, bottom = screen.Bottom - 1 - point.Y <= tolerance;
            if (top && left) return ScreenCorner.TopLeft;
            if (top && right) return ScreenCorner.TopRight;
            if (bottom && left) return ScreenCorner.BottomLeft;
            if (bottom && right) return ScreenCorner.BottomRight;
        }
        return null;
    }

    /// <summary>
    /// The command a corner's text stands for: a command line without the program name.
    /// </summary>
    /// <param name="error">Why the text is not usable, in English; null for an empty text, which means "nothing".</param>
    /// <returns>Null when the corner does nothing or the text is not usable.</returns>
    public static Command? ParseCommand(string? line, string baseDirectory, out string? error)
    {
        error = null;
        string[] words = CommandLine.SplitWords(line ?? "");
        if (words.Length == 0) return null;

        var invocation = CommandLine.Parse(words, baseDirectory, out error);
        if (invocation is null) return null;
        if (invocation.ConfigPath is not null || invocation.Command is null or HelpCommand or VersionCommand)
        {
            error = $"'{words[0]}' is not a command a corner can run";
            return null;
        }
        return invocation.Command;
    }
}

/// <summary>
/// Decides when a corner fires (spec 04 §4.7): the pointer has rested in it for about half a
/// second, once per visit. A visit during which a mouse button was down does not fire at all:
/// that is a drag that happens to end in the corner.
/// </summary>
public sealed class HotCornerTracker
{
    private ScreenCorner? _corner;
    private long _since;
    private bool _spent;

    /// <summary>Feed the pointer's state at regular intervals.</summary>
    /// <param name="corner">The corner the pointer is in now, if any.</param>
    /// <param name="buttonDown">Whether any mouse button is held.</param>
    /// <param name="milliseconds">A steadily growing clock.</param>
    /// <returns>The corner whose command should run now, or null.</returns>
    public ScreenCorner? Update(ScreenCorner? corner, bool buttonDown, long milliseconds)
    {
        if (corner != _corner)
        {
            _corner = corner;
            _since = milliseconds;
            _spent = buttonDown;
            return null;
        }
        if (corner is null || _spent) return null;
        if (buttonDown)
        {
            _spent = true;
            return null;
        }
        if (milliseconds - _since < HotCorner.DwellMilliseconds) return null;
        _spent = true;
        return corner;
    }

    /// <summary>
    /// Corners must not fire right now (a capture is open). Whatever corner the pointer was in
    /// stays visited and is used up, so a command that opened the capture does not run again
    /// when the capture ends with the pointer still resting there.
    /// </summary>
    public void Suspend() => _spent = true;

    /// <summary>Forgets the current visit; the next corner the pointer is seen in starts a new one.</summary>
    public void Reset()
    {
        _corner = null;
        _spent = false;
    }
}
