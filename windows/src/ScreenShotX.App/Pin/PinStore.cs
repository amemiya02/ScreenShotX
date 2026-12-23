using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Keeps the pins on disk, so they come back after a restart (spec 03 §3.7): watches for changes
/// and hands the state to the <see cref="PinFolder"/>, and makes the windows again at the start.
/// Used on the UI thread.
/// </summary>
internal static unsafe class PinStore
{
    // Changes that follow each other closely are written once, shortly after the last of them.
    private const uint RestMilliseconds = 400;
    private const long LongestMilliseconds = 3000;
    private const uint RestoreMilliseconds = 10, LockedMilliseconds = 1000;
    private const int DecodedAhead = 4, TriesUntilTold = 5;

    private static PinFolder? _folder;
    private static nuint _saveTimer, _restoreTimer;
    private static long? _changedAt;
    private static IEnumerator<uint>? _restoring;
    private static Action? _restored;
    private static bool _inStep, _closed;

    /// <summary>
    /// The groups and which of them is current (spec 03 §3.5). Its list of pins holds only the
    /// records that have no window: not restored yet, or their image could not be loaded (spec 03
    /// §3.10: such an entry stays and no file is deleted). Here a renamed group takes them along.
    /// </summary>
    public static PinManifest State { get; private set; } = new();

    /// <summary>Where the pins are kept. Null turns persistence off.</summary>
    public static string? Directory
    {
        get => _folder?.Location;
        set => _folder = value is null ? null : new PinFolder(value, Tell);
    }

    /// <summary>True until every pin of the last run is back, or found to be unreadable.</summary>
    public static bool IsRestoring => _restoring is not null;

    // ---- Saving ----

    /// <summary>Something about the pins has changed. It is written in a moment.</summary>
    public static void Save()
    {
        if (_folder is null || _closed) return;
        long now = Environment.TickCount64;
        _changedAt ??= now;
        if (now - _changedAt < LongestMilliseconds) _saveTimer = PInvoke.SetTimer(default, _saveTimer, RestMilliseconds, &OnSaveTimer);
    }

    /// <summary>Writes what has changed and waits for it, and for the capture record.</summary>
    public static void Flush()
    {
        SaveNow();
        if (_folder is { } folder) folder.Flush();
        else DiskQueue.Flush();
    }

    /// <summary>The app is exiting: the pins are written as they are now, and nothing after this is.</summary>
    public static void Close()
    {
        Save();
        Flush();
        PInvoke.KillTimer(default, _restoreTimer);
        _restoring = null;
        _closed = true;
    }

    private static void SaveNow()
    {
        PInvoke.KillTimer(default, _saveTimer);
        _saveTimer = 0;
        if (_changedAt is null || _folder is not { } folder) return;
        _changedAt = null;

        var pins = PinWindow.Everything;
        int restored = PinWindow.RestoredInPlace;
        var files = new Dictionary<string, Action<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, write) in pins.SelectMany(p => p.Files)) files[name] = write;
        // Closed pins are not listed: they do not survive an exit (spec 03 §3.4).
        var manifest = new PinManifest
        {
            CurrentGroup = State.CurrentGroup,
            Groups = [.. State.Groups],
            AllHidden = PinWindow.AllHidden,
            // One that has its window and is just about to leave the list is not there twice.
            Pins = [.. pins.Take(restored).Select(p => p.ToRecord()), .. State.Pins.ExceptBy(pins.Select(p => p.Id), p => p.Id), .. pins.Skip(restored).Select(p => p.ToRecord())],
        };
        folder.Save(manifest, files);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnSaveTimer(HWND window, uint message, nuint id, uint time) => Guarded(SaveNow);

    // ---- Restoring ----

    /// <summary>
    /// Brings back the pins of the last run. The groups are there when this returns; the pictures
    /// are decoded on other threads and the windows appear between the program's other messages,
    /// each in its place in the order, so a program with many pins is ready at once.
    /// </summary>
    /// <param name="restored">Called when all of that is done.</param>
    public static void Restore(Action? restored = null)
    {
        State = new PinManifest();
        _closed = false;
        _restored = restored;
        _restoring = _folder is { } folder ? Restoring(folder).GetEnumerator() : null;
        Guarded(Step);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnRestoreTimer(HWND window, uint message, nuint id, uint time) => Guarded(Step);

    // Goes on with the restoring for a moment, up to where it has to wait.
    private static void Step()
    {
        PInvoke.KillTimer(default, _restoreTimer);
        _restoreTimer = 0;
        // Asking the system about a desktop lets messages in, this timer's among them.
        if (_inStep) return;
        _inStep = true;
        try
        {
            long start = Environment.TickCount64;
            while (_restoring is { } restoring)
            {
                if (!restoring.MoveNext())
                {
                    _restoring = null;
                    _restored?.Invoke();
                }
                else if (restoring.Current > 0 || Environment.TickCount64 - start > 30)
                {
                    _restoreTimer = PInvoke.SetTimer(default, 0, Math.Max(restoring.Current, RestoreMilliseconds), &OnRestoreTimer);
                    return;
                }
            }
        }
        catch
        {
            // The pins without a window stay in the list and on the disk.
            _restoring = null;
            throw;
        }
        finally
        {
            _inStep = false;
        }
    }

    // Each value is how long to wait before going on, in milliseconds.
    private static IEnumerable<uint> Restoring(PinFolder folder)
    {
        PinManifest? found;
        for (int tries = 1; (found = folder.Read()) is null; tries++)
        {
            if (tries == TriesUntilTold) Tell(PinTrouble.Locked);
            yield return LockedMilliseconds;
        }
        // After a wait there may be pins already; they and their group stay as they are.
        var made = PinWindow.Everything;
        if (made.Count > 0)
        {
            found.CurrentGroup = State.CurrentGroup;
            found.Groups = [.. found.Groups.Union(made.Select(p => p.Group))];
        }
        else PinWindow.RestoreAllHidden(found.AllHidden);
        // Every group a pin names exists, and so does the current one.
        found.RepairGroups();
        State = found;
        // What was made while the list could not be read joins it.
        Save();

        var loading = new Queue<(string Id, Task<PinContent?> Content)>();
        var waiting = new Queue<PinRecord>(found.Pins);
        var monitors = Monitors.Enumerate();
        int restored = 0, failed = 0;
        while (true)
        {
            while (loading.Count < DecodedAhead && waiting.TryDequeue(out var saved))
                loading.Enqueue((saved.Id, Task.Run(() => PinContent.Stored(folder.Location, saved))));
            if (!loading.TryDequeue(out var next)) break;
            while (!next.Content.IsCompleted) yield return RestoreMilliseconds;

            // Its group may have been renamed, or cleared, in the meantime.
            if (State.Pins.Find(p => p.Id == next.Id) is not { } record) continue;
            try
            {
                if (next.Content.Result is not { } content) throw new InvalidDataException("The image is missing or damaged");
                var pin = PinWindow.Restore(record, content, monitors);
                // Making a window may let messages in, and one of them may have cleared the group.
                if (State.Pins.RemoveAll(p => p.Id == next.Id) == 0) pin.Destroy();
                restored++;
            }
            catch (Exception ex)
            {
                // Its entry and files stay (spec 03 §3.10), and the others come back all the same.
                Log.Error("A pin could not be restored", ex);
                failed++;
            }
            yield return 0;
        }
        if (restored > 0 || failed > 0) Log.Info($"{restored} pins restored, {failed} could not be");
    }

    // ---- Both ----

    private static void Guarded(Action step)
    {
        // Exceptions must not cross into the system.
        try
        {
            step();
        }
        catch (Exception ex)
        {
            Log.Error("Saving or restoring pins failed", ex);
        }
    }

    private static void Tell(PinTrouble trouble)
    {
        var (title, text) = trouble switch
        {
            PinTrouble.NotSaved => (Strings.PinsNotSavedTitle, Strings.PinsNotSaved),
            PinTrouble.Damaged => (Strings.PinsDamagedTitle, Strings.PinsDamaged),
            PinTrouble.Late => (Strings.PinsLateTitle, Strings.PinsLate),
            _ => (Strings.PinsLockedTitle, Strings.PinsLocked),
        };
        string? folder = Directory;
        Feedback.Notifier?.Invoke(title, text, true, () => { if (folder is not null) Dialogs.Open(folder); });
    }
}
