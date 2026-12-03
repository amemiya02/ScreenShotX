using System.Globalization;
using ScreenShotX.App.Pin;

namespace ScreenShotX.App.Capture;

/// <summary>
/// The record of successful captures (spec 01 §1.8): for each one the whole frozen screen as a
/// PNG and, beside it, a small text file with the area the picture covers and the selection.
/// The text file is written last, so a record without one is incomplete and gets cleaned up.
/// These files show what was on the user's screen and never leave the machine.
/// </summary>
internal static class SnipHistory
{
    /// <summary>How many records are kept: the <c>maxHistoryRecords</c> setting. 0 turns the record off.</summary>
    public static int Capacity => AppSettings.Current.MaxHistoryRecords;

    public sealed record Entry(int Number, RectI Bounds, RectI Selection);

    private static string? _directory;
    // Oldest first.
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

    public static int Count => Entries.Count;

    /// <summary>Entry 0 is the newest.</summary>
    public static Entry? At(int indexFromNewest) =>
        indexFromNewest >= 0 && indexFromNewest < Entries.Count ? Entries[Entries.Count - 1 - indexFromNewest] : null;

    /// <summary>Adds a successful capture. The files are written in the background.</summary>
    public static void Record(Frame frame, RectI selection)
    {
        if (_directory is not { } directory) return;
        var entries = Entries;
        int capacity = Math.Max(0, Capacity);
        if (capacity == 0)
        {
            // Turned off: what was recorded before goes as well.
            Clear();
            return;
        }
        var entry = new Entry(entries.Count > 0 ? entries[^1].Number + 1 : 1, frame.Bounds, selection);
        entries.Add(entry);
        var dropped = entries.Count > capacity ? entries.GetRange(0, entries.Count - capacity) : [];
        entries.RemoveRange(0, dropped.Count);

        byte[] pixels = frame.CopyOpaque(frame.Bounds);
        PinStore.Enqueue(() =>
        {
            System.IO.Directory.CreateDirectory(directory);
            string image = ImagePath(directory, entry.Number), temporary = image + ".tmp";
            PngWriter.Write(temporary, pixels, entry.Bounds.Width, entry.Bounds.Height);
            File.Move(temporary, image, overwrite: true);
            File.WriteAllText(InfoPath(directory, entry.Number), Describe(entry));
            foreach (var old in dropped) Delete(directory, old.Number);
        });
    }

    /// <summary>Deletes every record, after the writes already queued.</summary>
    public static void Clear()
    {
        if (_directory is not { } directory) return;
        Entries.Clear();
        PinStore.Enqueue(() =>
        {
            if (!System.IO.Directory.Exists(directory)) return;
            // Every file of ours, also incomplete ones: a number, then .png, .txt or a .tmp of either.
            foreach (string file in System.IO.Directory.GetFiles(directory))
            {
                string name = Path.GetFileName(file);
                int digits = name.TakeWhile(char.IsAsciiDigit).Count();
                if (digits > 0 && Path.GetExtension(file).ToLowerInvariant() is ".png" or ".txt" or ".tmp") File.Delete(file);
            }
        });
    }

    /// <summary>The recorded screen as BGRA pixels, or null if its file is missing, unreadable or of the wrong size.</summary>
    public static byte[]? Load(Entry entry)
    {
        if (_directory is not { } directory) return null;
        var pixels = ImageCodec.Load(ImagePath(directory, entry.Number), out int width, out int height);
        return pixels is not null && width == entry.Bounds.Width && height == entry.Bounds.Height ? pixels : null;
    }

    private static string ImagePath(string directory, int number) => Path.Combine(directory, $"{number:000000}.png");

    private static string InfoPath(string directory, int number) => Path.Combine(directory, $"{number:000000}.txt");

    private static void Delete(string directory, int number)
    {
        File.Delete(InfoPath(directory, number));
        File.Delete(ImagePath(directory, number));
    }

    // "x,y,width,height" of the picture, then the same for the selection.
    private static string Describe(Entry e) => string.Create(CultureInfo.InvariantCulture,
        $"{e.Bounds.X},{e.Bounds.Y},{e.Bounds.Width},{e.Bounds.Height}\n{e.Selection.X},{e.Selection.Y},{e.Selection.Width},{e.Selection.Height}\n");

    private static RectI? ParseRect(string line)
    {
        string[] parts = line.Split(',');
        int[] v = new int[4];
        if (parts.Length != 4) return null;
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i])) return null;
        return v[2] > 0 && v[3] > 0 ? new RectI(v[0], v[1], v[2], v[3]) : null;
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
                if (lines.Length < 2 || ParseRect(lines[0]) is not { } bounds || ParseRect(lines[1]) is not { } selection) continue;
                if (!File.Exists(ImagePath(directory, number))) continue;
                entries.Add(new Entry(number, bounds, selection));
                keep.Add(InfoPath(directory, number));
                keep.Add(ImagePath(directory, number));
            }
            entries.Sort((a, b) => a.Number.CompareTo(b.Number));
            foreach (string file in System.IO.Directory.GetFiles(directory))
            {
                // Only ever touch files that look like ours.
                string extension = Path.GetExtension(file).ToLowerInvariant();
                if (!keep.Contains(file) && extension is ".png" or ".txt" or ".tmp") File.Delete(file);
            }
        }
        catch (Exception ex)
        {
            Log.Error("The capture record could not be read", ex);
        }
        return entries;
    }
}
