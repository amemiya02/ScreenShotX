using ScreenShotX.Core;

namespace ScreenShotX.App.Tests;

/// <summary>For classes that change what the whole program shares, such as the settings in effect.</summary>
[CollectionDefinition("Program state", DisableParallelization = true)]
public sealed class ProgramState;

[Collection("Program state")]
public sealed class AppSettingsTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ssx-settings").FullName;
    private string File_ => Path.Combine(_folder, "settings.json");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string text) => SafeFile.WriteText(File_, text);
    private string Text => File.ReadAllText(File_);
    private Settings OnDisk => Settings.FromJson(Text);
    private FileStream Lock() => new(File_, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    [Fact]
    public void Without_a_file_the_defaults_are_in_effect_and_a_save_makes_the_file()
    {
        Assert.True(AppSettings.Load(File_));
        AppSettings.Current.CaptureCursor = true;
        Assert.True(AppSettings.Save());
        Assert.True(OnDisk.CaptureCursor);
    }

    [Fact]
    public void A_file_locked_at_the_start_is_reported_and_loses_nothing_in_the_next_save()
    {
        Write("""{ "version": 1, "quickSaveFolder": "D:\\Shots", "hotkeys": { "pin": "F9" }, "fromTheFuture": 7 }""");
        using (Lock())
        {
            Assert.False(AppSettings.Load(File_));
            Assert.False(AppSettings.CanWrite());
            AppSettings.Current.HotkeysEnabled = false;
            Assert.False(AppSettings.Save());
        }
        Assert.True(AppSettings.Save());
        Assert.Equal((@"D:\Shots", "F9", false), (OnDisk.QuickSaveFolder, OnDisk.Hotkeys.Pin, OnDisk.HotkeysEnabled));
        Assert.Contains("fromTheFuture", Text);
        // And what the file held is now in effect as well.
        Assert.Equal("F9", AppSettings.Current.Hotkeys.Pin);
    }

    [Fact]
    public void A_file_that_was_only_busy_for_a_moment_is_read()
    {
        Write("""{ "pinDefaultOpacity": 40 }""");
        var held = Lock();
        using var release = new Timer(_ => held.Dispose(), null, 60, Timeout.Infinite);
        Assert.True(AppSettings.Load(File_));
        Assert.Equal(40, AppSettings.Current.PinDefaultOpacity);
    }

    [Fact]
    public void A_hand_edit_nobody_has_read_yet_survives_a_save()
    {
        Write("""{ "autoSave": true, "textPinMargin": 5 }""");
        AppSettings.Load(File_);
        Write("""{ "autoSave": true, "hotkeys": { "capture": "F8" }, "hotCorners": { "topLeft": "pin" } }""");
        AppSettings.Current.Hotkeys.Pin = "F9";
        AppSettings.Current.HotCorners["topRight"] = "quit";
        Assert.True(AppSettings.Save());
        Assert.Equal(("F8", "F9"), (OnDisk.Hotkeys.Capture, OnDisk.Hotkeys.Pin));
        Assert.Equal(["topLeft", "topRight"], OnDisk.HotCorners.Keys.Order());
        Assert.Equal(10, OnDisk.TextPinMargin); // removed by hand, so back to the default
        Assert.Equal(OnDisk.ToJson(), AppSettings.Current.ToJson());
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{ "autoSave": true, "quickSaveFol""")]
    [InlineData("null")]
    public void A_file_that_cannot_be_understood_is_left_alone_and_resets_nothing(string broken)
    {
        Write("""{ "captureCursor": true }""");
        AppSettings.Load(File_);
        Write(broken);
        Assert.False(AppSettings.ReloadIfChanged());
        Assert.True(AppSettings.Current.CaptureCursor);
        AppSettings.Current.AutoSave = true;
        Assert.False(AppSettings.CanWrite());
        Assert.False(AppSettings.Save());
        Assert.Equal(broken, Text);

        // Fixed by hand: read again, and the change that could not be saved is still there.
        Write("""{ "captureCursor": true, "maxHistoryAreas": 3 }""");
        Assert.True(AppSettings.ReloadIfChanged());
        Assert.Equal((true, true, 3), (AppSettings.Current.CaptureCursor, AppSettings.Current.AutoSave, AppSettings.Current.MaxHistoryAreas));
        Assert.True(AppSettings.Save());
        Assert.Equal((true, true, 3), (OnDisk.CaptureCursor, OnDisk.AutoSave, OnDisk.MaxHistoryAreas));
    }

    [Fact]
    public void An_empty_or_broken_file_at_the_start_is_reported()
    {
        Write("");
        Assert.False(AppSettings.Load(File_));
        Write("{ broken");
        Assert.False(AppSettings.Load(File_));
        File.Delete(File_);
        Assert.True(AppSettings.Load(File_));
    }

    [Fact]
    public void A_file_that_is_gone_while_running_resets_nothing_and_the_next_save_makes_it_again()
    {
        Write("""{ "captureCursor": true, "fromTheFuture": 7 }""");
        AppSettings.Load(File_);
        File.Delete(File_);
        Assert.False(AppSettings.ReloadIfChanged());
        AppSettings.Current.AutoSave = true;
        Assert.True(AppSettings.Save());
        Assert.Equal((true, true), (OnDisk.CaptureCursor, OnDisk.AutoSave));
        Assert.Contains("fromTheFuture", Text);
    }

    [Fact]
    public void A_change_found_while_saving_is_announced_once()
    {
        Write("{}");
        AppSettings.Load(File_);
        int announced = 0;
        void Count() => announced++;
        AppSettings.TakenOver += Count;
        try
        {
            AppSettings.Current.AutoSave = true;
            AppSettings.Save();
            Assert.Equal(0, announced);
            Write("""{ "hotkeys": { "pin": "F9" } }""");
            AppSettings.Save();
            AppSettings.Save();
            Assert.Equal(1, announced);
        }
        finally
        {
            AppSettings.TakenOver -= Count;
        }
    }

    [Fact]
    public void Only_a_change_of_the_file_is_read_again()
    {
        Write("""{ "captureCursor": true }""");
        AppSettings.Load(File_);
        Assert.False(AppSettings.ReloadIfChanged());
        AppSettings.Current.MaxHistoryAreas = 4;
        Assert.True(AppSettings.Save());
        Assert.False(AppSettings.ReloadIfChanged());
        Write("""{ "maxHistoryAreas": 5 }""");
        Assert.True(AppSettings.ReloadIfChanged());
        Assert.Equal((false, 5), (AppSettings.Current.CaptureCursor, AppSettings.Current.MaxHistoryAreas));
    }
}
