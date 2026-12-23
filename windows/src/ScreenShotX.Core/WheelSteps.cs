namespace ScreenShotX.Core;

/// <summary>
/// Adds up the small turns that touchpads and fine wheels report until they make a whole notch,
/// so that they count for as much as the clicks of an ordinary wheel.
/// </summary>
public sealed class WheelSteps
{
    private double _rest;

    /// <summary>How many whole notches are reached with this turn; negative for down.</summary>
    /// <param name="notches">The turn as reported, in notches.</param>
    public int Add(double notches)
    {
        if (!double.IsFinite(notches)) return 0;
        // What was left of the other direction does not have to be made up for first.
        if (notches * _rest < 0) _rest = 0;
        _rest += Math.Clamp(notches, -1000, 1000);
        // A hair more, because thirds of a notch do not add up exactly.
        int steps = (int)(_rest + Math.Sign(_rest) * 1e-6);
        _rest = Math.Abs(_rest - steps) < 1e-6 ? 0 : _rest - steps;
        return steps;
    }
}
