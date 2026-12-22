using System.Diagnostics;
using Windows.Win32.System.Console;
using Windows.Win32.System.DataExchange;
using Windows.Win32.UI.HiDpi;

namespace ScreenShotX.App;

internal static unsafe class Program
{
    internal const string InstanceMutexName = @"Local\ScreenShotX.SingleInstance";

    // Exit codes (spec 04 §4.7): accepted, usage error. 1 is anything else going wrong.
    private const int Accepted = 0, Failed = 1, UsageError = 2;

    [STAThread]
    private static int Main(string[] args)
    {
        // The manifest already declares per-monitor-v2; this covers hosts that ignore it.
        // It fails harmlessly when the awareness is already set.
        PInvoke.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        Log.Init(Path.Combine(AppSettings.DataDirectory, "logs"));

        try
        {
            if (args is ["--selftest", var outputDirectory, ..])
                return SelfTest.RunUpdateFixture(args) ?? SelfTest.Run(outputDirectory, args.Contains("--clipboard"), args.Contains("--scroll-only"));

            // Started by the previous version after it put this one in place (spec 06 §6.7).
            bool afterUpdate = UpdateInstaller.IsRestart(args, out var previous, out args);

            // The elevated launch that only creates or removes the "start as administrator" task.
            if (args is [Autostart.HelperArgument, var mode, var sid])
                return Autostart.RunHelper(mode, sid);

            // The words are checked here, in the invoking process, so that mistakes are reported
            // to the caller with an exit code instead of disappearing into the running app.
            string directory = Environment.CurrentDirectory;
            if (CommandLine.Parse(args, directory, out string? error) is not { } invocation)
            {
                Print($"ScreenShotX: {error}\nRun 'ScreenShotX --help' for the list of commands.", toError: true);
                return UsageError;
            }
            switch (invocation.Command)
            {
                case HelpCommand:
                    Print(CommandLine.Usage, toError: false);
                    return Accepted;
                case VersionCommand:
                    Print($"ScreenShotX {Version}", toError: false);
                    return Accepted;
            }
            string[] words = invocation.ConfigPath is null ? args : args[2..];

            // "The new version runs": said once it has started and understood what it was started
            // with. The previous instance exits on this, and gives up the lock below when its pins are saved.
            if (afterUpdate) UpdateInstaller.SignalStarted(previous);

            // Single instance (spec 06 §6.6): a later launch hands its command to the running
            // instance and exits.
            Mutex? mutex = null;
            bool isFirst;
            try
            {
                mutex = new Mutex(initiallyOwned: true, InstanceMutexName, out isFirst);
            }
            catch (UnauthorizedAccessException)
            {
                // An elevated instance already owns the mutex.
                isFirst = false;
            }
            using var ownedMutex = mutex;
            // The previous version is still shutting down; it holds the lock until its pins are saved.
            if (!isFirst && afterUpdate && mutex is not null) isFirst = UpdateInstaller.WaitForPrevious(mutex);
            if (!isFirst)
            {
                if (invocation.ConfigPath is not null)
                    Print("ScreenShotX is already running; --config only takes effect when it starts.", toError: true);
                return invocation.Command is null ? Accepted : ForwardToRunningInstance(directory, words);
            }

            // Nothing to quit.
            if (invocation.Command is QuitCommand) return Accepted;

            AppSettings.Load(invocation.ConfigPath);
            var host = new AppHost();
            // Only now that the new version is up does the previous one's file go.
            if (afterUpdate) UpdateInstaller.RemoveOldFile();
            else UpdateInstaller.Sweep();
            var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
            Log.Info($"Started, tray ready after {sinceStart.TotalMilliseconds:0} ms");
            // The launch that starts the app also performs its command (spec 04 §4.7).
            if (invocation.Command is not null) host.Enqueue(directory, words);
            return host.Run();
        }
        catch (Exception ex)
        {
            Log.Error("Fatal error", ex);
            return Failed;
        }
    }

    private static string Version => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "";

    private static int ForwardToRunningInstance(string directory, string[] words)
    {
        // The first instance may still be starting and not have its window yet.
        HWND target = default;
        for (int attempt = 0; attempt < 40 && target.IsNull; attempt++)
        {
            target = PInvoke.FindWindow(AppHost.ClassName, null);
            if (target.IsNull) Thread.Sleep(50);
        }
        if (target.IsNull)
        {
            Log.Warn("Another instance holds the lock but its window was not found; command dropped");
            Print("ScreenShotX: the running instance did not answer.", toError: true);
            return Failed;
        }

        // The running instance resolves relative paths against our directory, not its own. Each
        // word ends with a NUL, so text with line breaks survives.
        string payload = directory + '\0' + string.Concat(words.Select(w => w + '\0'));
        fixed (char* text = payload)
        {
            var data = new COPYDATASTRUCT
            {
                dwData = AppHost.CommandMagic,
                cbData = (uint)(payload.Length * sizeof(char)),
                lpData = text,
            };
            nuint accepted = 0;
            var sent = PInvoke.SendMessageTimeout(target, PInvoke.WM_COPYDATA, default, (LPARAM)(nint)(&data),
                SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG | SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_BLOCK, 5000, &accepted);
            if (sent.Value != 0 && accepted != 0) return Accepted;
        }
        Print("ScreenShotX: the running instance did not accept the command.", toError: true);
        return Failed;
    }

    /// <summary>
    /// Writes to the caller's console. This is a GUI program without a console of its own: output
    /// that is redirected arrives as it is; otherwise the parent's console is borrowed.
    /// </summary>
    private static void Print(string text, bool toError)
    {
        var which = toError ? STD_HANDLE.STD_ERROR_HANDLE : STD_HANDLE.STD_OUTPUT_HANDLE;
        var handle = PInvoke.GetStdHandle(which);
        // Null, or INVALID_HANDLE_VALUE (-1): nothing redirected.
        if (handle.IsNull || (nint)handle.Value == -1) PInvoke.AttachConsole(PInvoke.ATTACH_PARENT_PROCESS);
        try
        {
            var writer = toError ? Console.Error : Console.Out;
            writer.WriteLine(text);
            writer.Flush();
        }
        catch (IOException)
        {
            // No console and nothing redirected: there is nobody to tell.
        }
    }
}
