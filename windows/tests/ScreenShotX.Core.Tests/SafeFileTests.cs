namespace ScreenShotX.Core.Tests;

public sealed class SafeFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-files").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string In(string name) => Path.Combine(_folder, name);

    [Fact]
    public void A_write_that_fails_half_way_leaves_the_file_as_it_was()
    {
        File.WriteAllText(In("a.png"), "the picture from before");
        Assert.Throws<IOException>(() => SafeFile.Write(In("a.png"), file =>
        {
            File.WriteAllText(file, "half");
            throw new IOException("disk full");
        }));
        Assert.Equal("the picture from before", File.ReadAllText(In("a.png")));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_file_in_use_is_left_as_it_was()
    {
        File.WriteAllText(In("a.txt"), "before");
        using (new FileStream(In("a.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.ThrowsAny<Exception>(() => SafeFile.WriteText(In("a.txt"), "after"));
        Assert.Equal("before", File.ReadAllText(In("a.txt")));
        Assert.Single(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_write_replaces_and_makes_the_folder()
    {
        SafeFile.WriteText(In("new/deeper/a.txt"), "one");
        SafeFile.WriteText(In("new/deeper/a.txt"), "two");
        Assert.Equal("two", File.ReadAllText(In("new/deeper/a.txt")));
        Assert.Single(Directory.GetFiles(In("new/deeper")));
    }

    [Fact]
    public void Many_at_once_under_one_name_each_get_a_file_of_their_own()
    {
        var written = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 8 },
            i => written.Add(SafeFile.WriteNew(In("shot.png"), file => File.WriteAllText(file, i.ToString()))));
        Assert.Equal(24, written.Distinct().Count());
        Assert.Equal(Enumerable.Range(0, 24).Order(), written.Select(f => int.Parse(File.ReadAllText(f))).Order());
        Assert.Equal(24, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void A_new_file_that_fails_leaves_nothing_behind()
    {
        Assert.Throws<IOException>(() => SafeFile.WriteNew(In("shot.png"), _ => throw new IOException()));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public void A_name_as_long_as_the_file_system_allows_can_be_written()
    {
        string name = new string('n', 251) + ".png";
        SafeFile.WriteText(In(name), "x");
        Assert.True(File.Exists(In(name)));
    }
}
