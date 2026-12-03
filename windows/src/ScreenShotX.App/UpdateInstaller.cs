using System.Diagnostics;
using Windows.Win32.Security.Cryptography;
using Windows.Win32.Storage.FileSystem;

namespace ScreenShotX.App;

/// <summary>A new program file, checked and waiting beside the running one.</summary>
/// <param name="File">Its path, in the program's own folder.</param>
/// <param name="Hold">
/// Keeps the file open so that nobody can change it between the check and the moment it is
/// put in place; renaming it stays possible.
/// </param>
internal sealed record PreparedUpdate(string Version, string File, FileStream Hold) : IDisposable
{
    public void Dispose() => Hold.Dispose();

    /// <summary>Gives the update up: the file is removed.</summary>
    public void Discard()
    {
        Hold.Dispose();
        UpdateInstaller.TryDelete(File);
    }
}

/// <summary>
/// Installing a release in place (spec 06 §6.7): download the package, check it, take the one
/// program file out of it, put it where the running program is and start it.
///
/// A running program cannot be overwritten on Windows, but it can be renamed: the running file
/// becomes <c>ScreenShotX.old.exe</c>, the new one takes its name and is started with
/// <see cref="RestartArgument"/>; it waits for this process to end and removes the old file.
/// If anything goes wrong, the names are put back and the running copy is as it was.
/// </summary>
internal static unsafe class UpdateInstaller
{
    /// <summary>
    /// First argument of the instance started after an update, followed by the id of the
    /// process that started it and a word only the two of them know: wait for that one to go,
    /// then remove its file.
    /// </summary>
    public const string RestartArgument = "--after-update";

    private const int StartTimeout = 15_000, PreviousExitTimeout = 120_000;

    private static string? OwnPath => Environment.ProcessPath;

    /// <summary>The name the running file takes while the new one is tried: <c>NAME.old.exe</c>.</summary>
    public static string OldPath(string own) => Path.ChangeExtension(own, ".old.exe");

    private static string FailedPath(string own) => Path.ChangeExtension(own, $".failed-{Environment.ProcessId}-{Environment.TickCount64}.tmp");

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
        if (OwnPath is not { } own || Path.GetDirectoryName(own) is not { } folder) return UpdateProblem.FolderNotWritable;
        if (IsSigned(own)) return UpdateProblem.Signed;
        return CanWrite(folder) && CanRename(own) ? UpdateProblem.None : UpdateProblem.FolderNotWritable;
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

    /// <summary>Whether the file at a path is the very file an open handle belongs to, not another one put under its name.</summary>
    private static bool SameFile(FileStream held, string path)
    {
        try
        {
            using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            BY_HANDLE_FILE_INFORMATION a, b;
            return PInvoke.GetFileInformationByHandle((HANDLE)held.SafeFileHandle.DangerousGetHandle(), &a)
                && PInvoke.GetFileInformationByHandle((HANDLE)other.SafeFileHandle.DangerousGetHandle(), &b)
                && a.dwVolumeSerialNumber == b.dwVolumeSerialNumber && a.nFileIndexHigh == b.nFileIndexHigh && a.nFileIndexLow == b.nFileIndexLow;
        }
        catch (Exception)
        {
            return false;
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

    /// <summary>
    /// Downloads and checks the package and writes the new program file beside the running
    /// one, under a name of its own. Nothing of the running copy is touched. Call from a worker thread.
    /// </summary>
    /// <returns><see cref="UpdateProblem.None"/> with the file ready, or why not; then nothing is left behind.</returns>
    public static UpdateProblem Prepare(PackagePlan plan, Action<long, long> progress, Func<bool> cancelled, out PreparedUpdate? prepared)
    {
        prepared = null;
        if (OwnPath is not { } own) return UpdateProblem.FolderNotWritable;
        // Held against the rules once more, right before the request.
        if (!UpdatePackage.IsReleaseDownload(plan.Url) || plan.Sha256.Length != 64) return UpdateProblem.ForeignAddress;

        Log.Info($"Update: downloading the package of {plan.Version}");
        var download = Updater.Download(plan.Url, UpdatePackage.MaxPackageBytes, progress, cancelled);
        if (download.Problem != UpdateProblem.None || download.Data is not { } package)
        {
            Log.Warn($"Update: download failed, {download.Problem} {download.Status}");
            return download.Problem == UpdateProblem.None ? UpdateProblem.ServerError : download.Problem;
        }
        if (package.Length > UpdatePackage.MaxPackageBytes) return UpdateProblem.TooLarge;

        // Before anything of the package is looked at: it must be the file the release lists.
        if (Sha256(package) is not { } hash || !UpdatePackage.DigestMatches(hash, plan.Sha256)) return UpdateProblem.DigestMismatch;
        if (UpdatePackage.ExtractProgram(package, out var problem) is not { } program) return problem;
        if (cancelled()) return UpdateProblem.Cancelled;

        // The name is ours; nothing from the archive goes into a path.
        string file = own + $".update-{Environment.ProcessId}.tmp";
        FileStream? hold = null;
        bool keep = false;
        try
        {
            File.Delete(file);
            using (var writer = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) writer.Write(program);

            // From here on nobody can write to the file; what is checked below is what gets installed.
            hold = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            byte[] written = new byte[program.Length];
            if (hold.Length != program.Length || hold.ReadAtLeast(written, written.Length, throwOnEndOfStream: false) != written.Length
                || !written.AsSpan().SequenceEqual(program))
                problem = UpdateProblem.NotReplaced;
            else if (!ReadVersion(file, out uint most, out uint least, out string? product) || product != UpdatePackage.ProductName)
                problem = UpdateProblem.WrongProgram;
            else if (!VersionNumber.IsFileVersion(plan.Version, most, least))
                problem = UpdateProblem.WrongVersion;
            // The version was read through the name: it must have been read from the file that is held.
            else if (!SameFile(hold, file))
                problem = UpdateProblem.NotReplaced;
            else
            {
                prepared = new PreparedUpdate(plan.Version, file, hold);
                keep = true;
                Log.Info($"Update: the package of {plan.Version} is checked");
                return UpdateProblem.None;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Update: the new file could not be written: {ex.GetType().Name}");
            problem = ex is IOException or UnauthorizedAccessException ? UpdateProblem.FolderNotWritable : UpdateProblem.NotReplaced;
        }
        finally
        {
            if (!keep)
            {
                hold?.Dispose();
                TryDelete(file);
            }
        }
        return problem;
    }

    /// <summary>
    /// Puts the prepared file in place of the running one and starts it. On success the caller
    /// exits; the new instance takes over when this process has gone. On failure the running
    /// file has its name back and the prepared file is removed; when even that cannot be done
    /// the answer is <see cref="UpdateProblem.NotRestored"/> and the program is on disk as NAME.old.exe.
    /// </summary>
    /// <param name="configPath">The settings file this instance was started with (<c>--config</c>), or null.</param>
    public static UpdateProblem Commit(PreparedUpdate update, string? configPath)
    {
        if (OwnPath is not { } own)
        {
            update.Discard();
            return UpdateProblem.NotReplaced;
        }
        string old = OldPath(own);
        try
        {
            // Left by an earlier update whose clean-up did not get to it.
            File.Delete(old);
            File.Move(own, old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Update: the running file could not be renamed: {ex.GetType().Name}");
            update.Discard();
            return UpdateProblem.NotReplaced;
        }
        try
        {
            File.Move(update.File, own);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Update: the new file could not be put in place: {ex.GetType().Name}");
            bool back = Restore(own, old, removeNew: File.Exists(own));
            update.Discard();
            return back ? UpdateProblem.NotReplaced : UpdateProblem.NotRestored;
        }
        // What now carries the program's name must be the file that was checked, and no other.
        if (!SameFile(update.Hold, own))
        {
            Log.Warn("Update: the file put in place is not the one that was checked");
            update.Dispose();
            return Restore(own, old, removeNew: true) ? UpdateProblem.NotReplaced : UpdateProblem.NotRestored;
        }

        // The new instance says "I run" through this before it waits for us to go.
        string id = Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        // Nobody else can know the name of the signal, so nobody else can give it or sit on it.
        string secret = Guid.NewGuid().ToString("N");
        Process? started = null;
        bool running = false;
        try
        {
            using var signal = new EventWaitHandle(false, EventResetMode.ManualReset, StartedEventName(id, secret), out bool created);
            if (!created) throw new InvalidOperationException("the signal exists already");
            var start = new ProcessStartInfo(own) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(own) };
            start.ArgumentList.Add(RestartArgument);
            start.ArgumentList.Add(id);
            start.ArgumentList.Add(secret);
            // The command of the launch that started this instance is not repeated; its settings file is.
            if (configPath is not null)
            {
                start.ArgumentList.Add("--config");
                start.ArgumentList.Add(configPath);
            }
            // A file the system cannot run must not put up the system's own error box, which would
            // sit on the screen while this side waits; the child inherits the mode. Our message follows.
            var mode = PInvoke.SetErrorMode(global::Windows.Win32.System.Diagnostics.Debug.THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | global::Windows.Win32.System.Diagnostics.Debug.THREAD_ERROR_MODE.SEM_NOOPENFILEERRORBOX);
            try { started = Process.Start(start); }
            finally { PInvoke.SetErrorMode(mode); }
            for (int waited = 0; started is not null && !running && waited < StartTimeout && !started.HasExited; waited += 100)
                running = signal.WaitOne(100);
        }
        catch (Exception ex)
        {
            Log.Warn($"Update: the new version could not be started: {ex.GetType().Name}");
        }

        if (!running)
        {
            // It did not come up: end it if it is still there, and take the old file back.
            try
            {
                if (started is { HasExited: false })
                {
                    started.Kill();
                    // Its file is free only when it has really gone.
                    started.WaitForExit(15_000);
                }
            }
            catch (Exception)
            {
                // Gone already.
            }
            started?.Dispose();
            update.Dispose();
            if (!Restore(own, old, removeNew: true)) return UpdateProblem.NotRestored;
            Log.Warn("Update: the new version did not start; the previous one is back in place");
            return UpdateProblem.NotStarted;
        }

        started?.Dispose();
        update.Dispose();
        Log.Info($"Update: {update.Version} is in place and started");
        return UpdateProblem.None;
    }

    /// <summary>
    /// Gives the running file its name back. Each step is tried for a while on its own, since a
    /// file that was running a moment ago, or that a virus scanner is reading, is busy for a moment.
    /// </summary>
    /// <returns>False when the program is still on disk as NAME.old.exe and not under its own name.</returns>
    private static bool Restore(string own, string old, bool removeNew)
    {
        if (removeNew)
        {
            // A file that was just running may not be deletable yet; it can be renamed out of the way.
            string failed = FailedPath(own);
            if (Retry(() => File.Move(own, failed))) TryDelete(failed);
            else Retry(() => File.Delete(own));
        }
        if (Retry(() => File.Move(old, own))) return true;
        Log.Warn("Update: the previous file could not be put back; it is beside the program as " + Path.GetFileName(old));
        return false;
    }

    private static bool Retry(Action step)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            try
            {
                step();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
        return false;
    }

    /// <summary>
    /// Removes what an update that was interrupted (the app was ended in the middle) left in the
    /// program's folder. Only one instance runs, so at its start any such file is stale.
    /// </summary>
    public static void Sweep()
    {
        try
        {
            if (OwnPath is not { } own || Path.GetDirectoryName(own) is not { } folder) return;
            string name = Path.GetFileName(own), stem = Path.GetFileNameWithoutExtension(own);
            foreach (string pattern in new[] { name + ".update-*.tmp", stem + ".failed-*.tmp" })
                foreach (string file in Directory.EnumerateFiles(folder, pattern))
                    TryDelete(file);
        }
        catch (Exception)
        {
            // A folder that cannot be listed has nothing of ours in it.
        }
    }

    public static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception)
        {
            // Left behind; it is removed the next time the app starts.
        }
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

    /// <summary>Waits until the previous instance has given up the single-instance lock. False when it does not.</summary>
    public static bool WaitForPrevious(Mutex instance)
    {
        try
        {
            return instance.WaitOne(PreviousExitTimeout);
        }
        catch (AbandonedMutexException)
        {
            // The previous instance ended without releasing it: the lock is ours.
            return true;
        }
    }

    /// <summary>Removes the file of the version that was running before the update.</summary>
    public static void RemoveOldFile()
    {
        if (OwnPath is not { } own) return;
        string old = OldPath(own);
        // The file is free a moment after its process has gone.
        for (int attempt = 0; attempt < 20 && File.Exists(old); attempt++)
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
        Log.Info(File.Exists(old) ? "Update: the previous version's file could not be removed yet" : $"Updated to {Updater.Version}");
    }

    // ---- Checks that need the system ----

    /// <summary>SHA-256 by the system's cryptography (BCrypt). Null when it is not available.</summary>
    public static byte[]? Sha256(ReadOnlySpan<byte> data)
    {
        if (PInvoke.BCryptOpenAlgorithmProvider(out var algorithm, "SHA256", null, 0).Value != 0) return null;
        try
        {
            byte[] hash = new byte[32];
            fixed (byte* input = data)
            fixed (byte* output = hash)
                return PInvoke.BCryptHash(algorithm, null, 0, input, (uint)data.Length, output, (uint)hash.Length).Value == 0 ? hash : null;
        }
        finally
        {
            PInvoke.BCryptCloseAlgorithmProvider(algorithm, 0);
        }
    }

    /// <summary>The version and product name in a program file's version resource. The file is read, not run.</summary>
    public static bool ReadVersion(string file, out uint most, out uint least, out string? product)
    {
        most = least = 0;
        product = null;
        fixed (char* name = file)
        {
            uint size = PInvoke.GetFileVersionInfoSize(name, (uint*)null);
            if (size is 0 or > 1024 * 1024) return false;
            byte[] block = new byte[size];
            fixed (byte* data = block)
            {
                if (!PInvoke.GetFileVersionInfo(name, 0, size, data)) return false;
                if (!Query(data, @"\", out void* value, out uint length) || length < sizeof(VS_FIXEDFILEINFO)) return false;
                var info = (VS_FIXEDFILEINFO*)value;
                if (info->dwSignature != 0xFEEF04BD) return false;
                most = info->dwFileVersionMS;
                least = info->dwFileVersionLS;

                // The texts are kept per language; the program has one.
                if (Query(data, @"\VarFileInfo\Translation", out value, out length) && length >= 4)
                {
                    ushort language = ((ushort*)value)[0], codePage = ((ushort*)value)[1];
                    if (Query(data, $@"\StringFileInfo\{language:x4}{codePage:x4}\ProductName", out value, out length) && length is > 0 and < 256)
                        product = new string((char*)value, 0, (int)length).TrimEnd((char)0);
                }
                return true;
            }
        }
    }

    private static bool Query(byte* block, string what, out void* value, out uint length)
    {
        void* found = null;
        uint size = 0;
        bool ok;
        fixed (char* name = what) ok = PInvoke.VerQueryValue(block, name, &found, &size);
        value = found;
        length = size;
        return ok && found is not null;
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

    private volatile bool _cancelled;
    private volatile bool _committing;
    private int _run;
    private readonly ManualResetEventSlim _workerDone = new(true);
    private long _received, _total;
    private long _lastProgressPost;
    private UpdateProblem _problem;
    private PreparedUpdate? _prepared;
    private UpdateProgressWindow? _window;

    private bool _asking;

    public bool Installing { get; private set; }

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
        Installing = true;
        _cancelled = false;
        _received = 0;
        _total = -1;
        _committing = false;
        _prepared = null;
        _problem = UpdateProblem.None;
        _window = UpdateProgressWindow.Open(plan.Version, () => { if (!_committing) _cancelled = true; });
        HWND target = host;
        uint posted = message;
        // Messages carry the number of the run they belong to; any other is not from this download.
        int run = ++_run;
        _workerDone.Reset();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            PreparedUpdate? prepared = null;
            UpdateProblem problem;
            try
            {
                problem = UpdateInstaller.Prepare(plan, (received, total) =>
                {
                    Volatile.Write(ref _received, received);
                    Volatile.Write(ref _total, total);
                    // A few times a second is plenty for a progress bar.
                    long now = Environment.TickCount64;
                    if (now - Volatile.Read(ref _lastProgressPost) < 100) return;
                    Volatile.Write(ref _lastProgressPost, now);
                    PInvoke.PostMessage(target, posted, Progress, (LPARAM)run);
                }, () => _cancelled, out prepared);
            }
            catch (Exception ex)
            {
                // Nothing here may take the app down, and nothing half-done may stay.
                Log.Error("Update: preparing failed", ex);
                problem = UpdateProblem.NotReplaced;
            }
            // The app is leaving, or the user cancelled at the last moment: the file is not kept.
            if (_cancelled && prepared is not null)
            {
                prepared.Discard();
                prepared = null;
                problem = UpdateProblem.Cancelled;
            }
            _prepared = prepared;
            _problem = problem;
            _workerDone.Set();
            PInvoke.PostMessage(target, posted, Finished, (LPARAM)run);
        });
    }

    /// <summary>A message posted by the worker thread arrived at the host window.</summary>
    public void OnPosted(nuint what, nint run)
    {
        // Not from the download under way, or sent before it has ended: not ours.
        if (run != _run || !Installing) return;
        if (what == Finished && !_workerDone.IsSet) return;
        if (what == Progress)
        {
            _window?.Show(Volatile.Read(ref _received), Volatile.Read(ref _total));
            return;
        }
        if (what != Finished || !Installing) return;

        if (_problem != UpdateProblem.None || _prepared is null)
        {
            Fail(_cancelled ? UpdateProblem.Cancelled : _problem == UpdateProblem.None ? UpdateProblem.NotReplaced : _problem);
            return;
        }
        if (_cancelled)
        {
            Fail(UpdateProblem.Cancelled);
            return;
        }
        _committing = true;
        _window?.ShowChecked();
        TryCommit();
    }

    /// <summary>
    /// Replaces the program and restarts, unless a capture has been opened meanwhile: then it
    /// waits, looking again twice a second, until the capture is closed.
    /// </summary>
    public void TryCommit()
    {
        PInvoke.KillTimer(host, timer);
        if (!Installing || _prepared is not { } prepared) return;
        if (captureOpen())
        {
            PInvoke.SetTimer(host, timer, 500, null);
            return;
        }

        _prepared = null;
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

    /// <summary>The app is exiting: a download under way is given up and nothing is left behind.</summary>
    public void Abandon()
    {
        _cancelled = true;
        // The download stops at its next step; what it has written is removed before the process ends.
        if (!_workerDone.Wait(10_000)) Log.Warn("Update: the download did not stop in time");
        _prepared?.Discard();
        _prepared = null;
        Close();
    }

    private void Fail(UpdateProblem problem)
    {
        _prepared?.Discard();
        _prepared = null;
        Close();
        Log.Info($"Update: not installed ({problem})");
        // Cancelling is the user's own doing and needs no message.
        if (problem == UpdateProblem.NotRestored)
            Dialogs.Warn(default, Strings.UpdateFailedTitle, Strings.UpdateProblemText(problem));
        else if (problem != UpdateProblem.Cancelled)
            Dialogs.Warn(default, Strings.UpdateFailedTitle, string.Format(Strings.UpdateFailed, Strings.UpdateProblemText(problem)));
    }

    private void Close()
    {
        PInvoke.KillTimer(host, timer);
        Installing = false;
        _window?.Destroy();
        _window = null;
    }
}

/// <summary>The small window shown while an update is downloaded: what is happening, how far it is, and Cancel.</summary>
internal sealed unsafe class UpdateProgressWindow : FormWindow
{
    private const string ClassName = "ScreenShotX.UpdateProgress";
    private const uint PbmSetRange32 = PInvoke.WM_USER + 6, PbmSetPos = PInvoke.WM_USER + 2;
    private const int Width = 380, Height = 128;

    private readonly Action _cancel;
    private readonly HWND _text, _bar, _button;
    private bool _checked;
    private long _received, _total = -1;

    private UpdateProgressWindow(string version, Action cancel)
    {
        _cancel = cancel;
        CreateForm(ClassName, () => Strings.UpdateTitle, Width, Height);
        _text = Label(string.Format(Strings.UpdateDownloading, version, ""), 16, 16, Width - 32, 20);
        _bar = Control("msctls_progress32", "", 0, 0, 16, 46, Width - 32, 18, 0, tabStop: false);
        PInvoke.SendMessage(_bar, PbmSetRange32, default, (LPARAM)1000);
        _button = Button(() => Strings.SettingsCancel, Width - 16 - 96, 84, 96, IdCancel);
        Version = version;
        if (!Dialogs.Silent) ShowForm();
    }

    public string Version { get; }

    public static UpdateProgressWindow Open(string version, Action cancel) => new(version, cancel);

    /// <summary>How far the download is; without a total only the amount received is shown.</summary>
    public void Show(long received, long total)
    {
        if (Handle.IsNull) return;
        (_received, _total) = (received, total);
        string megabytes = total > 0
            ? string.Format(Strings.UpdateProgressOf, received / 1048576.0, total / 1048576.0)
            : string.Format(Strings.UpdateProgressSoFar, received / 1048576.0);
        SetText(_text, string.Format(Strings.UpdateDownloading, Version, megabytes));
        if (total > 0) PInvoke.SendMessage(_bar, PbmSetPos, (WPARAM)(nuint)Math.Clamp(received * 1000 / total, 0, 1000), default);
    }

    /// <summary>The package is checked; what follows cannot be cancelled.</summary>
    public void ShowChecked()
    {
        if (Handle.IsNull) return;
        _checked = true;
        SetText(_text, string.Format(Strings.UpdateInstalling, Version));
        PInvoke.SendMessage(_bar, PbmSetPos, (WPARAM)(nuint)1000, default);
        SetEnabled(_button, false);
    }

    protected override void OnCommand(int id, int code) { }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        if (_checked) SetText(_text, string.Format(Strings.UpdateInstalling, Version));
        else Show(_received, _total);
    }

    // Cancel, Esc and the close box all mean the same; the window goes when the download has stopped.
    protected override void OnCancel()
    {
        if (_checked) return;
        SetEnabled(_button, false);
        _cancel();
    }
}
