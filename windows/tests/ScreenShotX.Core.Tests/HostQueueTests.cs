using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class PendingCommandsTests
{
    private readonly PendingCommands _commands = new();

    [Fact]
    public void CommandsWaitForTheOpenCaptureAndKeepTheirOrder()
    {
        Assert.True(_commands.Add(new PinCommand { Text = "one" }));
        Assert.True(_commands.Add(new PinCommand { Text = "two" }));
        Assert.Null(_commands.Next(captureOpen: true));
        Assert.True(_commands.Any);
        Assert.Equal("one", ((PinCommand)_commands.Next(captureOpen: false)!).Text);
        Assert.Equal("two", ((PinCommand)_commands.Next(captureOpen: false)!).Text);
        Assert.Null(_commands.Next(captureOpen: false));
    }

    [Fact]
    public void NothingIsAcceptedAfterQuitAndWhatCameBeforeIsStillDone()
    {
        _commands.Add(new PinCommand());
        Assert.True(_commands.Add(new QuitCommand()));
        Assert.True(_commands.Closed);
        Assert.False(_commands.Add(new CaptureCommand()));
        // Leaving does not wait for a capture.
        Assert.IsType<PinCommand>(_commands.Next(captureOpen: true));
        Assert.IsType<QuitCommand>(_commands.Next(captureOpen: true));
        Assert.Null(_commands.Next(captureOpen: false));
    }

    [Fact]
    public void AnAppThatIsLeavingForAnotherReasonAcceptsNothing()
    {
        _commands.Close();
        Assert.False(_commands.Add(new CaptureCommand()));
        Assert.False(_commands.Any);
    }
}

public class NoticeQueueTests
{
    private readonly NoticeQueue _queue = new();
    private readonly List<string> _shown = [];
    private readonly List<string> _done = [];

    private void Add(string title, bool withAction = true) => _queue.Add(new Notice(title, "", true, withAction ? () => _done.Add(title) : null));

    private void ShowNext(long at, bool works = true) => _queue.ShowNext(at, notice =>
    {
        if (works) _shown.Add(notice.Title);
        return works;
    });

    [Fact]
    public void TheActionsOfTwoNoticesAreBothReachable()
    {
        Add("first");
        Add("second");
        ShowNext(0);
        ShowNext(100);
        Assert.Equal(["first"], _shown);
        _queue.Clicked()?.Invoke();
        ShowNext(200);
        Assert.Equal(["first", "second"], _shown);
        _queue.Clicked()?.Invoke();
        Assert.Equal(["first", "second"], _done);
        Assert.Null(_queue.Clicked());
    }

    [Fact]
    public void AClickMeansTheNoticeOnTheScreen()
    {
        Add("first");
        Add("no action", withAction: false);
        ShowNext(0);
        // The second is there already, but the first is what the user sees.
        ShowNext(1000);
        _queue.Clicked()?.Invoke();
        ShowNext(2000);
        Assert.Null(_queue.Clicked());
        Assert.Equal(["first"], _done);
    }

    [Fact]
    public void ANoticeThatWentAwayMakesRoomAndCanStillBeClicked()
    {
        Add("first");
        ShowNext(0);
        _queue.Gone();
        _queue.Clicked()?.Invoke();
        Assert.Equal(["first"], _done);
        Add("second");
        ShowNext(1);
        Assert.Equal(["first", "second"], _shown);
    }

    [Fact]
    public void WithoutAWordFromTheSystemTheNextOneComesAfterAWhile()
    {
        Add("first");
        Add("second");
        ShowNext(5);
        ShowNext(NoticeQueue.LongestMilliseconds);
        Assert.Equal(["first"], _shown);
        ShowNext(NoticeQueue.LongestMilliseconds + 5);
        Assert.Equal(["first", "second"], _shown);
        Assert.False(_queue.Any);
    }

    [Fact]
    public void ANoticeThatCannotBeShownYetKeepsItsPlace()
    {
        Add("first");
        ShowNext(0, works: false);
        ShowNext(1, works: false);
        Assert.True(_queue.Any);
        ShowNext(2);
        Assert.Equal(["first"], _shown);
    }
}
