using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using Microsoft.Win32;
using Windows.Win32.Security;

namespace ScreenShotX.App;

internal enum AutostartMode
{
    Off,
    /// <summary>Started at sign-in with the user's ordinary rights.</summary>
    Plain,
    /// <summary>Started at sign-in as administrator.</summary>
    Elevated,
}

internal enum AutostartResult
{
    Done,
    /// <summary>The user did not confirm the request for administrator rights.</summary>
    Declined,
    /// <summary>The account is not an administrator's, so there is nothing to start elevated.</summary>
    NotAdministrator,
    Failed,
}

/// <summary>
/// Starting with Windows (spec 05 §5.1, §5.6). The state lives where Windows keeps it, not in
/// the settings file: it belongs to this machine and this copy of the program.
///
/// The ordinary start is a value in the current user's Run key. Programs started from there
/// never get administrator rights, so the elevated start is a scheduled task that runs at
/// sign-in with the highest rights the user has. Creating or removing that task needs
/// administrator rights itself: this program is started once more, elevated, to do just that
/// (<see cref="RunHelper"/>), which is the one moment Windows asks the user to confirm.
/// </summary>
internal static unsafe class Autostart
{
    /// <summary>First argument of the elevated helper launch: <c>--autostart-task on|off SID</c>.</summary>
    public const string HelperArgument = "--autostart-task";

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const int HelperDone = 0, HelperFailed = 1, HelperWrongUser = 3;
    private const int ErrorCancelled = 1223;

    private static string ExePath => Environment.ProcessPath ?? "";

    private static string Command => $"\"{ExePath}\"";

    private static string SchTasks => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    /// <summary>The security identifier of the user this process runs as, in its text form (S-1-5-…).</summary>
    private static string? UserSid
    {
        get
        {
            HANDLE token = default;
            if (!PInvoke.OpenProcessToken(PInvoke.GetCurrentProcess(), TOKEN_ACCESS_MASK.TOKEN_QUERY, &token)) return null;
            try
            {
                byte* buffer = stackalloc byte[256];
                uint needed = 0;
                if (!PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenUser, buffer, 256, &needed)) return null;
                PWSTR text = default;
                if (!PInvoke.ConvertSidToStringSid(((TOKEN_USER*)buffer)->User.Sid, &text)) return null;
                string sid = new(text.Value);
                PInvoke.LocalFree((HLOCAL)(nint)text.Value);
                return sid;
            }
            finally
            {
                PInvoke.CloseHandle(token);
            }
        }
    }

    /// <summary>Set by the self-test: the state can be read but nothing is ever changed, and nobody is asked for rights.</summary>
    public static bool ReadOnly { get; set; }

    /// <summary>How this copy of the program is started at sign-in right now.</summary>
    public static AutostartMode Current => IsElevatedEnabled ? AutostartMode.Elevated : IsEnabled ? AutostartMode.Plain : AutostartMode.Off;

    /// <summary>True if this copy of the program is started at sign-in from the Run key.</summary>
    public static bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(Strings.AppName) is string value && string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Error("The autostart entry could not be read", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// True if the scheduled task exists and starts this copy of the program. Reading it needs
    /// no special rights.
    /// </summary>
    public static bool IsElevatedEnabled
    {
        get
        {
            if (UserSid is not { } sid) return false;
            return RunSchTasks(out string output, "/Query", "/TN", AutostartTask.Name(sid), "/XML") == 0
                   && output.Contains(AutostartTask.PathId(ExePath), StringComparison.Ordinal);
        }
    }

    /// <summary>Turns the ordinary start on or off.</summary>
    public static bool Set(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled) key.SetValue(Strings.AppName, Command);
            else key.DeleteValue(Strings.AppName, throwOnMissingValue: false);
            Log.Info(enabled ? "Starting with Windows: on" : "Starting with Windows: off");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The autostart entry could not be changed", ex);
            return false;
        }
    }

    /// <summary>
    /// Changes how the program starts at sign-in. Going to or from the elevated start asks the
    /// user for administrator rights; nothing changes when they are not given.
    /// </summary>
    public static AutostartResult Apply(AutostartMode wanted)
    {
        var was = Current;
        if (wanted == was) return AutostartResult.Done;
        if (ReadOnly) return AutostartResult.Failed;

        if ((was == AutostartMode.Elevated) != (wanted == AutostartMode.Elevated))
        {
            var result = ChangeTask(wanted == AutostartMode.Elevated);
            if (result != AutostartResult.Done) return result;
        }
        // The two never exist together, or the program would be started twice.
        return Set(wanted == AutostartMode.Plain) ? AutostartResult.Done : AutostartResult.Failed;
    }

    private static AutostartResult ChangeTask(bool enable)
    {
        if (UserSid is not { } sid) return AutostartResult.Failed;
        string mode = enable ? "on" : "off";

        // Already administrator (started by the task itself, for example): no need to ask.
        if (Environment.IsPrivilegedProcess) return FromHelperCode(RunHelper(mode, sid));

        try
        {
            using var helper = Process.Start(new ProcessStartInfo(ExePath, $"{HelperArgument} {mode} {sid}")
            {
                UseShellExecute = true,
                Verb = "runas",
            });
            if (helper is null) return AutostartResult.Failed;
            if (!helper.WaitForExit(60_000))
            {
                Log.Warn("The elevated autostart helper did not finish");
                return AutostartResult.Failed;
            }
            return FromHelperCode(helper.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            Log.Info("Starting as administrator: the request for rights was declined");
            return AutostartResult.Declined;
        }
        catch (Exception ex)
        {
            // The exception's text can name the program's folder, and with it the user.
            Log.Warn($"The elevated autostart helper could not be started: {ex.GetType().Name} {(ex as Win32Exception)?.NativeErrorCode}");
            return AutostartResult.Failed;
        }
    }

    private static AutostartResult FromHelperCode(int code) => code switch
    {
        HelperDone => AutostartResult.Done,
        HelperWrongUser => AutostartResult.NotAdministrator,
        _ => AutostartResult.Failed,
    };

    /// <summary>
    /// The elevated side: creates or removes the scheduled task, then exits. Runs instead of the
    /// app when the program is started with <see cref="HelperArgument"/>.
    /// </summary>
    /// <param name="mode">"on" or "off".</param>
    /// <param name="forSid">The user who asked. When the rights came from another account, that user is not an administrator.</param>
    public static int RunHelper(string mode, string forSid)
    {
        try
        {
            if (!Environment.IsPrivilegedProcess) return HelperFailed;
            if (!string.Equals(UserSid, forSid, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn("Starting as administrator: asked for by an account that is not an administrator");
                return HelperWrongUser;
            }

            string name = AutostartTask.Name(forSid);
            if (mode == "off")
            {
                int removed = RunSchTasks(out _, "/Delete", "/TN", name, "/F");
                Log.Info($"Starting as administrator: off (schtasks {removed})");
                return removed == 0 ? HelperDone : HelperFailed;
            }
            if (mode != "on") return HelperFailed;

            string definition = Path.Combine(Path.GetTempPath(), $"ScreenShotX-autostart-{Guid.NewGuid():N}.xml");
            byte[] content = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes(AutostartTask.Xml(ExePath, forSid))];
            try
            {
                using (var written = new FileStream(definition, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    written.Write(content);
                // The task tool refuses a file that anyone still holds open for writing, so it is
                // closed first and then held open read-only: from here until the tool has read it,
                // nobody can change or remove it. What it holds is checked once more, so what gets
                // registered is exactly what was written above.
                using var file = new FileStream(definition, FileMode.Open, FileAccess.Read, FileShare.Read);
                if (!ReadAll(file).AsSpan().SequenceEqual(content))
                {
                    Log.Warn("Starting as administrator: the task definition was changed before it could be registered");
                    return HelperFailed;
                }
                int created = RunSchTasks(out _, "/Create", "/TN", name, "/XML", definition, "/F");
                Log.Info($"Starting as administrator: on (schtasks {created})");
                return created == 0 ? HelperDone : HelperFailed;
            }
            finally
            {
                try { File.Delete(definition); }
                catch (Exception) { }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"The autostart task could not be changed: {ex.GetType().Name}");
            return HelperFailed;
        }
    }

    private static byte[] ReadAll(FileStream file)
    {
        using var copy = new MemoryStream();
        file.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// Runs the system's task tool without a window. Returns its exit code, or -1. When it fails,
    /// what it said is logged, except for a query: a task that does not exist is the usual answer.
    /// </summary>
    private static int RunSchTasks(out string output, params string[] arguments)
    {
        output = "";
        try
        {
            var start = new ProcessStartInfo(SchTasks)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using var process = Process.Start(start);
            if (process is null) return -1;
            // Drain both pipes on dedicated threads so neither buffer can deadlock and the timeout always applies,
            // without pulling async stream machinery into the NativeAOT binary.
            string localOutput = "", error = "";
            var outReader = new Thread(() => { try { localOutput = process.StandardOutput.ReadToEnd(); } catch { } }) { IsBackground = true };
            var errReader = new Thread(() => { try { error = process.StandardError.ReadToEnd(); } catch { } }) { IsBackground = true };
            outReader.Start();
            errReader.Start();
            if (!process.WaitForExit(10_000))
            {
                process.Kill();
                Log.Warn($"The task scheduler did not answer ({arguments[0]})");
                return -1;
            }
            outReader.Join(2_000);
            errReader.Join(2_000);
            output = localOutput;
            if (process.ExitCode != 0 && arguments[0] != "/Query")
                Log.Warn($"The task scheduler refused ({arguments[0]}, {process.ExitCode}): {string.Join(" ", error.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))}");
            return process.ExitCode;
        }
        catch (Exception ex)
        {
            Log.Warn($"The task scheduler could not be asked: {ex.GetType().Name}");
            return -1;
        }
    }
}
