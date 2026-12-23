using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Diagnostics.Debug;

namespace ScreenShotX.App;

/// <summary>
/// Installing a release in place (spec 06 §6.7): download the package, check it, unpack its files
/// into a staging folder beside the program, put them where the running program's are
/// (<see cref="ProgramSwap"/>) and start it with <see cref="RestartArgument"/>; the new program
/// waits for this process to end. If anything goes wrong, every step is undone and the running
/// copy is as it was.
/// </summary>
internal static unsafe class UpdateInstaller
{
    /// <summary>
    /// First argument of the instance started after an update, followed by the id of the
    /// process that started it and a word only the two of them know: wait for that one to go,
    /// then remove its files.
    /// </summary>
    public const string RestartArgument = "--after-update";

    private const int StartTimeout = 15_000;

    /// <summary>The program's folder.</summary>
    public static string Folder { get; } = Path.GetDirectoryName(Environment.ProcessPath)!;

    private static string StartedEventName(string processId, string secret) => $@"Local\ScreenShotX.Update.{processId}.{secret}";

    /// <summary>
    /// Why this copy cannot replace itself with the release, or <see cref="UpdateProblem.None"/>
    /// with what to download. Nothing is requested or written to find out, except a file that is
    /// created in the program's folder and removed at once, to see whether the folder can be written to.
    /// </summary>
    public static UpdateProblem Obstacle(ReleaseInfo release, out PackagePlan? plan)
    {
        var problem = UpdatePackage.Plan(release, ReleaseInfo.WindowsPlatform, out plan);
        if (problem != UpdateProblem.None) return problem;
        // An administrator's process does not replace its own program with a download (spec 06 §6.7).
        if (Environment.IsPrivilegedProcess) return UpdateProblem.Elevated;
        if (IsSigned(Environment.ProcessPath!)) return UpdateProblem.Signed;
        return CanWrite(Folder) && CanRename(Environment.ProcessPath!) ? UpdateProblem.None : UpdateProblem.FolderNotWritable;
    }

    /// <summary>Whether this user may rename the program file, which is what replacing it comes down to. Nothing is changed.</summary>
    private static bool CanRename(string own)
    {
        const uint delete = 0x00010000;
        fixed (char* name = own)
        {
            var handle = PInvoke.CreateFile(name, delete, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
                null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, 0, default);
            if (handle.IsNull || (nint)handle.Value == -1) return false;
            PInvoke.CloseHandle(handle);
            return true;
        }
    }

    /// <summary>A signed copy only takes a new one from the same signer, which this build cannot check: it does not install.</summary>
    private static bool IsSigned(string file)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            byte[] start = new byte[4096];
            int read = stream.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
            return UpdatePackage.HasSignature(start.AsSpan(0, read));
        }
        catch (Exception)
        {
            // A program that cannot read its own file does not replace it either.
            return true;
        }
    }

    private static bool CanWrite(string folder)
    {
        try
        {
            string probe = Path.Combine(folder, $"ScreenShotX.{Environment.ProcessId}.probe");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Downloads the package and checks that it is the file the release lists. Call from a worker thread.</summary>
    public static UpdateProblem Download(PackagePlan plan, Action<long, long> progress, Func<bool> cancelled, out byte[] package)
    {
        package = [];
        // Held against the rules once more, right before the request.
        if (!UpdatePackage.IsReleaseDownload(plan.Url)) return UpdateProblem.ForeignAddress;

        Log.Info($"Update: downloading the package of {plan.Version}");
        var download = Updater.Download(plan.Url, UpdatePackage.MaxPackageBytes, progress, cancelled);
        if (download.Problem != UpdateProblem.None || download.Data is not { } data)
        {
            Log.Warn($"Update: download failed, {download.Problem} {download.Status}");
            return download.Problem == UpdateProblem.None ? UpdateProblem.ServerError : download.Problem;
        }
        // Before anything of the package is looked at: it must be the file the release lists.
        if (!UpdatePackage.DigestMatches(SHA256.HashData(data), plan.Sha256)) return UpdateProblem.DigestMismatch;
        package = data;
        return UpdateProblem.None;
    }

    /// <summary>
    /// Unpacks a package into a staging folder in the program's folder and checks every file there.
    /// Nothing of the running copy is touched. Call from a worker thread.
    /// </summary>
    /// <param name="version">The release's version: the program in the package must have exactly this one.</param>
    /// <param name="folder">The program's folder.</param>
    /// <returns><see cref="UpdateProblem.None"/> with the files ready, or why not; then nothing is left behind.</returns>
    public static UpdateProblem Stage(byte[] package, string version, string folder, Func<bool> cancelled, out PreparedUpdate? prepared)
    {
        prepared = null;
        var problem = UpdatePackage.Open(new MemoryStream(package), out var entries);
        if (problem != UpdateProblem.None) return problem;

        // The folder's name is ours; the names from the archive have been checked to be plain
        // relative paths, and each one is held against the folder once more before it is used.
        var update = new PreparedUpdate(version, Path.Combine(folder, $"{ProgramSwap.StagingPrefix}{Environment.ProcessId}"), []);
        try
        {
            ProgramSwap.TryDeleteFolder(update.Folder);
            foreach (var entry in entries)
            {
                problem = cancelled() ? UpdateProblem.Cancelled : Stage(entry, update);
                if (problem != UpdateProblem.None) return problem;
            }
            problem = CheckProgram(update);
            if (problem != UpdateProblem.None) return problem;
            prepared = update;
            Log.Info($"Update: the package of {version} is checked, {update.Files.Count} files");
            return UpdateProblem.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Update: the new files could not be written: {ex.GetType().Name}");
            return UpdateProblem.FolderNotWritable;
        }
        finally
        {
            if (prepared is null) update.Discard();
        }
    }

    private static UpdateProblem Stage(ZipArchiveEntry entry, PreparedUpdate update)
    {
        string name = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
        string staged = Path.GetFullPath(Path.Combine(update.Folder, name));
        if (!staged.StartsWith(Path.GetFullPath(update.Folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return UpdateProblem.UnsafeName;
        Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
        using (var writer = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            if (!UpdatePackage.Unpack(entry, writer)) return UpdateProblem.Damaged;

        // From here on nobody can write to the file; what is checked below is what gets installed.
        var hold = new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        update.Files.Add(new PreparedFile(name, staged, hold));
        return UpdatePackage.Check(entry, hold);
    }

    /// <summary>Whether the staged program is this product in the release's version. The file is read, not run.</summary>
    private static UpdateProblem CheckProgram(PreparedUpdate update)
    {
        var program = update.Files.Single(f => f.Path == UpdatePackage.ProgramName);
        var info = FileVersionInfo.GetVersionInfo(program.Staged);
        if (info.ProductName != UpdatePackage.ProductName) return UpdateProblem.WrongProgram;
        if (!VersionNumber.IsFileVersion(update.Version, info.FileMajorPart, info.FileMinorPart, info.FileBuildPart, info.FilePrivatePart)) return UpdateProblem.WrongVersion;
        // The version was read through the name: it must have been read from the file that is held.
        return program.IsAt(program.Staged) ? UpdateProblem.None : UpdateProblem.NotReplaced;
    }

    /// <summary>
    /// Puts the prepared files in place of the running copy's and starts the new program. On
    /// success the caller exits; the new instance takes over when this process has gone. On
    /// failure every file has its place back; when even that cannot be done the answer is
    /// <see cref="UpdateProblem.NotRestored"/> and what is missing is in <c>ScreenShotX.previous</c>.
    /// </summary>
    /// <param name="configPath">The settings file this instance was started with (<c>--config</c>), or null.</param>
    public static UpdateProblem Commit(PreparedUpdate update, string? configPath)
    {
        var swap = new ProgramSwap(update);
        var problem = swap.PutInPlace();
        if (problem == UpdateProblem.None && !StartNew(swap.Program, configPath))
        {
            Log.Warn("Update: the new version did not start");
            problem = swap.Undo() ? UpdateProblem.NotStarted : UpdateProblem.NotRestored;
        }
        if (problem == UpdateProblem.None)
        {
            swap.Accept();
            Log.Info($"Update: {update.Version} is in place and started, {update.Files.Count} files");
        }
        update.Discard();
        return problem;
    }

    /// <summary>Starts the new program. False when it does not say within a while that it runs; it is ended then.</summary>
    private static bool StartNew(string program, string? configPath)
    {
        // The new instance says "I run" through this before it waits for us to go.
        string id = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Nobody else can know the name of the signal, so nobody else can give it or sit on it.
        string secret = Guid.NewGuid().ToString("N");
        Process? started = null;
        bool runs = false;
        try
        {
            using var signal = new EventWaitHandle(false, EventResetMode.ManualReset, StartedEventName(id, secret), out bool created);
            if (!created) return false;
            var start = new ProcessStartInfo(program) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(program) };
            foreach (string argument in new[] { RestartArgument, id, secret }) start.ArgumentList.Add(argument);
            // The command of the launch that started this instance is not repeated; its settings file is.
            if (configPath is not null)
            {
                start.ArgumentList.Add("--config");
                start.ArgumentList.Add(configPath);
            }
            // A file the system cannot run must not put up the system's own error box, which would
            // sit on the screen while this side waits; the child inherits the mode. Our message follows.
            THREAD_ERROR_MODE previousMode = default;
            bool modeChanged = PInvoke.SetThreadErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOOPENFILEERRORBOX, &previousMode);
            try { started = Process.Start(start); }
            finally { if (modeChanged) PInvoke.SetThreadErrorMode(previousMode, null); }
            for (int waited = 0; !runs && started is not null && waited < StartTimeout && !started.HasExited; waited += 100)
                runs = signal.WaitOne(100);
            if (!runs && started is { HasExited: false })
            {
                started.Kill();
                // Its file is free only when it has really gone.
                started.WaitForExit(15_000);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Update: the new version could not be started: {ex.GetType().Name}");
        }
        finally
        {
            started?.Dispose();
        }
        return runs;
    }

    // ---- The instance started after an update ----

    /// <summary>Whether the arguments are those of a start after an update; the rest are the ordinary ones.</summary>
    /// <param name="previous">Names the signal the previous instance waits for: its process id and the secret.</param>
    public static bool IsRestart(string[] args, out (string Id, string Secret) previous, out string[] rest)
    {
        previous = default;
        rest = args;
        if (args is not [RestartArgument, var id, var secret, ..] || id.Length is 0 or > 10 || !id.All(char.IsAsciiDigit)
            || secret.Length != 32 || !secret.All(char.IsAsciiHexDigitLower)) return false;
        previous = (id, secret);
        rest = args[3..];
        return true;
    }

    /// <summary>Tells the instance that started this one that the new version runs.</summary>
    public static void SignalStarted((string Id, string Secret) previous)
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(StartedEventName(previous.Id, previous.Secret), out var signal))
            {
                signal.Set();
                signal.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Update: the previous instance could not be told: {ex.GetType().Name}");
        }
    }
}

/// <summary>
/// The user's side of installing an update (spec 06 §6.7): the question, the progress window
/// with its Cancel button, and the messages. Lives on the UI thread; the download runs on a
/// worker thread and posts back to the host window.
/// </summary>
internal sealed unsafe class UpdateFlow(HWND host, uint message, nuint timer, Func<bool> captureOpen, Action<string, string, bool, Action?> notify, Action quit)
{
    private const int Finished = 1, Progress = 2;

    /// <summary>One download. The lock is held while files are written, so whoever cancels waits only for that.</summary>
    private sealed class Run(int number)
    {
        // Messages carry the number: one that is under way when the run is cancelled is not taken for the next one's.
        public readonly int Number = number;
        public volatile bool Cancelled;
        public long Received, Total = -1, Posted;
        public UpdateProblem Problem;
        public PreparedUpdate? Prepared;
    }

    private Run? _run;
    private int _runs;
    private bool _asking;
    private UpdateProgressWindow? _window;

    public bool Installing => _run is not null;

    /// <summary>
    /// Asks what to do about a newer release. A copy that can replace itself offers "Install and
    /// restart"; one that cannot says why and offers the download page.
    /// </summary>
    public void Offer(ReleaseInfo release)
    {
        // The question is a window with its own message loop: a second one must not open behind it.
        if (Installing || _asking) return;
        _asking = true;
        try
        {
            Ask(release);
        }
        finally
        {
            _asking = false;
        }
    }

    private void Ask(ReleaseInfo release)
    {
        var obstacle = UpdateInstaller.Obstacle(release, out var plan);
        string heading = string.Format(Strings.UpdateAvailableTitle, release.Version);
        if (obstacle == UpdateProblem.None && plan is not null)
        {
            int choice = Dialogs.Choose(Strings.UpdateTitle, heading, string.Format(Strings.UpdateOfferInstall, Updater.Version),
                Strings.UpdateInstallButton, Strings.UpdateNotesButton, Strings.UpdateLaterButton);
            if (choice == 0) Start(plan);
            else if (choice == 1) Dialogs.Open(release.PageUrl);
        }
        else
        {
            Log.Info($"Update: not installable in place ({obstacle})");
            int choice = Dialogs.Choose(Strings.UpdateTitle, heading, string.Format(Strings.UpdateOfferPage, Updater.Version, Strings.UpdateProblemText(obstacle)),
                Strings.UpdatePageButton, Strings.UpdateLaterButton);
            if (choice == 0) Dialogs.Open(release.PageUrl);
        }
    }

    /// <summary>Starts the download. Never while a capture is open.</summary>
    public void Start(PackagePlan plan)
    {
        if (Installing) return;
        if (captureOpen())
        {
            notify(Strings.UpdateCaptureOpenTitle, Strings.UpdateProblemText(UpdateProblem.CaptureOpen), true, null);
            return;
        }
        var run = _run = new Run(++_runs);
        _window = UpdateProgressWindow.Open(plan.Version, Cancel);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                run.Problem = UpdateInstaller.Download(plan, (received, total) => ShowProgress(run, received, total), () => run.Cancelled, out byte[] package);
                lock (run)
                {
                    if (run.Problem == UpdateProblem.None)
                        run.Problem = UpdateInstaller.Stage(package, plan.Version, UpdateInstaller.Folder, () => run.Cancelled, out run.Prepared);
                }
            }
            catch (Exception ex)
            {
                // Nothing here may take the app down.
                Log.Error("Update: preparing failed", ex);
                run.Problem = UpdateProblem.NotReplaced;
            }
            PInvoke.PostMessage(host, message, Finished, (LPARAM)run.Number);
        });
    }

    private void ShowProgress(Run run, long received, long total)
    {
        Volatile.Write(ref run.Received, received);
        Volatile.Write(ref run.Total, total);
        // A few times a second is plenty for a progress bar.
        long now = Environment.TickCount64;
        if (now - run.Posted < 100) return;
        run.Posted = now;
        PInvoke.PostMessage(host, message, Progress, (LPARAM)run.Number);
    }

    /// <summary>A message posted by the worker thread arrived at the host window.</summary>
    public void OnPosted(nuint what, nint number)
    {
        if (_run is not { } run || run.Number != number) return;
        if (what == Progress)
        {
            _window?.Show(Volatile.Read(ref run.Received), Volatile.Read(ref run.Total));
        }
        else if (run.Problem != UpdateProblem.None)
        {
            Fail(run.Problem);
        }
        else
        {
            _window?.ShowInstalling();
            TryCommit();
        }
    }

    /// <summary>
    /// Replaces the program and restarts, unless a capture has been opened meanwhile: then it
    /// waits, looking again twice a second, until the capture is closed.
    /// </summary>
    public void TryCommit()
    {
        PInvoke.KillTimer(host, timer);
        if (_run?.Prepared is not { } prepared) return;
        if (captureOpen())
        {
            PInvoke.SetTimer(host, timer, 500, null);
            return;
        }

        var problem = UpdateInstaller.Commit(prepared, AppSettings.IsCustomPath ? AppSettings.FilePath : null);
        if (problem != UpdateProblem.None)
        {
            Fail(problem);
            return;
        }
        Close();
        // The new instance is waiting for this one to go.
        quit();
    }

    /// <summary>
    /// The user cancelled, or the app is exiting: nothing of the update stays. A download that hangs
    /// is not waited for; it ends by itself and is thrown away.
    /// </summary>
    public void Cancel()
    {
        if (_run is not { } run) return;
        Log.Info("Update: cancelled");
        run.Cancelled = true;
        lock (run) run.Prepared?.Discard();
        Close();
    }

    private void Fail(UpdateProblem problem)
    {
        Close();
        Log.Info($"Update: not installed ({problem})");
        string text = Strings.UpdateProblemText(problem);
        Dialogs.Warn(default, Strings.UpdateFailedTitle, problem == UpdateProblem.NotRestored ? text : string.Format(Strings.UpdateFailed, text));
    }

    private void Close()
    {
        PInvoke.KillTimer(host, timer);
        _run = null;
        _window?.Close();
        _window = null;
    }
}
