namespace ScreenShotX.Core;

/// <summary>
/// Writing files so that what was there before is lost only once the new one is complete. A full
/// disk, a crash or a failing encoder leaves the earlier file as it was.
/// </summary>
public static class SafeFile
{
    /// <summary>Writes a file, replacing one of that name. The folder is made if it is missing.</summary>
    /// <param name="write">Writes the content to the path it is given, which is beside the target. Its exceptions are passed on.</param>
    public static void Write(string path, Action<string> write)
    {
        string folder = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(folder);
        // A short name of its own: the target's may leave no room for more, and two writers must not share one.
        string temporary = Path.Combine(folder, $"~ssx{Guid.NewGuid().ToString("N")[..12]}.tmp");
        try
        {
            write(temporary);
            // On the disk before the name points to it; else a power failure may leave an empty file.
            using (var file = new FileStream(temporary, FileMode.Open, FileAccess.Write)) file.Flush(flushToDisk: true);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            TryDelete(temporary);
            throw;
        }
    }

#pragma warning disable RS0030 // the two are fine for a file that nobody knows of yet
    public static void WriteText(string path, string text) => Write(path, file => File.WriteAllText(file, text));

    public static void WriteBytes(string path, byte[] content) => Write(path, file => File.WriteAllBytes(file, content));
#pragma warning restore RS0030

    /// <summary>
    /// Writes a file under a name that is not taken: "name (2)", "name (3)" … when it is. The name
    /// is taken for good before anything is written, so two at the same moment get two files.
    /// </summary>
    /// <returns>The path written.</returns>
    public static string WriteNew(string path, Action<string> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string own = FileNameTemplate.Unique(path, taken => !TryTake(taken));
        try
        {
            Write(own, write);
            return own;
        }
        catch
        {
            TryDelete(own);
            throw;
        }
    }

    /// <summary>Whether a file is one of these that a crash left unfinished. In a folder of ours it can be deleted.</summary>
    public static bool IsLeftOver(string fileName) => fileName.StartsWith("~ssx", StringComparison.Ordinal) && fileName.EndsWith(".tmp", StringComparison.Ordinal);

    private static bool TryTake(string path)
    {
        try
        {
            new FileStream(path, FileMode.CreateNew, FileAccess.Write).Dispose();
            return true;
        }
        catch (Exception) when (File.Exists(path) || Directory.Exists(path))
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left behind; the failure that led here is what matters.
        }
    }
}
