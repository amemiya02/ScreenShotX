namespace ScreenShotX.App.Pin;

/// <summary>
/// Pins on disk, so they come back after a restart (spec 03 §3.7): a manifest plus one PNG per
/// pin, in the shared format of spec 03 §3.10. These files hold what was on the user's screen;
/// they never leave the machine and destroying a pin deletes its file (spec 06 §6.5).
/// </summary>
internal static class PinStore
{
    private const string ManifestName = "manifest.json";

    private static readonly object Gate = new();
    private static Task _queue = Task.CompletedTask;
    // Records that are not shown but must not be lost: their image could not be loaded (spec 03
    // §3.10: such an entry stays and no file is deleted), or they belong to a group other than
    // the current one, which Windows does not show yet.
    private static readonly List<PinRecord> Kept = new();
    private static string _currentGroup = PinManifest.DefaultGroup;
    private static List<string> _groups = [PinManifest.DefaultGroup];

    /// <summary>Where pins are kept. Null turns persistence off.</summary>
    public static string? Directory { get; set; }

    /// <summary>Writes a pin's image, off the UI thread and in order.</summary>
    public static void SaveImage(PinWindow pin)
    {
        if (Directory is not { } directory) return;
        string path = Path.Combine(directory, pin.ImageFile);
        byte[] pixels = pin.Pixels;
        var (width, height) = pin.ImagePixels;
        Enqueue(() =>
        {
            System.IO.Directory.CreateDirectory(directory);
            string temporary = path + ".tmp";
            PngWriter.Write(temporary, pixels, width, height);
            File.Move(temporary, path, overwrite: true);
        });
    }

    public static void DeleteImage(string imageFile)
    {
        if (Directory is not { } directory) return;
        string path = Path.Combine(directory, imageFile);
        Enqueue(() => File.Delete(path));
    }

    /// <summary>Writes the list of pins as it is now, atomically. Closed pins are not listed: they do not survive an exit.</summary>
    public static void SaveManifest()
    {
        if (Directory is not { } directory) return;
        var manifest = new PinManifest { CurrentGroup = _currentGroup, Groups = [.. _groups], AllHidden = PinWindow.AllHidden };
        manifest.Pins.AddRange(Kept);
        manifest.Pins.AddRange(PinWindow.All.Select(p => p.ToRecord()));
        string json = manifest.ToJson();
        Enqueue(() =>
        {
            System.IO.Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, ManifestName), temporary = path + ".tmp";
            File.WriteAllText(temporary, json);
            File.Move(temporary, path, overwrite: true);
        });
    }

    /// <summary>Recreates the pins of the last run. Returns how many came back.</summary>
    public static int Restore()
    {
        Kept.Clear();
        _currentGroup = PinManifest.DefaultGroup;
        _groups = [PinManifest.DefaultGroup];
        if (Directory is not { } directory) return 0;
        string path = Path.Combine(directory, ManifestName);
        if (!File.Exists(path)) return 0;

        PinManifest manifest;
        try
        {
            manifest = PinManifest.FromJson(File.ReadAllText(path));
        }
        catch (Exception ex)
        {
            // Kept aside, never overwritten; the images are left alone (spec 03 §3.10).
            Log.Error("The pin manifest could not be read", ex);
            SetAside(path, copy: false);
            return 0;
        }
        // Entries that could not be read disappear with the next write; a copy of the file keeps them.
        if (manifest.Skipped > 0)
        {
            Log.Warn($"{manifest.Skipped} entries of the pin manifest could not be read and were skipped");
            SetAside(path, copy: true);
        }

        _currentGroup = manifest.CurrentGroup;
        _groups = manifest.Groups;
        var monitors = Monitors.Enumerate();
        PinWindow.RestoreAllHidden(manifest.AllHidden);
        int restored = 0, missing = 0;
        foreach (var record in manifest.Pins)
        {
            if (record.Group != _currentGroup)
            {
                Kept.Add(record);
                continue;
            }
            if (ImageCodec.Load(Path.Combine(directory, record.ImageFile), out int w, out int h) is not { } pixels)
            {
                Kept.Add(record);
                missing++;
                continue;
            }
            var pin = PinWindow.Restore(record, pixels, w, h, monitors);
            // The orientation is now in the pixels; the file must match the record written next.
            if (record.IsOriented) SaveImage(pin);
            restored++;
        }
        if (missing > 0) Log.Warn($"{missing} pins could not be restored; their entries and files were kept");
        if (Kept.Count > missing) Log.Info($"{Kept.Count - missing} pins of other groups are kept but not shown");
        // Moved, turned or rescaled pins are written back in the form this build writes.
        SaveManifest();
        return restored;
    }

    // Renames (or copies) an unreadable manifest so that the next write does not replace it.
    private static void SetAside(string path, bool copy)
    {
        string aside = FileNameTemplate.Unique(
            Path.Combine(Path.GetDirectoryName(path)!, $"manifest.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json"), File.Exists);
        try
        {
            if (copy) File.Copy(path, aside);
            else File.Move(path, aside);
            Log.Warn("The pin manifest as it was is kept beside it as " + Path.GetFileName(aside));
        }
        catch (Exception ex)
        {
            // If it cannot even be kept aside, stop writing here rather than overwrite it.
            Log.Error("The pin manifest could not be kept aside; pins are not saved this time", ex);
            Directory = null;
        }
    }

    /// <summary>Waits for pending writes; called before the app exits.</summary>
    public static void Flush()
    {
        Task pending;
        lock (Gate) pending = _queue;
        try
        {
            pending.Wait(TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // Already logged by the task itself.
        }
    }

    /// <summary>Runs disk work off the UI thread, one piece after another. The capture record uses it too.</summary>
    public static void Enqueue(Action work)
    {
        lock (Gate)
        {
            _queue = _queue.ContinueWith(_ =>
            {
                try
                {
                    work();
                }
                catch (Exception ex)
                {
                    Log.Error("Writing to disk failed", ex);
                }
            }, TaskScheduler.Default);
        }
    }
}
