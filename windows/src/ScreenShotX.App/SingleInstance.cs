using Windows.Win32.System.DataExchange;

namespace ScreenShotX.App;

/// <summary>
/// One instance per user session (spec 06 §6.6): the first holds a named lock and owns the window
/// that takes commands. A later start hands its command to that window; when the instance is on its
/// way out and takes none, the later start waits for the lock and becomes the instance itself.
/// </summary>
internal static unsafe class SingleInstance
{
#if SELFTEST
    // A copy the self-test made is an app of its own beside the one the user runs.
    private static readonly string Suffix = SelfTest.InstanceSuffix(AppContext.BaseDirectory);
#else
    private const string Suffix = "";
#endif

    public static readonly string LockName = @"Local\ScreenShotX.SingleInstance" + Suffix;

    /// <summary>The class of the window that takes commands.</summary>
    public static readonly string WindowClass = "ScreenShotX.Host" + Suffix;

    /// <summary>Tags our WM_COPYDATA payload so stray messages from other programs are ignored.</summary>
    private const nuint CommandMagic = 0x53535832; // "SSX2"

    /// <summary>What became of a command line handed to the running instance.</summary>
    public enum Answer
    {
        Taken,
        /// <summary>There is no window yet or any more, or the instance is leaving: ask again, or take its place.</summary>
        NotNow,
        /// <summary>It may not be asked, or did not answer and may still run the command later: asking again could run it twice.</summary>
        Silent,
    }

    /// <summary>Becomes the instance or hands over to it, whichever is possible first.</summary>
    /// <param name="handOver">Offers the command to the running instance.</param>
    /// <param name="answer">What the instance said when this process did not become it.</param>
    /// <returns>The lock, to be held as long as the process runs, or null when this one is not the instance.</returns>
    public static Mutex? Enter(string lockName, Func<Answer> handOver, TimeSpan patience, out Answer answer)
    {
        long until = Environment.TickCount64 + (long)patience.TotalMilliseconds;
        while (true)
        {
            answer = Answer.NotNow;
            if (TryOwn(lockName) is { } owned) return owned;
            answer = handOver();
            if (answer != Answer.NotNow || Environment.TickCount64 >= until) return null;
            Thread.Sleep(50);
        }
    }

    private static Mutex? TryOwn(string name)
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(initiallyOwned: true, name, out bool created);
            if (created || mutex.WaitOne(0)) return mutex;
        }
        catch (AbandonedMutexException)
        {
            // The instance ended without giving it up: it is ours now.
            return mutex;
        }
        catch (UnauthorizedAccessException)
        {
            // It belongs to an instance that runs as administrator.
        }
        mutex?.Dispose();
        return null;
    }

    /// <summary>Sends a command line to the running instance. Without words it only asks whether one is there to stay.</summary>
    public static Answer Send(string directory, string[] words)
    {
        var target = PInvoke.FindWindow(WindowClass, null);
        if (target.IsNull) return Answer.NotNow;
        // What the command opens is to get the keyboard; the right to take it is this process's to pass on.
        uint process = 0;
        PInvoke.GetWindowThreadProcessId(target, &process);
        PInvoke.AllowSetForegroundWindow(process);

        string payload = Pack(directory, words);
        fixed (char* text = payload)
        {
            var data = new COPYDATASTRUCT { dwData = CommandMagic, cbData = (uint)(payload.Length * sizeof(char)), lpData = text };
            nuint accepted = 0;
            var sent = PInvoke.SendMessageTimeout(target, PInvoke.WM_COPYDATA, default, (LPARAM)(nint)(&data),
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG | SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_BLOCK, 5000, &accepted);
            if (sent.Value != 0) return accepted != 0 ? Answer.Taken : Answer.NotNow;
            return PInvoke.IsWindow(target) ? Answer.Silent : Answer.NotNow;
        }
    }

    /// <summary>The sender's folder, for relative paths, then the words. Each ends with a NUL, so a text with line breaks survives.</summary>
    internal static string Pack(string directory, string[] words) => directory + '\0' + string.Concat(words.Select(w => w + '\0'));

    /// <summary>Reads what <see cref="Send"/> sent. False for a message that is not one of ours.</summary>
    public static bool Unpack(COPYDATASTRUCT* data, out string directory, out string[] words)
    {
        (directory, words) = ("", []);
        if (data is null || data->dwData != CommandMagic || data->lpData is null) return false;
        if (data->cbData < 2 * sizeof(char) || (data->cbData & 1) != 0 || data->cbData > 1024 * 1024) return false;
        string text = new((char*)data->lpData, 0, (int)(data->cbData / sizeof(char)));
        if (text[^1] != '\0') return false;
        string[] parts = text[..^1].Split('\0');
        (directory, words) = (parts[0], parts[1..]);
        return true;
    }
}
