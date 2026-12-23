using System.IO.Compression;
using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

/// <summary>The file work of installing an update, in a folder that stands for the program's.</summary>
public sealed class UpdateInstallerTests : IDisposable
{
    private const string Program = UpdatePackage.ProgramName, Library = "Library.dll", Added = "zh-CN/Library.dll.mui";

    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-update").FullName;

    public UpdateInstallerTests()
    {
        Write(Program, "the program, old");
        Write(Library, "the library, old");
        Write("sub/deep/a.txt", "a, old");
        Write("mine.txt", "a file of the user's");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string In(string name) => Path.Combine(_folder, name.Replace('/', '\\'));
    private string Previous(string name) => Path.Combine(ProgramSwap.PreviousFolder(_folder), name.Replace('/', '\\'));
    private void Write(string name, string text) => SafeFile.WriteText(In(name), text);

    /// <summary>Everything in the program's folder, as "name: content".</summary>
    private string[] Files() =>
        [.. Directory.GetFiles(_folder, "*", SearchOption.AllDirectories).Select(f => $"{Path.GetRelativePath(_folder, f).Replace('\\', '/')}: {File.ReadAllText(f)}").Order(StringComparer.Ordinal)];

    private PreparedUpdate Prepare(string version)
    {
        string staging = In(ProgramSwap.StagingPrefix + "1");
        var files = new List<PreparedFile>();
        foreach (string name in new[] { Program, Library, "sub/deep/a.txt", Added })
        {
            string path = name.Replace('/', '\\'), staged = Path.Combine(staging, path);
            SafeFile.WriteText(staged, $"{name}, {version}");
            files.Add(new PreparedFile(path, staged, new FileStream(staged, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete)));
        }
        return new PreparedUpdate(version, staging, files);
    }

    private static readonly string[] New = ["Library.dll: Library.dll, new", "ScreenShotX.exe: ScreenShotX.exe, new", "mine.txt: a file of the user's", "sub/deep/a.txt: sub/deep/a.txt, new", "zh-CN/Library.dll.mui: zh-CN/Library.dll.mui, new"];

    /// <summary>Another program has a file open and lets nobody move it.</summary>
    private static FileStream Hold(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read);

    [Fact]
    public void An_accepted_version_stays_and_the_one_before_goes()
    {
        var update = Prepare("new");
        var swap = new ProgramSwap(update);
        Assert.Equal(UpdateProblem.None, swap.PutInPlace());
        Assert.Equal("the library, old", File.ReadAllText(Previous(Library)));
        swap.Accept();
        update.Discard();
        ProgramSwap.CleanUp(_folder);
        Assert.Equal(New, Files());
        Assert.Equal(["sub", "zh-CN"], Directory.GetDirectories(_folder).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Undoing_leaves_everything_as_it_was()
    {
        string[] before = Files();
        var update = Prepare("new");
        var swap = new ProgramSwap(update);
        Assert.Equal(UpdateProblem.None, swap.PutInPlace());
        Assert.True(swap.Undo());
        update.Discard();
        Assert.Equal(before, Files());
        Assert.Equal(["sub"], Directory.GetDirectories(_folder).Select(Path.GetFileName));
    }

    [Fact]
    public void A_file_that_cannot_be_replaced_leaves_everything_as_it_was()
    {
        string[] before = Files();
        var update = Prepare("new");
        using (Hold(In("sub/deep/a.txt"))) Assert.Equal(UpdateProblem.NotReplaced, new ProgramSwap(update).PutInPlace());
        update.Discard();
        Assert.Equal(before, Files());
    }

    [Fact]
    public void A_repeated_update_puts_back_the_only_copy_of_a_file_before_it_starts()
    {
        string[] before = Files();
        // The first try fails, and one file cannot be put back.
        var first = Prepare("first");
        var swap = new ProgramSwap(first);
        Assert.Equal(UpdateProblem.None, swap.PutInPlace());
        using (Hold(Previous(Library)))
        {
            Assert.False(swap.Undo());
            first.Discard();
            Assert.Equal("the program, old", File.ReadAllText(In(Program)));
            Assert.Equal("the library, old", File.ReadAllText(Previous(Library)));

            // As long as it cannot be, there is no other try, and the file stays where it is.
            var refused = Prepare("refused");
            Assert.Equal(UpdateProblem.NotRestored, new ProgramSwap(refused).PutInPlace());
            refused.Discard();
            Assert.Equal("the library, old", File.ReadAllText(Previous(Library)));
        }
        // The next one starts from the version before; undone, that is what is there.
        var second = Prepare("new");
        swap = new ProgramSwap(second);
        Assert.Equal(UpdateProblem.None, swap.PutInPlace());
        Assert.Equal("the library, old", File.ReadAllText(Previous(Library)));
        Assert.True(swap.Undo());
        second.Discard();
        Assert.Equal(before, Files());
    }

    [Fact]
    public void After_a_crash_in_the_middle_the_next_start_puts_the_previous_version_back()
    {
        string[] before = Files();
        var update = Prepare("new");
        Assert.Equal(UpdateProblem.None, new ProgramSwap(update).PutInPlace());
        foreach (var file in update.Files) file.Hold.Dispose();
        File.Delete(In(Added)); // it replaced nothing; one that is left does no harm
        File.Delete(In(Library)); // taken away, the new one not there yet
        ProgramSwap.CleanUp(_folder);
        Assert.Equal(before, Files());
    }

    [Fact]
    public void What_versions_without_the_mark_left_behind_is_removed()
    {
        string[] before = Files();
        SafeFile.WriteText(Previous(Library), "older still");
        SafeFile.WriteText(In(ProgramSwap.StagingPrefix + "77/x.dll"), "half written");
        ProgramSwap.CleanUp(_folder);
        Assert.Equal(before, Files());
        Assert.False(Directory.Exists(ProgramSwap.PreviousFolder(_folder)));
    }

    // ---- From the package to the staging folder ----

    private static byte[] Package(params (string Name, byte[] Data)[] files)
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in files)
                using (var entry = archive.CreateEntry(name).Open()) entry.Write(data);
        return stream.ToArray();
    }

    private static readonly byte[] RealProgram = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, Program));

    private UpdateProblem Stage(byte[] package, string version, out PreparedUpdate? update, Func<bool>? cancelled = null) =>
        UpdateInstaller.Stage(package, version, _folder, cancelled ?? (() => false), out update);

    [Fact]
    public void A_package_is_unpacked_beside_the_program_and_nobody_can_change_it_there()
    {
        string[] before = Files();
        byte[] package = Package((Added, "text"u8.ToArray()), (Program, RealProgram));
        Assert.Equal(UpdateProblem.None, Stage(package, Updater.Version, out var update));
        Assert.Equal([@"zh-CN\Library.dll.mui", Program], update!.Files.Select(f => f.Path));
        Assert.Equal(RealProgram, File.ReadAllBytes(update.Files[1].Staged));
        Assert.Throws<IOException>(() => new FileStream(update.Files[1].Staged, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete));
        update.Discard();
        Assert.Equal(before, Files());
    }

    [Fact]
    public void What_is_wrong_with_a_package_leaves_nothing_behind()
    {
        string[] before = Files();
        byte[] text = "text"u8.ToArray(), notes = System.Text.Encoding.ASCII.GetBytes("MZ" + new string('x', 5000));
        Assert.Equal(UpdateProblem.WrongVersion, Stage(Package((Program, RealProgram)), "9.9.9", out _));
        Assert.Equal(UpdateProblem.WrongProgram, Stage(Package((Program, notes)), Updater.Version, out _));
        Assert.Equal(UpdateProblem.UnsafeName, Stage(Package((Program, RealProgram), ("../a.dll", text)), Updater.Version, out _));
        Assert.Equal(UpdateProblem.NotAPackage, Stage(text, Updater.Version, out _));
        int asked = 0;
        Assert.Equal(UpdateProblem.Cancelled, Stage(Package((Added, text), (Program, RealProgram)), Updater.Version, out var update, () => asked++ == 1));
        Assert.Null(update);
        Assert.Equal(before, Files());
        Assert.Equal(["sub"], Directory.GetDirectories(_folder).Select(Path.GetFileName));
    }
}
