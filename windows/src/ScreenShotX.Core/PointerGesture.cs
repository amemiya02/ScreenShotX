namespace ScreenShotX.Core;

/// <summary>The keys that change what a drag does while they are held.</summary>
[Flags]
public enum PointerKeys
{
    None = 0,
    Shift = 1,
    Ctrl = 2,
    Space = 4,
}

/// <summary>
/// What the left button holds from the moment it goes down until the drag is over, whatever is
/// dragged and however it ends. There is only ever one; what it changes becomes part of the
/// capture at its end, or not at all.
/// </summary>
/// <param name="holdMouse">Keeps the mouse for the capture screen while something is held, and lets go of it afterwards.</param>
public sealed class PointerGesture(Action<bool>? holdMouse = null)
{
    private (Action<PointI, PointerKeys> Move, Action<bool> End)? _held;

    public bool IsHeld => _held is not null;

    /// <param name="move">The pointer moved.</param>
    /// <param name="end">The drag is over: true to keep what it did, false to take it back.</param>
    public void Begin(Action<PointI, PointerKeys> move, Action<bool> end)
    {
        End(keep: true);
        _held = (move, end);
        holdMouse?.Invoke(true);
    }

    public void Move(PointI p, PointerKeys keys = PointerKeys.None) => _held?.Move(p, keys);

    /// <summary>Ends what is held, if anything is.</summary>
    public void End(bool keep)
    {
        if (_held is not { } held) return;
        // Letting go of the mouse is reported back as a lost capture: by then nothing is held any more.
        _held = null;
        try
        {
            held.End(keep);
        }
        finally
        {
            holdMouse?.Invoke(false);
        }
    }
}
