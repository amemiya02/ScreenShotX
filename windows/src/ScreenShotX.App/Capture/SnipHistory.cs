using System.Globalization;

namespace ScreenShotX.App.Capture;

/// <summary>
/// The record of successful captures (spec 01 §1.8): for each one the whole frozen screen as a
/// PNG and, beside it, a small text file with the area the picture covers and the selection,
/// and, when the capture was annotated, its annotations as JSON (spec 02 §2.8).
/// The text file is written last, so a record without one is incomplete and gets cleaned up.
/// These files show what was on the user's screen and never leave the machine.
/// </summary>
internal static class SnipHistory
{
    /// <summary>How many records are kept: the <c>maxHistoryRecords</c> setting. 0 turns the record off.</summary>
    public static int Capacity => AppSettings.Current.MaxHistoryRecords;

    public sealed class Entry(int number, RectI bounds, RectI selection)
    {
        public int Number => number;
        public RectI Bounds => bounds;
        public RectI Selection => selection;
        /// <summary>What is still on its way to the disk; null once it is there.</summary>
        public Content? Unwritten { get; set; }
    }

    public sealed record Content(byte[] Pixels, string? Annotations);

    private static string? _directory;
    // Oldest first. Locked while it is used: a record that could not be written is taken out by the thread that writes.
    private static List<Entry>? _entries;

    /// <summary>Where the record is kept. Null turns it off.</summary>
    public static string? Directory
    {
        get => _directory;
        set
        {
            _directory = value;
            _entries = null;
        }
    }

    private static List<Entry> Entries => _entries ??= Scan();

    public static int Count
    {
        get
        {
            var entries = Entries;
            lock (entries) return entries.Count;
        }
    }

    /// <summary>The record just older or just newer than another one; for null, the screen as it is now, the newest. Null when there is none.</summary>
    public static Entry? Next(Entry? from, bool older)
    {
        var entries = Entries;
        lock (entries)
            return older ? entries.FindLast(e => from is null || e.Number < from.Number)
                : from is null ? null : entries.Find(e => e.Number > from.Number);
    }

    /// <summary>Adds a successful capture. The files are written in the background; until then the record is read from memory.</summary>
    /// <param name="annotations">The annotations in the shared format, measured from the selection's corner; null if there are none.</param>
    public static void Record(Frame frame, RectI selection, string? annotations = null)
    {
        if (_directory is not { } directory) return;
        int capacity = Math.Max(0, Capacity);
        if (capacity == 0)
        {
            // Turned off: what was recorded before goes as well.
            Clear();
            return;
        }
        try
        {
            var content = new Content(frame.CopyOpaque(frame.Bounds), annotations);
            var entries = Entries;
            Entry entry;
            List<Entry> dropped;
            lock (entries)
            {
                entry = new Entry(entries.Count > 0 ? entries[^1].Number + 1 : 1, frame.Bounds, selection) { Unwritten = content };
                entries.Add(entry);
                dropped = entries.GetRange(0, Math.Max(0, entries.Count - capacity));
                entries.RemoveRange(0, dropped.Count);
            }
            DiskQueue.Enqueue(() =>
            {
                foreach (var old in dropped) Delete(directory, old.Number);
                try
                {
                    ImageCodec.Save(ImagePath(directory, entry.Number), content.Pixels, entry.Bounds.Width, entry.Bounds.Height);
                    if (annotations is not null) SafeFile.WriteText(AnnotationsPath(directory, entry.Number), annotations);
                    SafeFile.WriteText(InfoPath(directory, entry.Number), $"{RegionHistory.Line(entry.Bounds)}\n{RegionHistory.Line(selection)}\n");
                    entry.Unwritten = null;
                }
                catch (Exception ex)
                {
                    Log.Error("A capture record could not be written", ex);
                    lock (entries) entries.Remove(entry);
                    Delete(directory, entry.Number);
                }
            });
        }
        catch (Exception ex)
        {
            // The capture itself has succeeded.
            Log.Error("The capture could not be recorded", ex);
        }
    }

    /// <summary>Deletes every record, after the writes already queued.</summary>
    public static void Clear()
    {
        if (_directory is not { } directory) return;
        var entries = Entries;
        lock (entries) entries.Clear();
        DiskQueue.Enqueue(() =>
        {
            if (!System.IO.Directory.Exists(directory)) return;
            foreach (string file in System.IO.Directory.GetFiles(directory).Where(IsOurs)) File.Delete(file);
        });
    }

    /// <summary>Every file of ours: a number, then .png, .txt or .json; and what a crash left of one.</summary>
    private static bool IsOurs(string file) =>
        SafeFile.IsLeftOver(Path.GetFileName(file)) ||
        (Path.GetFileNameWithoutExtension(file) is { Length: > 0 } name && name.All(char.IsAsciiDigit) && Path.GetExtension(file).ToLowerInvariant() is ".png" or ".txt" or ".json");

    /// <summary>The recorded screen as BGRA pixels, or null if its file is missing, unreadable or of the wrong size.</summary>
    public static byte[]? Load(Entry entry)
    {
        if (entry.Unwritten is { } content) return content.Pixels;
        if (_directory is not { } directory) return null;
        try
        {
            var pixels = ImageCodec.Load(ImagePath(directory, entry.Number), out int width, out int height);
            return pixels is not null && width == entry.Bounds.Width && height == entry.Bounds.Height ? pixels : null;
        }
        catch (OutOfMemoryException ex)
        {
            Log.Error("There is no memory for an earlier capture", ex);
            return null;
        }
    }

    /// <summary>The annotations stored with a record, as text in the shared format; null if it has none.</summary>
    public static string? LoadAnnotations(Entry entry)
    {
        if (entry.Unwritten is { } content) return content.Annotations;
        if (_directory is not { } directory) return null;
        try
        {
            string path = AnnotationsPath(directory, entry.Number);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (Exception ex)
        {
            Log.Error("The annotations of a capture record could not be read", ex);
            return null;
        }
    }

    private static string AnnotationsPath(string directory, int number) => Path.Combine(directory, $"{number:000000}.json");

    private static string ImagePath(string directory, int number) => Path.Combine(directory, $"{number:000000}.png");

    private static string InfoPath(string directory, int number) => Path.Combine(directory, $"{number:000000}.txt");

    private static void Delete(string directory, int number)
    {
        try
        {
            File.Delete(InfoPath(directory, number));
            File.Delete(AnnotationsPath(directory, number));
            File.Delete(ImagePath(directory, number));
        }
        catch (Exception ex)
        {
            // Without its text file it is no record any more; the next start tidies up the rest.
            Log.Error("A capture record could not be deleted", ex);
        }
    }

    /// <summary>Reads the folder and removes what does not belong to a complete record.</summary>
    private static List<Entry> Scan()
    {
        var entries = new List<Entry>();
        if (_directory is not { } directory || !System.IO.Directory.Exists(directory)) return entries;
        try
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string info in System.IO.Directory.GetFiles(directory, "*.txt"))
            {
                if (!int.TryParse(Path.GetFileNameWithoutExtension(info), NumberStyles.None, CultureInfo.InvariantCulture, out int number)) continue;
                string[] lines = File.ReadAllText(info).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (lines.Length < 2 || RegionHistory.Parse(lines[0]) is not { } bounds || RegionHistory.Parse(lines[1]) is not { } selection) continue;
                if (!File.Exists(ImagePath(directory, number))) continue;
                entries.Add(new Entry(number, bounds, selection));
                keep.Add(InfoPath(directory, number));
                keep.Add(ImagePath(directory, number));
                keep.Add(AnnotationsPath(directory, number));
            }
            entries.Sort((a, b) => a.Number.CompareTo(b.Number));
            foreach (string file in System.IO.Directory.GetFiles(directory))
                if (!keep.Contains(file) && IsOurs(file)) File.Delete(file);
        }
        catch (Exception ex)
        {
            Log.Error("The capture record could not be read", ex);
        }
        return entries;
    }
}
