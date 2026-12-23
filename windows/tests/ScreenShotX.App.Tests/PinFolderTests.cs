using System.Security.AccessControl;
using System.Security.Principal;
using ScreenShotX.App.Pin;
using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

/// <summary>The pins folder without any window: what is written, in which order, and what is never touched.</summary>
public sealed class PinFolderTests : IDisposable
{
    private readonly string _path = Directory.CreateTempSubdirectory("ssx-pins").FullName;
    private readonly List<PinTrouble> _told = [];
    private readonly PinFolder _folder;

    public PinFolderTests() => _folder = new PinFolder(_path, trouble => { lock (_told) _told.Add(trouble); });

    public void Dispose()
    {
        DiskQueue.Flush();
        Directory.Delete(_path, recursive: true);
    }

    private string In(string name) => Path.Combine(_path, name);

    private string[] Names => [.. Directory.GetFiles(_path).Select(f => Path.GetFileName(f)).Order()];

    private PinManifest OnDisk => PinManifest.FromJson(File.ReadAllText(In("manifest.json")));

    private static PinRecord Pin(string file, string? id = null) => new() { Id = id ?? file[..36], ImageFile = file, BaseWidth = 1, BaseHeight = 1 };

    private static PinManifest List(params PinRecord[] pins) => new() { Pins = [.. pins] };

    private static Dictionary<string, Action<string>> Writers(params string[] names) =>
        names.ToDictionary(n => n, n => (Action<string>)(path => SafeFile.WriteText(path, "picture " + n)));

    private void Write(PinManifest manifest) => SafeFile.WriteText(In("manifest.json"), manifest.ToJson());

    private static readonly string A = PinRecord.NewId(), B = PinRecord.NewId(), C = PinRecord.NewId();

    [Fact]
    public void A_folder_that_is_not_there_is_empty_and_made_when_there_is_a_pin()
    {
        Directory.Delete(_path);
        Assert.Empty(_folder.Read()!.Pins);
        Assert.False(Directory.Exists(_path));
        _folder.Save(List(Pin(A + ".png")), Writers(A + ".png"));
        _folder.Flush();
        Assert.Equal([A + ".png", "manifest.json"], Names);
        Assert.Empty(_told);
    }

    [Fact]
    public void A_changed_picture_is_written_before_the_manifest_and_the_old_one_deleted_after_it()
    {
        string old = A + ".png", changed = A + "-1.png";
        _folder.Read();
        _folder.Save(List(Pin(old)), Writers(old));
        _folder.Flush();

        // Cut off at this point, the folder still holds the pin as it was.
        bool sound = false;
        _folder.Save(List(Pin(changed)), new Dictionary<string, Action<string>>
        {
            [changed] = path =>
            {
                sound = OnDisk.Pins.Single().ImageFile == old && File.Exists(In(old));
                SafeFile.WriteText(path, "changed");
            },
        });
        _folder.Flush();
        Assert.True(sound);
        Assert.Equal(changed, OnDisk.Pins.Single().ImageFile);
        Assert.Equal([changed, "manifest.json"], Names);
    }

    [Fact]
    public void One_picture_that_cannot_be_written_holds_up_neither_the_others_nor_the_pin_as_it_was()
    {
        string old = A + ".png", changed = A + "-1.png", other = B + ".png";
        _folder.Read();
        _folder.Save(List(Pin(old)), Writers(old));
        _folder.Flush();

        var writers = Writers(changed, other);
        bool full = true;
        var write = writers[changed];
        writers[changed] = path =>
        {
            if (full) throw new IOException("The disk is full");
            write(path);
        };
        _folder.Save(List(Pin(changed), Pin(other)), writers);
        _folder.Flush();
        Assert.Equal([old, other], OnDisk.Pins.Select(p => p.ImageFile));
        Assert.True(File.Exists(In(old)) && File.Exists(In(other)));

        // It is tried again without another change.
        full = false;
        _folder.Flush();
        Assert.Equal([changed, other], OnDisk.Pins.Select(p => p.ImageFile));
        Assert.False(File.Exists(In(old)));
        Assert.Empty(_told);
    }

    [Fact]
    public void What_becomes_of_the_list_that_was_read_does_not_change_what_the_folder_knows()
    {
        string old = A + ".png", changed = A + "-1.png";
        Write(List(Pin(old)));
        SafeFile.WriteText(In(old), "picture");
        // The program empties the list as the pins get their windows.
        _folder.Read()!.Pins.Clear();
        _folder.Save(List(Pin(changed)), new Dictionary<string, Action<string>> { [changed] = _ => throw new IOException("The disk is full") });
        _folder.Flush();
        Assert.Equal(old, OnDisk.Pins.Single().ImageFile);
        Assert.True(File.Exists(In(old)));
    }

    [Fact]
    public void A_damaged_list_that_cannot_be_kept_aside_gives_its_sound_pins_and_is_not_written_over()
    {
        string damaged = List(Pin(A + ".png")).ToJson().Replace("\"pins\": [", "\"pins\": [ 5,", StringComparison.Ordinal);
        Assert.Equal(1, PinManifest.FromJson(damaged).Skipped);
        File.WriteAllText(In("manifest.json"), damaged);
        SafeFile.WriteText(In(A + ".png"), "picture");
        SafeFile.WriteText(In(C + ".png"), "the picture of the damaged entry");

        var folder = new DirectoryInfo(_path);
        var noNewFiles = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        var security = folder.GetAccessControl();
        security.AddAccessRule(noNewFiles);
        folder.SetAccessControl(security);
        try
        {
            Assert.Equal(A, _folder.Read()?.Pins.Single().Id);
            _folder.Save(List(Pin(B + ".png")), Writers(B + ".png"));
            _folder.Flush();
            Assert.Equal(damaged, File.ReadAllText(In("manifest.json")));
            Assert.True(File.Exists(In(C + ".png")));
        }
        finally
        {
            security.RemoveAccessRule(noNewFiles);
            folder.SetAccessControl(security);
        }

        // As soon as it can be kept aside, saving goes on.
        _folder.Flush();
        Assert.Equal(damaged, File.ReadAllText(Assert.Single(Directory.GetFiles(_path, "manifest.unreadable*"))));
        Assert.Equal(B, OnDisk.Pins.Single().Id);
        Assert.True(File.Exists(In(C + ".png")));
        Assert.Contains(PinTrouble.Damaged, _told);
    }

    [Fact]
    public void A_list_that_turns_up_after_the_start_is_kept_with_its_pictures()
    {
        // The settings are on a drive that was not there yet.
        Directory.Delete(_path);
        Assert.Empty(_folder.Read()!.Pins);
        Directory.CreateDirectory(_path);
        Write(List(Pin(A + ".png")));
        SafeFile.WriteText(In(A + ".png"), "picture");
        string before = File.ReadAllText(In("manifest.json"));

        _folder.Save(List(Pin(B + ".png")), Writers(B + ".png"));
        _folder.Flush();
        Assert.Equal(B, OnDisk.Pins.Single().Id);
        Assert.Equal(before, File.ReadAllText(Assert.Single(Directory.GetFiles(_path, "manifest.unreadable*"))));
        new PinFolder(_path).Read();
        Assert.True(File.Exists(In(A + ".png")));
        Assert.Equal([PinTrouble.Late], _told);
    }

    [Fact]
    public void The_list_is_never_taken_for_a_picture()
    {
        Write(List(Pin("manifest.json", A)));
        _folder.Read();
        _folder.Save(List(), Writers());
        _folder.Flush();
        Assert.Empty(OnDisk.Pins);
    }

    [Fact]
    public void Leaving_waits_as_long_as_the_disk_gets_on()
    {
        string[] names = [.. Enumerable.Range(0, 8).Select(_ => PinRecord.NewId() + ".png")];
        _folder.Read();
        _folder.Save(List([.. names.Select(n => Pin(n))]), names.ToDictionary(n => n, n => (Action<string>)(path =>
        {
            Thread.Sleep(800);
            SafeFile.WriteText(path, "a slow disk");
        })));
        DiskQueue.Flush();
        Assert.Equal(8, OnDisk.Pins.Count);
    }

    [Fact]
    public void The_user_is_told_once_when_writing_goes_on_failing()
    {
        _folder.Read();
        // A folder in its place: nothing can be written there.
        Directory.CreateDirectory(In("manifest.json"));
        _folder.Save(List(), Writers());
        for (int i = 0; i < 100 && _told.Count == 0; i++) Thread.Sleep(100);
        _folder.Save(List(), Writers());
        DiskQueue.Flush();
        Assert.Equal([PinTrouble.NotSaved], _told);

        Directory.Delete(In("manifest.json"));
        _folder.Save(List(), Writers());
        _folder.Flush();
        Assert.Empty(OnDisk.Pins);
    }

    [Fact]
    public void A_manifest_that_is_locked_is_not_damaged_and_never_written_over()
    {
        Write(List(Pin(A + ".png")));
        SafeFile.WriteText(In(A + ".png"), "picture");
        string before = File.ReadAllText(In("manifest.json"));
        using (new FileStream(In("manifest.json"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Null(_folder.Read());
            _folder.Save(List(Pin(B + ".png")), Writers(B + ".png"));
            _folder.Flush();
        }
        Assert.Equal(before, File.ReadAllText(In("manifest.json")));
        Assert.Equal([A + ".png", "manifest.json"], Names);

        Assert.Equal(A, _folder.Read()!.Pins.Single().Id);
        // What was asked for before the list was known would have dropped the pin.
        _folder.Flush();
        Assert.Equal(before, File.ReadAllText(In("manifest.json")));
        Assert.Empty(_told);
    }

    [Fact]
    public void A_damaged_manifest_is_kept_aside_and_all_images_stay()
    {
        SafeFile.WriteText(In("manifest.json"), "{ this is not json");
        SafeFile.WriteText(In(A + ".png"), "picture");
        Assert.Empty(_folder.Read()!.Pins);
        Assert.Equal([PinTrouble.Damaged], _told);
        _folder.Save(List(Pin(B + ".png")), Writers(B + ".png"));
        _folder.Flush();
        // Also at the next start, which reads a sound manifest.
        Assert.Single(new PinFolder(_path).Read()!.Pins);
        Assert.True(File.Exists(In(A + ".png")));
        Assert.Equal("{ this is not json", File.ReadAllText(Directory.GetFiles(_path, "manifest.unreadable-*.json").Single()));
    }

    [Fact]
    public void An_entry_that_cannot_be_read_is_kept_aside_with_its_image()
    {
        string json = List(Pin(A + ".png"), Pin(B + ".png")).ToJson().Replace("\"" + A + "\"", "7");
        SafeFile.WriteText(In("manifest.json"), json);
        foreach (string id in new[] { A, B }) SafeFile.WriteText(In(id + ".png"), "picture");
        Assert.Equal(B, _folder.Read()!.Pins.Single().Id);
        _folder.Save(List(), Writers());
        _folder.Flush();
        Assert.True(File.Exists(In(A + ".png")));
        Assert.False(File.Exists(In(B + ".png")));
        Assert.Equal(json, File.ReadAllText(Directory.GetFiles(_path, "manifest.unreadable-*.json").Single()));
    }

    [Fact]
    public void Files_no_pin_names_are_swept_at_the_start_but_only_ours()
    {
        Write(List(Pin(A + ".png")));
        string leftOver = "~ssx0123456789ab.tmp";
        foreach (string name in new[] { A + ".png", B + ".png", C + ".gif", leftOver, "holiday.png", "notes.txt" }) SafeFile.WriteText(In(name), "x");
        Assert.Single(_folder.Read()!.Pins);
        Assert.Equal(new[] { A + ".png", "holiday.png", "manifest.json", "notes.txt" }.Order(), Names);
    }

    [Fact]
    public void Nothing_is_swept_without_a_manifest()
    {
        SafeFile.WriteText(In(A + ".png"), "x");
        Assert.Empty(_folder.Read()!.Pins);
        _folder.Save(List(), Writers());
        _folder.Flush();
        Assert.True(File.Exists(In(A + ".png")));
    }

    [Fact]
    public void A_file_that_vanished_is_written_again_and_one_that_is_there_is_left_alone()
    {
        string file = A + ".png";
        int written = 0;
        var writers = new Dictionary<string, Action<string>> { [file] = path => { written++; SafeFile.WriteText(path, "x"); } };
        _folder.Read();
        for (int i = 0; i < 3; i++)
        {
            _folder.Save(List(Pin(file) with { Opacity = 50 + i }), writers);
            _folder.Flush();
        }
        Assert.Equal(1, written);
        File.Delete(In(file));
        _folder.Save(List(Pin(file)), writers);
        _folder.Flush();
        Assert.Equal(2, written);
    }
}
