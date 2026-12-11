using System.Globalization;
using System.Text;
using Windows.Win32.Storage.FileSystem;

namespace ScreenShotX.App;

/// <summary>
/// Append-only text log. Never records clipboard contents or file contents (spec 06 §6.5).
/// Uses a Win32 handle opened with <c>FILE_APPEND_DATA | SYNCHRONIZE</c> only (no <c>FILE_WRITE_DATA</c>),
/// so the kernel appends each line atomically across processes and handles without losing bytes.
/// </summary>
internal static unsafe class Log
{
    private const long RotateBytes = 2 * 1024 * 1024;
    private const uint FileAppendData = 0x0004, Synchronize = 0x00100000;
    private static readonly object Gate = new();
    private static HANDLE _handle;

    public static string? FilePath { get; private set; }

    public static void Init(string directory)
    {
        lock (Gate)
        {
            Close();
            try
            {
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, "screenshotx.log");
                if (File.Exists(path) && new FileInfo(path).Length > RotateBytes)
                {
                    try { File.Move(path, path + ".1", overwrite: true); }
                    catch (IOException) { /* Another process may be rotating; keep appending safely. */ }
                }

                fixed (char* name = path)
                {
                    var handle = PInvoke.CreateFile(
                        name,
                        FileAppendData | Synchronize,
                        FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE,
                        null,
                        FILE_CREATION_DISPOSITION.OPEN_ALWAYS,
                        FILE_FLAGS_AND_ATTRIBUTES.FILE_ATTRIBUTE_NORMAL,
                        default);
                    if (handle.IsNull || (nint)handle.Value == -1) return;
                    _handle = handle;
                    FilePath = path;
                }
            }
            catch (Exception)
            {
                // If the log directory isn't writable the app runs as usual, just without a log.
                Close();
            }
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
            if (_handle.IsNull) return;
            try
            {
                string line = string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}\r\n");
                byte[] bytes = Encoding.UTF8.GetBytes(line);
                fixed (byte* p = bytes)
                {
                    uint written = 0;
                    PInvoke.WriteFile(_handle, p, (uint)bytes.Length, &written, null);
                }
            }
            catch (Exception)
            {
                // A failed log write must not affect the main flow.
            }
        }
    }

    private static void Close()
    {
        if (!_handle.IsNull)
        {
            PInvoke.CloseHandle(_handle);
            _handle = default;
        }
    }
}
