using System.Collections.Concurrent;

namespace ScreenShotX.App;

/// <summary>
/// Runs work on the UI thread, asked for from any thread. It is done in the order it came, also
/// while a menu or a dialog of the system is open there.
/// </summary>
internal static class UiThread
{
    private static readonly ConcurrentQueue<Action> Waiting = new();
    private static Receiver? _receiver;

    /// <summary>To be called on the UI thread, before anything that may use <see cref="Post"/>.</summary>
    public static void Start() => _receiver ??= new Receiver();

    /// <summary>A window of the UI thread that is never seen and always there: writing to the clipboard needs an owner.</summary>
    public static HWND Window => _receiver?.Handle ?? default;

    public static void Post(Action work)
    {
        Waiting.Enqueue(work);
        PInvoke.PostMessage(Window, Receiver.Work, default, default);
    }

    private sealed class Receiver : Win32Window
    {
        public const uint Work = PInvoke.WM_APP + 1;

        public Receiver() => Create("ScreenShotX.UiThread", "", 0, 0, default, HWND.HWND_MESSAGE);

        protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
        {
            if (msg != Work) return Default(msg, wParam, lParam);
            // One for each message, so that one that throws does not take the others with it.
            if (Waiting.TryDequeue(out var work)) work();
            return default;
        }
    }
}
