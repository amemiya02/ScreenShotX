using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class CommandLineTests
{
    private const string Base = @"C:\work";

    private static T Parse<T>(params string[] args) where T : Command
    {
        var invocation = CommandLine.Parse(args, Base, out string? error);
        Assert.Null(error);
        return Assert.IsType<T>(invocation!.Command);
    }

    [Fact]
    public void PlainCapture_IsInteractive()
    {
        var capture = Parse<CaptureCommand>("capture");
        Assert.Equal(CaptureRegion.Interactive, capture.Region);
        Assert.False(capture.IsSilent);
    }

    [Fact]
    public void PresetRegionWithAnOutput_IsSilent()
    {
        var capture = Parse<CaptureCommand>("capture", "--full", "-o", "clipboard");
        Assert.True(capture.IsSilent);
        Assert.Equal(CaptureOutputs.Clipboard, capture.Outputs);
        Assert.False(Parse<CaptureCommand>("capture", "--full").IsSilent);
        Assert.False(Parse<CaptureCommand>("capture", "-o", "pin").IsSilent);
    }

    [Fact]
    public void Capture_TakesAreaDelayAndSeveralOutputs()
    {
        var capture = Parse<CaptureCommand>("capture", "--area", "-10", "20", "300", "200", "--delay", "1.5",
            "--output", "pin;file:out.png", "-o", "clipboard;pin");
        Assert.Equal(CaptureRegion.Area, capture.Region);
        Assert.Equal(new RectI(-10, 20, 300, 200), capture.Area);
        Assert.Equal(1.5, capture.DelaySeconds);
        Assert.Equal(CaptureOutputs.Pin | CaptureOutputs.File | CaptureOutputs.Clipboard, capture.Outputs);
        Assert.Equal([@"C:\work\out.png"], capture.Files);
    }

    [Fact]
    public void Scrolling_goes_with_any_region_and_is_never_silent()
    {
        var plain = Parse<CaptureCommand>("capture", "--scroll");
        Assert.True(plain.Scroll);
        Assert.Equal(CaptureRegion.Interactive, plain.Region);
        var preset = Parse<CaptureCommand>("capture", "--area", "0", "0", "300", "200", "--scroll", "-o", "ocr");
        Assert.True(preset.Scroll);
        Assert.Equal(CaptureOutputs.Ocr, preset.Outputs);
        // Only the user knows when there has been enough scrolling.
        Assert.False(preset.IsSilent);
        Assert.False(Parse<CaptureCommand>("capture").Scroll);
    }

    [Fact]
    public void ATargetNamedTwiceRunsOnce()
    {
        var capture = Parse<CaptureCommand>("capture", "-o", @"file:a.png;file:C:\WORK\A.png;file:b.png");
        Assert.Equal([@"C:\work\a.png", @"C:\work\b.png"], capture.Files);
    }

    [Theory]
    [InlineData("--size", CaptureRegion.Size)]
    [InlineData("--full", CaptureRegion.Full)]
    [InlineData("--screen", CaptureRegion.Screen)]
    [InlineData("--last", CaptureRegion.Last)]
    [InlineData("--window", CaptureRegion.Window)]
    public void Capture_Regions(string option, CaptureRegion region)
    {
        string[] args = option == "--size" ? ["capture", option, "640", "480"] : ["capture", option];
        var capture = Parse<CaptureCommand>(args);
        Assert.Equal(region, capture.Region);
        if (region == CaptureRegion.Size) Assert.Equal((640, 480), (capture.Area.Width, capture.Area.Height));
    }

    [Fact]
    public void Pin_TakesSeveralFiles_RelativeToTheCaller()
    {
        var pin = Parse<PinCommand>("pin", "--file", "a.png", @"D:\b.png", "--pos", "100", "-200");
        Assert.Equal([@"C:\work\a.png", @"D:\b.png"], pin.Files);
        Assert.Equal(new PointI(100, -200), pin.Position);
        Assert.Null(pin.Text);
    }

    [Fact]
    public void Pin_TakesTextAsItIs()
    {
        Assert.Equal("#2D7FF9", Parse<PinCommand>("pin", "--text", "#2D7FF9").Text);
        Assert.Equal("--not-an-option", Parse<PinCommand>("pin", "--text", "--not-an-option").Text);
        var clipboard = Parse<PinCommand>("pin");
        Assert.Null(clipboard.Text);
        Assert.Empty(clipboard.Files);
    }

    [Fact]
    public void SimpleCommands()
    {
        Assert.Equal(Toggle.On, Parse<PinsCommand>("show-pins").Visible);
        Assert.Equal(Toggle.Off, Parse<PinsCommand>("hide-pins").Visible);
        Assert.Equal(Toggle.Flip, Parse<PinsCommand>("toggle-pins").Visible);
        Assert.Equal(Toggle.On, Parse<HotkeysCommand>("enable-hotkeys").Enabled);
        Assert.Equal(Toggle.Off, Parse<HotkeysCommand>("disable-hotkeys").Enabled);
        Assert.Equal(Toggle.Flip, Parse<HotkeysCommand>("toggle-hotkeys").Enabled);
        Parse<ClearGroupCommand>("clear-group");
        Parse<ClearHistoryCommand>("clear-history");
        Parse<ClickThroughCommand>("click-through");
        Parse<PreferencesCommand>("preferences");
        Parse<QuitCommand>("quit");
        Parse<HelpCommand>("--help");
        Parse<VersionCommand>("--version");
    }

    [Fact]
    public void ConfigComesBeforeTheCommand()
    {
        var invocation = CommandLine.Parse(["--config", @"cfg\settings.json", "capture", "--full"], Base, out string? error);
        Assert.Null(error);
        Assert.Equal(@"C:\work\cfg\settings.json", invocation!.ConfigPath);
        Assert.IsType<CaptureCommand>(invocation.Command);

        var alone = CommandLine.Parse(["--config", @"D:\s.json"], Base, out error);
        Assert.Null(error);
        Assert.Null(alone!.Command);
        Assert.Null(CommandLine.Parse([], Base, out error)!.Command);
    }

    [Theory]
    [InlineData("fly")]
    [InlineData("Capture")]
    [InlineData("capture", "--bogus")]
    [InlineData("capture", "--area", "1", "2", "3")]
    [InlineData("capture", "--area", "1", "2", "0", "5")]
    [InlineData("capture", "--area", "1.5", "2", "3", "4")] // whole pixels only
    [InlineData("capture", "--size", "100")]
    [InlineData("capture", "--full", "--screen")]           // one region at most
    [InlineData("capture", "--area", "0", "0", "9", "9", "--last")]
    [InlineData("capture", "--delay", "soon")]
    [InlineData("capture", "--delay", "-1")]
    [InlineData("capture", "--delay", "3601")]
    [InlineData("capture", "-o")]
    [InlineData("capture", "-o", "printer")]
    [InlineData("capture", "-o", "file:")]
    [InlineData("capture", "-o", ";")]
    [InlineData("pin", "--file")]
    [InlineData("pin", "--text")]
    [InlineData("pin", "--text", "x", "--file", "a.png")]
    [InlineData("pin", "--pos", "1")]
    [InlineData("show-pins", "now")]
    [InlineData("quit", "--force")]
    [InlineData("--config")]
    [InlineData("capture", "--config", "a.json")]
    public void ReportsUsageErrors(params string[] args)
    {
        Assert.Null(CommandLine.Parse(args, Base, out string? error));
        Assert.False(string.IsNullOrEmpty(error));
    }
}

public class GroupCommandLineTests
{
    private static Command? Parse(params string[] args) => CommandLine.Parse(args, @"C:\work", out _)?.Command;

    private static string? Error(params string[] args)
    {
        CommandLine.Parse(args, @"C:\work", out string? error);
        return error;
    }

    [Fact]
    public void Group_commands_are_understood()
    {
        Assert.Equal(new GroupCommand(GroupAction.New, "Work"), Parse("group", "new", "Work"));
        Assert.Equal(new GroupCommand(GroupAction.Switch, "Work"), Parse("group", "switch", " Work "));
        Assert.Equal(new GroupCommand(GroupAction.Next), Parse("group", "next"));
        Assert.Equal(new GroupCommand(GroupAction.Close, "Old stuff"), Parse("group", "close", "Old stuff"));
        Assert.Equal(new GroupCommand(GroupAction.Rename, "A", "B"), Parse("group", "rename", "A", "B"));
        // A name may look like an option.
        Assert.Equal(new GroupCommand(GroupAction.New, "--x"), Parse("group", "new", "--x"));
    }

    [Fact]
    public void Group_mistakes_are_usage_errors()
    {
        Assert.Contains("needs new, switch", Error("group"));
        Assert.Contains("unknown group command", Error("group", "delete", "A"));
        Assert.Contains("needs a name", Error("group", "new"));
        Assert.Contains("needs a name", Error("group", "switch", "  "));
        Assert.Contains("old and the new name", Error("group", "rename", "A"));
        Assert.Contains("unexpected argument", Error("group", "next", "A"));
        Assert.Contains("unexpected argument", Error("group", "new", "A", "B"));
    }

    [Fact]
    public void Restore_pins_takes_no_options()
    {
        Assert.IsType<RestorePinsCommand>(Parse("restore-pins"));
        Assert.Contains("unexpected argument", Error("restore-pins", "now"));
    }

    [Fact]
    public void The_usage_lists_the_group_commands()
    {
        Assert.Contains("group new NAME", CommandLine.Usage);
        Assert.Contains("restore-pins", CommandLine.Usage);
    }
}
