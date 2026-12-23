namespace ScreenShotX.App.Pin;

/// <summary>What the user has to be told about the pins folder.</summary>
internal enum PinTrouble
{
    /// <summary>Pins cannot be written, although it was tried several times.</summary>
    NotSaved,

    /// <summary>The manifest, or an entry of it, could not be understood; a copy and the images were kept.</summary>
    Damaged,

    /// <summary>The manifest was not there at the start and is now; a copy and the images were kept.</summary>
    Late,

    /// <summary>The manifest is there and cannot be opened.</summary>
    Locked,
}

/// <summary>
/// The pins on disk (spec 03 §3.10): a manifest and the files it names. The folder is brought to
/// what the pins are like in an order that holds at every moment, also when the program is cut
/// off in the middle: first the files that are missing, then the manifest that names them, then
/// the files it no longer names are deleted. A file never changes: a changed picture gets a new
/// name. These files hold what was on the user's screen and never leave the machine (spec 06 §6.5).
/// </summary>
/// <param name="tell">Called when the user has to know of something, from any thread.</param>
internal sealed class PinFolder(string path, Action<PinTrouble>? tell = null)
{
    private const string ManifestName = "manifest.json", AsideName = "manifest.unreadable";
    private static readonly int[] RetryMilliseconds = [500, 1500, 3000];

    private readonly object _gate = new();
    // What the folder is to hold and does not yet: the list, and how each file is written.
    private (PinManifest Manifest, IReadOnlyDictionary<string, Action<string>> Files)? _wanted;

    // Used by the work on the disk queue only.
    private PinManifest? _manifest; // as it is in the folder; null until it was read
    private string? _json;
    private bool _keepAside; // the manifest there has to be kept aside before anything is written over it
    private readonly HashSet<string> _files = new(StringComparer.OrdinalIgnoreCase); // those of ours that are there
    private int _retries;
    private bool _retrying;

    public string Location => path;

    /// <summary>
    /// Reads the manifest. Null when it is there and cannot be opened just now: it is not damaged,
    /// and until a later call succeeds nothing is written over it.
    /// </summary>
    public PinManifest? Read()
    {
        PinManifest? manifest = null;
        DiskQueue.Enqueue(() => manifest = ReadNow()).Wait();
        return manifest;
    }

    /// <summary>Brings the folder to this state in the background. A state that was not written yet is skipped.</summary>
    /// <param name="files">How to write the files the manifest names, by name. One that is there already is left alone.</param>
    public void Save(PinManifest manifest, IReadOnlyDictionary<string, Action<string>> files)
    {
        lock (_gate) _wanted = (manifest, files);
        DiskQueue.Enqueue(() => Write(last: false));
    }

    /// <summary>Waits until everything is written, as far as it can be; called before the app exits.</summary>
    public void Flush()
    {
        DiskQueue.Enqueue(() =>
        {
            for (int i = 0; i < 3 && !Write(last: true); i++) Thread.Sleep(200);
        });
        DiskQueue.Flush();
    }

    private PinManifest? ReadNow()
    {
        string file = Path.Combine(path, ManifestName);
        string? text = null;
        try
        {
            text = File.ReadAllText(file);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            // The first run, or a new folder.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("The pin manifest cannot be opened now", ex);
            return null;
        }

        var manifest = new PinManifest();
        bool damaged = false;
        if (text is not null)
        {
            try
            {
                manifest = PinManifest.FromJson(text);
            }
            catch (Exception ex)
            {
                Log.Error("The pin manifest could not be read", ex);
                damaged = true;
            }
        }
        // What cannot be read disappears with the next write: a copy keeps it, and the images stay.
        _keepAside = damaged || manifest.Skipped > 0;
        if (manifest.Skipped > 0) Log.Warn($"{manifest.Skipped} entries of the pin manifest were skipped");

        // What was wanted before the pins in the folder were known does not have them.
        lock (_gate) _wanted = null;
        _files.Clear();
        _files.UnionWith(manifest.Pins.SelectMany(p => p.Files).Where(PinRecord.IsPinFile));
        // Only a list read without a flaw says which files belong to no pin. While an earlier one
        // is kept aside its images are, too.
        if (text is not null && !_keepAside && Directory.GetFiles(path, AsideName + "*").Length == 0)
            _files.UnionWith(Directory.EnumerateFiles(path).Select(f => Path.GetFileName(f)).Where(PinRecord.IsPinFile));
        // The caller goes on working with the list it gets.
        (_manifest, _json) = (manifest.Copy(), text);
        KeepAside();
        Sweep();
        return manifest;
    }

    // Until the copy is made nothing may be written.
    private bool KeepAside()
    {
        string file = Path.Combine(path, ManifestName);
        // One that was not there at the start and is now: the folder is on a drive that was away.
        bool late = _json is null && File.Exists(file);
        _keepAside |= late;
        if (!_keepAside) return true;
        try
        {
            string aside = FileNameTemplate.Unique(Path.Combine(path, $"{AsideName}-{DateTime.Now:yyyyMMdd-HHmmss}.json"), File.Exists);
            File.Copy(file, aside);
            Log.Warn("The pin manifest as it was is kept beside it as " + Path.GetFileName(aside));
            _keepAside = false;
            tell?.Invoke(late ? PinTrouble.Late : PinTrouble.Damaged);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The pin manifest could not be kept aside; until then nothing is written over it", ex);
            return false;
        }
    }

    /// <summary>Returns false when something is left that another try may be able to write.</summary>
    private bool Write(bool last)
    {
        (PinManifest Manifest, IReadOnlyDictionary<string, Action<string>> Files) wanted;
        lock (_gate)
        {
            if (_wanted is not { } newest || _manifest is null) return true;
            wanted = newest;
        }

        bool done = KeepAside() && WriteAll(wanted.Manifest, wanted.Files);
        if (done)
        {
            _retries = 0;
            lock (_gate)
                if (_wanted == wanted) _wanted = null;
        }
        else if (!last && !_retrying)
        {
            // Told once; from then on it is tried again with every change and at exit.
            if (_retries == RetryMilliseconds.Length) tell?.Invoke(PinTrouble.NotSaved);
            else if (_retries < RetryMilliseconds.Length)
            {
                _retrying = true;
                Task.Delay(RetryMilliseconds[_retries]).ContinueWith(_ => DiskQueue.Enqueue(() =>
                {
                    _retrying = false;
                    Write(last: false);
                }), TaskScheduler.Default);
            }
            _retries++;
        }
        return done;
    }

    private bool WriteAll(PinManifest wanted, IReadOnlyDictionary<string, Action<string>> files)
    {
        var unwritten = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string name in wanted.Pins.SelectMany(p => p.Files))
        {
            string file = Path.Combine(path, name);
            if (!files.TryGetValue(name, out var write) || File.Exists(file)) continue;
            try
            {
                write(file);
                _files.Add(name);
                DiskQueue.GotOn();
            }
            catch (Exception ex)
            {
                Log.Error("A file of a pin could not be written", ex);
                unwritten.Add(name);
            }
        }

        try
        {
            // One picture that cannot be written does not hold up the other pins.
            var manifest = unwritten.Count == 0 ? wanted : wanted.Without(unwritten, _manifest!);
            string json = manifest.ToJson();
            if (json != _json) SafeFile.WriteText(Path.Combine(path, ManifestName), json);
            (_manifest, _json) = (manifest, json);
            Sweep();
            return unwritten.Count == 0;
        }
        catch (Exception ex)
        {
            Log.Error("The pin manifest could not be written", ex);
            return false;
        }
    }

    // Deletes our files that the manifest in the folder does not name.
    private void Sweep()
    {
        var named = _manifest!.Pins.SelectMany(p => p.Files).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string name in _files.Except(named, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                File.Delete(Path.Combine(path, name));
                _files.Remove(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"A file of a pin that is gone could not be deleted yet: {ex.GetType().Name}");
            }
        }
    }
}
