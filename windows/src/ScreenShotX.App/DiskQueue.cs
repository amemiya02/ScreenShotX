namespace ScreenShotX.App;

/// <summary>
/// Disk work off the UI thread, one piece after another in the order it was asked for: the pins
/// folder and the capture record.
/// </summary>
internal static class DiskQueue
{
    private static readonly object Gate = new();
    private static Task _last = Task.CompletedTask;
    private static int _steps;

    /// <summary>Adds a piece of work. What it throws is logged, and the next piece still runs.</summary>
    /// <returns>Done when the work is.</returns>
    public static Task Enqueue(Action work)
    {
        lock (Gate)
        {
            return _last = _last.ContinueWith(_ =>
            {
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    Log.Error("Disk work failed", ex);
                }
            }, TaskScheduler.Default);
        }
    }

    /// <summary>Said by a long piece of work each time a part of it is on the disk.</summary>
    public static void GotOn() => Interlocked.Increment(ref _steps);

    /// <summary>Waits for the work asked for so far, as long as it gets on: the app may be exiting.</summary>
    public static void Flush()
    {
        Task last;
        lock (Gate) last = _last;
        int seen;
        do
        {
            seen = Volatile.Read(ref _steps);
            if (last.Wait(TimeSpan.FromSeconds(5))) return;
        }
        while (Volatile.Read(ref _steps) != seen);
        Log.Warn("Disk work was not finished in time");
    }
}
