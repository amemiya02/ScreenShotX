using System.Text;
using System.Text.RegularExpressions;
using ScreenShotX.Core;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace ScreenShotX.App.Tests;

[Collection("Program state")]
public sealed class LogTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-log").FullName;

    public void Dispose()
    {
        Log.Close();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void A_long_run_does_not_make_the_log_grow_without_end()
    {
        const int limit = 2 * 1024 * 1024;
        Log.Init(_folder);
        string file = Log.FilePath!, text = new('x', 100_000);
        for (int i = 0; i < 50; i++) Log.Info($"{i} {text}");
        Assert.InRange(new FileInfo(file).Length, 1, limit + 200_000);
        Assert.InRange(new FileInfo(file + ".1").Length, limit, limit + 200_000);
        // Nothing of what was written last is missing.
        Assert.EndsWith($"49 {text}\r\n", ReadShared(file));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    private static string ReadShared(string file)
    {
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        return reader.ReadToEnd();
    }
}

public class ManifestTests
{
    [Fact]
    public void The_manifest_names_the_version_of_the_program()
    {
        string program = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "ScreenShotX.exe")));
        Assert.Equal(Updater.Version + ".0", Regex.Match(program, "<assemblyIdentity version=\"([0-9.]+)\" name=\"ScreenShotX\"").Groups[1].Value);
    }
}
