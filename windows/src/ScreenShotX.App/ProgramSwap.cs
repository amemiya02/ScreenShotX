using Windows.Win32.Storage.FileSystem;

namespace ScreenShotX.App;

/// <summary>One file of a new version, checked and waiting in the staging folder.</summary>
/// <param name="Path">Where it goes, relative to the program's folder, with the system's separator.</param>
/// <param name="Staged">Where it is now.</param>
/// <param name="Hold">
/// Keeps the file open so that nobody can change it between the check and the moment it is
/// put in place; renaming it stays possible.
/// </param>
internal sealed record PreparedFile(string Path, string Staged, FileStream Hold)
{
    /// <summary>Whether the file at a path is this very one, not another put under its name.</summary>
    public unsafe bool IsAt(string path)
    {
        try
        {
            using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            BY_HANDLE_FILE_INFORMATION a, b;
            return PInvoke.GetFileInformationByHandle((HANDLE)Hold.SafeFileHandle.DangerousGetHandle(), &a)
                && PInvoke.GetFileInformationByHandle((HANDLE)other.SafeFileHandle.DangerousGetHandle(), &b)
                && a.dwVolumeSerialNumber == b.dwVolumeSerialNumber && a.nFileIndexHigh == b.nFileIndexHigh && a.nFileIndexLow == b.nFileIndexLow;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

/// <summary>The files of a new version, checked and waiting in a folder of their own in the program's folder.</summary>
internal sealed record PreparedUpdate(string Version, string Folder, List<PreparedFile> Files)
{
    /// <summary>Lets go of the files and removes the staging folder with what is still in it.</summary>
    public void Discard()
    {
        foreach (var file in Files) file.Hold.Dispose();
        ProgramSwap.TryDeleteFolder(Folder);
    }
}

/// <summary>
/// Puts the files of a new version in place of the program's, and back (spec 06 §6.7).
///
/// A running program and its libraries cannot be overwritten on Windows, but they can be renamed:
/// each file the update replaces is moved into <c>ScreenShotX.previous</c> before the new one takes
/// its place. Until the new version is accepted the folder carries a mark: every file in it is then
/// the only copy and belongs back where it was, whatever happened to the process that moved it.
/// </summary>
internal sealed class ProgramSwap(PreparedUpdate update)
{
    /// <summary>What the names of all folders with files on their way begin with; anything in them can go.</summary>
    public const string StagingPrefix = "ScreenShotX.update-";

    // No file of a package can have this name: they all begin with a letter or a digit.
    private const string UnfinishedMark = ".unfinished";

    private readonly string _folder = Path.GetDirectoryName(update.Folder)!;
    // The new files that replaced nothing, and the folders made on the way: undoing takes both out again.
    private readonly List<PreparedFile> _added = [];
    private readonly List<string> _made = [];

    public string Program => Path.Combine(_folder, UpdatePackage.ProgramName);

    /// <summary>Where the files a new version replaces are kept while it is tried.</summary>
    public static string PreviousFolder(string folder) => Path.Combine(folder, "ScreenShotX.previous");

    private static string Mark(string folder) => Path.Combine(PreviousFolder(folder), UnfinishedMark);

    /// <summary>Puts every file in place. When one cannot be, all are taken out again.</summary>
    public UpdateProblem PutInPlace()
    {
        if (!Settle(_folder)) return File.Exists(Mark(_folder)) ? UpdateProblem.NotRestored : UpdateProblem.NotReplaced;
        try
        {
            MakeFolder(PreviousFolder(_folder));
            SafeFile.WriteText(Mark(_folder), "");
            // The program last: when it is in place, so is everything it needs.
            foreach (var file in update.Files.OrderBy(f => f.Path == UpdatePackage.ProgramName))
            {
                string target = Path.Combine(_folder, file.Path);
                if (File.Exists(target))
                {
                    string previous = Path.Combine(PreviousFolder(_folder), file.Path);
                    MakeFolder(Path.GetDirectoryName(previous)!);
                    File.Move(target, previous);
                }
                else
                {
                    MakeFolder(Path.GetDirectoryName(target)!);
                    _added.Add(file);
                }
                File.Move(file.Staged, target);
                // What now carries the name must be the file that was checked, and no other.
                if (!file.IsAt(target)) throw new IOException("the file put in place is not the one that was checked");
            }
            return UpdateProblem.None;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn($"Update: the new files could not be put in place: {ex.GetType().Name}");
            return Undo() ? UpdateProblem.NotReplaced : UpdateProblem.NotRestored;
        }
    }

    /// <summary>The new version runs: from here on the files of the one before can go.</summary>
    public void Accept()
    {
        if (!Retry(() => File.Delete(Mark(_folder)))) Log.Warn("Update: the previous files are still marked as needed");
    }

    /// <summary>Takes the new files out and puts the previous ones back. False when one is still in <c>ScreenShotX.previous</c>.</summary>
    public bool Undo()
    {
        foreach (var file in _added)
        {
            string target = Path.Combine(_folder, file.Path);
            if (file.IsAt(target)) Retry(() => File.Move(target, file.Staged));
        }
        foreach (var file in update.Files) file.Hold.Dispose();
        bool back = PutBack(_folder);
        // They are empty now, the deepest first.
        foreach (string folder in _made.OrderByDescending(f => f.Length))
        {
            try { Directory.Delete(folder); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Not empty after all, or busy: left behind. */ }
        }
        return back;
    }

    /// <summary>
    /// Finishes what an earlier update left in <c>ScreenShotX.previous</c>: files that belong back in
    /// their places go there, those an accepted version replaced are deleted. False when that is not possible.
    /// </summary>
    private static bool Settle(string folder)
    {
        string previous = PreviousFolder(folder);
        if (!Directory.Exists(previous)) return true;
        return File.Exists(Mark(folder)) ? PutBack(folder) : Retry(() => Directory.Delete(previous, recursive: true));
    }

    /// <summary>For the start of the program, when no update can be under way: settles the last one and removes staging folders.</summary>
    public static void CleanUp(string folder)
    {
        if (!Settle(folder)) Log.Warn("Update: files of the previous version are still in ScreenShotX.previous");
        try
        {
            foreach (string staging in Directory.GetDirectories(folder, StagingPrefix + "*")) TryDeleteFolder(staging);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be listed has nothing of ours in it.
        }
    }

    private static bool PutBack(string folder)
    {
        string previous = PreviousFolder(folder), aside = Path.Combine(folder, StagingPrefix + "undone");
        string[] files = [];
        if (!Retry(() => files = Directory.GetFiles(previous, "*", SearchOption.AllDirectories))) return false;
        bool all = true;
        // The program first: with it in place the app can at least be started, and finish this.
        foreach (string file in files.OrderBy(f => f != Path.Combine(previous, UpdatePackage.ProgramName)))
        {
            string name = Path.GetRelativePath(previous, file), target = Path.Combine(folder, name), spare = Path.Combine(aside, name);
            if (name == UnfinishedMark) continue;
            if (Retry(() =>
            {
                // The new version's file: it may be running or held, but it can be moved out of the way.
                if (File.Exists(target))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(spare)!);
                    File.Move(target, spare, overwrite: true);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Move(file, target);
            })) continue;
            Log.Warn("Update: a previous file could not be put back: " + name);
            all = false;
        }
        if (Directory.Exists(aside)) Retry(() => Directory.Delete(aside, recursive: true));
        if (all) TryDeleteFolder(previous);
        return all;
    }

    /// <summary>Creates a folder and notes each one that did not exist before.</summary>
    private void MakeFolder(string folder)
    {
        for (string? at = folder; at is not null && !Directory.Exists(at); at = Path.GetDirectoryName(at)) _made.Add(at);
        Directory.CreateDirectory(folder);
    }

    /// <summary>A file that was running a moment ago, or that a virus scanner is reading, is busy for a moment.</summary>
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

    public static void TryDeleteFolder(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind; it is removed the next time the app starts.
        }
    }
}
