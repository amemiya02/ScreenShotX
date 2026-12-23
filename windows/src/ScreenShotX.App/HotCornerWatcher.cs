namespace ScreenShotX.App;

/// <summary>
/// Hot corners (spec 04 §4.6, §4.7): holds the command of each corner and, fed with the
/// pointer's position at regular intervals, says when one of them should run.
/// </summary>
internal sealed class HotCornerWatcher
{
    private readonly Dictionary<ScreenCorner, Command> _commands = new();
    private readonly HotCornerTracker _tracker = new();

    /// <summary>False when no corner has a usable command: then nothing needs to be polled.</summary>
    public bool IsWatching => _commands.Count > 0;

    /// <summary>Reads the corners from the settings.</summary>
    /// <returns>One line per corner whose command cannot be used, for the user.</returns>
    public List<string> Configure(Settings settings)
    {
        _commands.Clear();
        _tracker.Reset();
        var problems = new List<string>();
        if (!settings.HotCornersEnabled) return problems;

        foreach (var corner in Enum.GetValues<ScreenCorner>())
        {
            string? line = settings.HotCorners.GetValueOrDefault(HotCorner.Name(corner));
            // Relative paths in a corner's command start from the user's home folder.
            if (HotCorner.ParseCommand(line, AppSettings.Home, out string? error) is { } command) _commands[corner] = command;
            else if (error is not null)
            {
                Log.Warn($"Hot corner {HotCorner.Name(corner)}: {error}");
                problems.Add(string.Format(Strings.CornerProblem, DisplayName(corner), error));
            }
        }
        return problems;
    }

    /// <summary>The command to run now, if the pointer has rested in a corner long enough.</summary>
    /// <param name="pointer">Where the pointer is, or null while corners must not fire (a capture is open).</param>
    /// <param name="buttonDown">Whether a mouse button is held; only asked while the pointer is in a corner.</param>
    public Command? Tick(PointI? pointer, Func<bool> buttonDown, IEnumerable<RectI> screens, long milliseconds)
    {
        if (pointer is not { } p)
        {
            _tracker.Suspend();
            return null;
        }
        ScreenCorner? corner = HotCorner.At(p, screens);
        // A corner without a command is like no corner.
        if (corner is { } at && !_commands.ContainsKey(at)) corner = null;
        return _tracker.Update(corner, corner is not null && buttonDown(), milliseconds) is { } fired ? _commands[fired] : null;
    }

    public static string DisplayName(ScreenCorner corner) => corner switch
    {
        ScreenCorner.TopLeft => Strings.CornerTopLeft,
        ScreenCorner.TopRight => Strings.CornerTopRight,
        ScreenCorner.BottomLeft => Strings.CornerBottomLeft,
        _ => Strings.CornerBottomRight,
    };
}
