using System.Diagnostics;
using Windows.Win32.System.Console;
using Windows.Win32.UI.HiDpi;

namespace ScreenShotX.App;

internal static unsafe class Program
{
    // Exit codes (spec 04 §4.7): accepted, usage error. 1 is anything else going wrong.
    private const int Accepted = 0, Failed = 1, UsageError = 2;

    [STAThread]
    private static int Main(string[] args)
    {
        // The manifest already declares per-monitor-v2; this covers hosts that ignore it.
        // It fails harmlessly when the awareness is already set.
        PInvoke.SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

        Log.Init(Path.Combine(AppSettings.DataDirectory, "logs"));
        UiThread.Start();

        try
        {
#if SELFTEST
            if (args is ["--selftest", var outputDirectory, ..])
                return SelfTest.RunUpdateFixture(args) ?? SelfTest.Run(outputDirectory, args.Contains("--clipboard"), args.SkipWhile(a => a != "--only").ElementAtOrDefault(1));
#endif

            // Started by the previous version after it put this one in place (spec 06 §6.7).
            bool afterUpdate = UpdateInstaller.IsRestart(args, out var previous, out args);

            // The elevated launch that only creates or removes the "start as administrator" task.
            if (args is [Autostart.HelperArgument, var mode, var sid, ..] && args.Length <= 4)
                return Autostart.RunHelper(mode, sid, args.ElementAtOrDefault(3));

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
                    Print($"ScreenShotX {Updater.Version}", toError: false);
                    return Accepted;
            }
            string[] words = invocation.ConfigPath is null ? args : args[2..];

            // "The new version runs": said once it has started and understood what it was started
            // with. The previous instance exits on this, and gives up the lock below when its pins are saved.
            if (afterUpdate) UpdateInstaller.SignalStarted(previous);

            // Single instance (spec 06 §6.6). The one before an update never takes a command: it is
            // shutting down, and holds the lock until its pins are saved.
            using var instance = SingleInstance.Enter(SingleInstance.LockName,
                () => afterUpdate ? SingleInstance.Answer.NotNow : SingleInstance.Send(directory, words),
                TimeSpan.FromSeconds(afterUpdate ? 120 : 15), out var answer);
            if (instance is null)
            {
                if (invocation.ConfigPath is not null)
                    Print("ScreenShotX is already running; --config only takes effect when it starts.", toError: true);
                if (answer == SingleInstance.Answer.Taken || invocation.Command is null) return Accepted;
                Log.Warn("The running instance did not take a command");
                Print("ScreenShotX: the running instance did not accept the command.", toError: true);
                return Failed;
            }

            // Nothing to quit.
            if (invocation.Command is QuitCommand) return Accepted;

            AppSettings.Load(invocation.ConfigPath);
            var host = new AppHost();
            if (afterUpdate) Log.Info($"Updated to {Updater.Version}");
            ThreadPool.QueueUserWorkItem(_ => ProgramSwap.CleanUp(UpdateInstaller.Folder));
            var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
            Log.Info($"Started, tray ready after {sinceStart.TotalMilliseconds:0} ms");
            // The launch that starts the app also performs its command (spec 04 §4.7).
            if (invocation.Command is { } command) host.Enqueue(command);
            return AppHost.Run();
        }
        catch (Exception ex)
        {
            Log.Error("Fatal error", ex);
            return Failed;
        }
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
