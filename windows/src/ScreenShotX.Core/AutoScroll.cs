namespace ScreenShotX.Core;

/// <summary>Why scrolling by itself came to an end (spec 01 §1.15).</summary>
public enum AutoScrollEnd
{
    None,
    /// <summary>Turning the wheel moves nothing any more: the end of the content.</summary>
    Content,
    /// <summary>Turning the wheel has moved nothing at all: it is all in view, or the program does not take the wheel from us.</summary>
    Unmoved,
    /// <summary>The steps cannot be joined, however small they are made.</summary>
    Lost,
    /// <summary>The picture has its largest size.</summary>
    Full,
}

/// <summary>
/// Decides when the wheel is turned over the region of a scrolling capture, and how far
/// (spec 01 §1.15): one step at a time, each when the last one has come to rest. How many pixels
/// a notch moves differs from program to program, so it is learned from the steps made. Told of
/// every look at the region; knows nothing about windows or about time, only counts looks.
/// </summary>
/// <param name="viewHeight">Height of the region in pixels.</param>
public sealed class AutoScroll(int viewHeight)
{
    /// <summary>One notch of the wheel, in the system's units.</summary>
    public const int Notch = 120;

    // Looks without movement after which a step counts as finished; programs that glide pause for less.
    private const int Rest = 2;
    // Looks to wait for a step that has moved nothing yet, and how many such steps mean the end.
    private const int Patience = 10, IdleSteps = 2;
    // Turning back looks for the end of the picture this often before giving up.
    private const int MaxReturns = 12;
    private const int SmallestStep = Notch / 4, LargestStep = Notch * 8;
    // How much of the region one step may move: the rest is what the views are joined by.
    private const double Share = 0.55;

    private int _limit = LargestStep;
    // The step under way, 0 before the first and after turning back.
    private int _sent;
    private int _moved, _quiet, _idle, _lost, _returns;
    // The most pixels a notch has been seen to move.
    private double _perNotch;
    // Whether the program has moved by less than a notch when asked to.
    private bool _parts;

    public AutoScrollEnd Ended { get; private set; }

    /// <summary>
    /// One look at the region was joined to the picture. Returns how far to turn the wheel now:
    /// negative scrolls down, positive back up, 0 leaves it alone.
    /// </summary>
    /// <param name="move">How many rows the content moved since the last look.</param>
    public int Next(StitchResult result, int move)
    {
        if (Ended != AutoScrollEnd.None) return 0;
        if (result == StitchResult.Full) return Stop(AutoScrollEnd.Full);
        if (result == StitchResult.Lost) return TurnBack();
        _lost = 0;

        if (_returns > 0)
        {
            // Found again. Go on from there in smaller steps, once it has come to rest.
            _quiet = move == 0 ? _quiet + 1 : 0;
            if (_quiet < Rest) return 0;
            _returns = 0;
            if (_limit < SmallestStep) return Stop(AutoScrollEnd.Lost);
            return Step();
        }
        if (_sent == 0) return Step();
        if (move != 0)
        {
            _moved += Math.Abs(move);
            _quiet = 0;
            return 0;
        }
        _quiet++;
        if (_moved > 0)
        {
            if (_quiet < Rest) return 0;
            // The last step before the end of the content is a short one, so the longest counts.
            _perNotch = Math.Max(_perNotch, _moved * (double)Notch / _sent);
            _parts |= _sent < Notch;
            _idle = 0;
            return Step();
        }
        if (_quiet < Patience) return 0;
        // A program that ignores less than a notch has not come to its end by doing so.
        if (++_idle >= IdleSteps)
            return Stop(_sent < Notch && !_parts ? AutoScrollEnd.Lost : _perNotch == 0 ? AutoScrollEnd.Unmoved : AutoScrollEnd.Content);
        return Step();
    }

    private int Step()
    {
        int notches = _perNotch > 0 ? (int)Math.Clamp(viewHeight * Share / _perNotch, 1, LargestStep / Notch) : 1;
        _sent = Math.Min(notches * Notch, _limit);
        _moved = _quiet = 0;
        return -_sent;
    }

    // The view does not fit the picture: too far. Back by what was turned, then notch by notch.
    private int TurnBack()
    {
        _quiet = 0;
        // It may still be moving, and be found again by itself.
        if (++_lost < Rest) return 0;
        _lost = 0;
        if (_returns++ >= MaxReturns) return Stop(AutoScrollEnd.Lost);
        int back = Notch;
        if (_sent > 0)
        {
            back = _sent;
            _limit = _sent / 2;
            _sent = 0;
        }
        return back;
    }

    private int Stop(AutoScrollEnd end)
    {
        Ended = end;
        return 0;
    }
}

/// <summary>Where the panel of a scrolling capture goes, and where the pointer goes to turn the wheel (spec 01 §1.15).</summary>
public static class ScrollPanelPlacement
{
    /// <summary>Right of the region, else left of it, else inside it at the right; level with its top as far as the screen allows.</summary>
    /// <param name="screen">The screen the panel must stay on.</param>
    public static RectI Place(RectI region, int width, int height, int gap, RectI screen)
    {
        int y = Math.Clamp(region.Top, screen.Top, Math.Max(screen.Top, screen.Bottom - height));
        int x;
        if (region.Right + gap + width <= screen.Right) x = Math.Max(region.Right + gap, screen.Left);
        else if (region.Left - gap - width >= screen.Left) x = Math.Min(region.Left - gap, screen.Right) - width;
        else x = Math.Clamp(Math.Min(region.Right, screen.Right) - gap - width, screen.Left, Math.Max(screen.Left, screen.Right - width));
        return new RectI(x, y, width, height);
    }

    /// <summary>The middle of the region, or, when the panel lies there, the middle of the wider part beside it.</summary>
    public static PointI Aim(RectI region, RectI panel)
    {
        var middle = new PointI(region.Left + region.Width / 2, region.Top + region.Height / 2);
        if (!panel.Contains(middle)) return middle;
        int left = panel.Left - region.Left, right = region.Right - panel.Right;
        if (left <= 0 && right <= 0) return middle;
        return left >= right
            ? new PointI(region.Left + left / 2, middle.Y)
            : new PointI(region.Right - right / 2, middle.Y);
    }
}
