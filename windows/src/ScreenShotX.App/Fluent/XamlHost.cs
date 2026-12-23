using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Hosting;

namespace ScreenShotX.App.Fluent;

/// <summary>
/// Loads WinUI on the UI thread the first time an ordinary window is opened, and lets it see the
/// app's own message loop. Nothing of the Windows App SDK is loaded before <see cref="Ensure"/>:
/// the capture overlay, the pins and the start of the program do not pay for it.
/// </summary>
internal static unsafe partial class XamlHost
{
    private static DispatcherQueueController? _queue;
    private static WindowsXamlManager? _manager;
    private static FluentApp? _app;

    public static bool IsLoaded { get; private set; }

    /// <summary>Loads WinUI if it is not loaded yet. Throws when it cannot be loaded.</summary>
    public static void Ensure()
    {
        if (IsLoaded) return;
        long start = Stopwatch.GetTimestamp();
        // What the SDK's own initializer would do at startup for a self-contained app: say where
        // its files are, for this process only, and load the runtime that resolves its classes.
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY", AppContext.BaseDirectory);
        Environment.SetEnvironmentVariable("MICROSOFT_WINDOWSAPPRUNTIME_BASE_DIRECTORY_PID", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Marshal.ThrowExceptionForHR(WindowsAppRuntime_EnsureIsLoaded());

        // The order matters: a dispatcher queue, then the application object, then XAML on the
        // thread, and only then the resources.
        _queue = DispatcherQueueController.CreateOnCurrentThread();
        _app = new FluentApp();
        _manager = WindowsXamlManager.InitializeForCurrentThread();
        _app.LoadResources();
        IsLoaded = true;
        Log.Info($"WinUI loaded in {Stopwatch.GetElapsedTime(start).TotalMilliseconds:0} ms");
    }

    /// <summary>Opens an ordinary window, or tells the user why there is none: the files of WinUI may be missing or damaged.</summary>
    /// <param name="failed">What to say then, where there is more to say than that.</param>
    public static void Open(string title, Action open, string? failed = null)
    {
        try
        {
            open();
        }
        catch (Exception ex)
        {
            Log.Error("A window could not be opened", ex);
            Dialogs.Warn(default, title, failed ?? Strings.WindowFailed);
        }
    }

    /// <summary>
    /// Gives WinUI first go at a message from the loop (keyboard navigation and accelerators of
    /// its windows). True when it has dealt with the message.
    /// </summary>
    public static bool PreTranslate(MSG* message) => IsLoaded && ContentPreTranslateMessage(message) != 0;

    /// <summary>Called once the message loop has ended.</summary>
    public static void Shutdown()
    {
        if (!IsLoaded) return;
        try
        {
            _manager?.Dispose();
            _queue?.ShutdownQueue();
        }
        catch (Exception ex)
        {
            Log.Warn($"WinUI did not shut down cleanly: {ex.GetType().Name}");
        }
        IsLoaded = false;
    }

    [LibraryImport("Microsoft.WindowsAppRuntime.dll")]
    private static partial int WindowsAppRuntime_EnsureIsLoaded();

    [LibraryImport("Microsoft.UI.Windowing.Core.dll")]
    private static partial int ContentPreTranslateMessage(MSG* message);
}
