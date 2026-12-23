namespace ScreenShotX.Core;

/// <summary>A notification at the tray icon.</summary>
/// <param name="Click">What clicking it does, if anything.</param>
public sealed record Notice(string Title, string Text, bool Warning, Action? Click = null);

/// <summary>
/// Notifications shown one after the other (spec 04 §4.5). The system only says that "the
/// notification" was clicked, not which one: with one at a time, a click always means what the
/// notification on the screen says, and none is lost because another came right after it.
/// </summary>
public sealed class NoticeQueue
{
    /// <summary>How long one keeps the next waiting when the system does not say that it has gone.</summary>
    public const int LongestMilliseconds = 10_000;

    private readonly Queue<Notice> _waiting = new();
    private Notice? _last;
    private bool _onScreen;
    private long _since;

    public bool Any => _waiting.Count > 0;

    public void Add(Notice notice) => _waiting.Enqueue(notice);

    /// <summary>Shows the next one, unless one is still on the screen. One that cannot be shown keeps its place.</summary>
    /// <param name="milliseconds">A steadily growing clock.</param>
    public void ShowNext(long milliseconds, Func<Notice, bool> show)
    {
        if (!Any || (_onScreen && milliseconds - _since < LongestMilliseconds) || !show(_waiting.Peek())) return;
        (_last, _onScreen, _since) = (_waiting.Dequeue(), true, milliseconds);
    }

    /// <summary>The one on the screen went away by itself. It can still be clicked in the system's list until the next is shown.</summary>
    public void Gone() => _onScreen = false;

    /// <summary>The notification was clicked: what is to be done now.</summary>
    public Action? Clicked()
    {
        var click = _last?.Click;
        (_last, _onScreen) = (null, false);
        return click;
    }
}
