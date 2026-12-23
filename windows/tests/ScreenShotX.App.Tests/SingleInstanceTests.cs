using Windows.Win32.System.DataExchange;
using Answer = ScreenShotX.App.SingleInstance.Answer;

namespace ScreenShotX.App.Tests;

/// <summary>A second start: it hands its command over, or takes the place of an instance that is leaving.</summary>
public class SingleInstanceTests
{
    private readonly string _lock = $@"Local\ScreenShotX.Test.{Guid.NewGuid():N}";

    /// <summary>Another instance holds the lock for a while, on a thread of its own as a lock belongs to a thread.</summary>
    private Thread Hold(int milliseconds, bool giveUp)
    {
        using var held = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            var mutex = new Mutex(initiallyOwned: true, _lock);
            held.Set();
            Thread.Sleep(milliseconds);
            if (giveUp) mutex.ReleaseMutex();
        });
        thread.Start();
        held.Wait();
        return thread;
    }

    private Mutex? Enter(Func<Answer> handOver, out Answer answer, int seconds = 30) =>
        SingleInstance.Enter(_lock, handOver, TimeSpan.FromSeconds(seconds), out answer);

    [Fact]
    public void The_first_start_becomes_the_instance_without_asking_anybody()
    {
        using var instance = Enter(() => throw new InvalidOperationException(), out _);
        Assert.NotNull(instance);
        instance.ReleaseMutex();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_start_while_the_instance_is_leaving_takes_its_place(bool givesUpTheLock)
    {
        var leaving = Hold(500, givesUpTheLock);
        using var instance = Enter(() => Answer.NotNow, out _);
        Assert.NotNull(instance);
        instance.ReleaseMutex();
        leaving.Join();
    }

    [Fact]
    public void A_command_is_offered_until_the_instance_can_take_it_and_then_no_more()
    {
        var running = Hold(1500, true);
        int asked = 0;
        Assert.Null(Enter(() => ++asked < 3 ? Answer.NotNow : Answer.Taken, out var answer));
        Assert.Equal((Answer.Taken, 3), (answer, asked));
        running.Join();
    }

    [Fact]
    public void An_instance_that_does_not_answer_is_not_asked_twice()
    {
        var running = Hold(1000, true);
        int asked = 0;
        Assert.Null(Enter(() => { asked++; return Answer.Silent; }, out var answer));
        Assert.Equal((Answer.Silent, 1), (answer, asked));
        running.Join();
    }

    [Fact]
    public void Waiting_ends()
    {
        var running = Hold(1500, true);
        Assert.Null(Enter(() => Answer.NotNow, out var answer, seconds: 0));
        Assert.Equal(Answer.NotNow, answer);
        running.Join();
    }

    private static unsafe (string Directory, string[] Words)? Receive(string payload, nuint magic = 0x53535832, int extraBytes = 0)
    {
        fixed (char* text = payload)
        {
            var data = new COPYDATASTRUCT { dwData = magic, cbData = (uint)(payload.Length * sizeof(char) + extraBytes), lpData = text };
            return SingleInstance.Unpack(&data, out string directory, out string[] words) ? (directory, words) : null;
        }
    }

    [Fact]
    public void Words_arrive_as_they_were_sent()
    {
        foreach (string[] words in new string[][] { [], ["quit"], ["pin", "--text", "two\r\nlines, \"quoted\"", ""], [""] })
        {
            var received = Receive(SingleInstance.Pack(@"C:\a folder", words));
            Assert.Equal(@"C:\a folder", received?.Directory);
            Assert.Equal(words, received?.Words);
        }
    }

    [Fact]
    public void Messages_of_other_programs_are_not_commands()
    {
        string good = SingleInstance.Pack(@"C:\a", ["quit"]);
        Assert.Null(Receive(good, magic: 1));
        Assert.Null(Receive(good, extraBytes: -1));
        Assert.Null(Receive(good[..^1]));
        Assert.Null(Receive(""));
    }
}
