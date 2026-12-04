using System.Text;

namespace ScreenShotX.App;

/// <summary>
/// Append-only text log. Never records clipboard contents or file contents (spec 06 §6.5).
/// </summary>
internal static class Log
{
    private const long RotateBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();
    private static StreamWriter? _writer;

    public static string? FilePath { get; private set; }

    public static void Init(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "screenshotx.log");
            if (File.Exists(path) && new FileInfo(path).Length > RotateBytes)
                File.Move(path, path + ".1", overwrite: true);

            _writer = new StreamWriter(new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite),
                new UTF8Encoding(false)) { AutoFlush = true };
            FilePath = path;
        }
        catch (Exception)
        {
            // If the log directory isn't writable the app runs as usual, just without a log.
            _writer = null;
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        lock (Gate)
        {
            try
            {
                if (_writer is null) return;
                // Another process can write to the same file (the elevated autostart helper, a
                // second launch handing over its command), and a stream opened for appending only
                // finds the end once, when it is opened. Without this, the next line here would
                // overwrite whatever the other one added in the meantime.
                _writer.BaseStream.Seek(0, SeekOrigin.End);
                _writer.WriteLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}");
            }
            catch (Exception)
            {
                // A failed log write must not affect the main flow.
            }
        }
    }
}
