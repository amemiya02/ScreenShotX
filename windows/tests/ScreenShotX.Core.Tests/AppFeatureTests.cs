using System.Text.Json.Nodes;
using System.Xml.Linq;
using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class VersionNumberTests
{
    [Theory]
    [InlineData("v0.2.0", "0.1.0", true)]
    [InlineData("0.1.1", "0.1.0", true)]
    [InlineData("1.0", "0.9.9", true)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.1.0.1", "0.1.0", true)]
    [InlineData("v0.1.0", "0.1.0", false)]
    [InlineData("0.1", "0.1.0", false)]
    [InlineData("0.0.9", "0.1.0", false)]
    [InlineData("v0.2.0-beta.1", "0.2.0", false)] // pre-release tags are ignored
    [InlineData("0.2.0+build5", "0.1.9", true)]
    [InlineData("", "0.1.0", false)]
    [InlineData("nightly", "0.1.0", false)]
    public void ComparesNumerically(string candidate, string current, bool newer) =>
        Assert.Equal(newer, VersionNumber.IsNewer(candidate, current));
}

public class UpdateCheckTests
{
    private const string Latest = """
        {
          "url": "https://api.github.com/repos/amemiya02/ScreenShotX/releases/1",
          "html_url": "https://github.com/amemiya02/ScreenShotX/releases/tag/v0.3.0",
          "tag_name": "v0.3.0",
          "draft": false,
          "assets": [
            { "name": "ScreenShotX-0.3.0-macos.zip", "browser_download_url": "https://github.com/amemiya02/ScreenShotX/releases/download/v0.3.0/ScreenShotX-0.3.0-macos.zip", "size": 1 },
            { "name": "ScreenShotX-0.3.0-windows-x64.zip", "size": 2 },
            { "name": 5 }
          ]
        }
        """;

    [Fact]
    public void ReadsTheLatestReleaseAnswer()
    {
        var release = ReleaseInfo.Parse(Latest)!;
        Assert.Equal("v0.3.0", release.TagName);
        Assert.Equal("0.3.0", release.Version);
        Assert.Equal(2, release.AssetNames.Count);
        Assert.Null(release.Assets[1].DownloadUrl);
        Assert.True(release.HasPackage(ReleaseInfo.WindowsPlatform));
        Assert.True(release.HasPackage("macos"));
        Assert.False(release.HasPackage("linux"));
        Assert.Equal("https://github.com/amemiya02/ScreenShotX/releases/tag/v0.3.0", release.PageUrl);
        Assert.Equal("ScreenShotX-0.3.0-windows-x64.zip", ReleaseInfo.PackageName("0.3.0", ReleaseInfo.WindowsPlatform));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{ "tag_name": 3 }""")]
    [InlineData("""{ "tag_name": "" }""")]
    [InlineData("""{ "message": "API rate limit exceeded" }""")]
    [InlineData("{ \"tag_name\": \"\\ud800\" }")]
    public void SomethingElseIsNotARelease(string json) => Assert.Null(ReleaseInfo.Parse(json));

    [Theory]
    [InlineData("http://github.com/amemiya02/ScreenShotX/releases/tag/v1")]
    [InlineData("https://example.com/amemiya02/ScreenShotX/releases/tag/v1")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/../../other")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/tag/v1 & calc")]
    [InlineData("https://github.com/amemiya02/ScreenShotX/releases/tag/\"v1")]
    [InlineData(null)]
    public void OnlyTheProjectsOwnPagesAreOpened(string? url) =>
        Assert.Equal(UpdateCheck.ReleasesPage, new ReleaseInfo("v1", url, []).PageUrl);

    [Fact]
    public void EvaluatesAnAnswer()
    {
        var newer = UpdateCheck.Evaluate(200, Latest, "0.1.0");
        Assert.Equal(UpdateResult.Newer, newer.Result);
        Assert.Equal("0.3.0", newer.Release!.Version);

        Assert.Equal(UpdateResult.UpToDate, UpdateCheck.Evaluate(200, Latest, "0.3.0").Result);
        Assert.Equal(UpdateResult.UpToDate, UpdateCheck.Evaluate(200, Latest, "1.0.0").Result);
        // No release published yet.
        Assert.Equal(UpdateResult.UpToDate, UpdateCheck.Evaluate(404, """{ "message": "Not Found" }""", "0.1.0").Result);
        Assert.Equal(UpdateResult.NoConnection, UpdateCheck.Evaluate(0, null, "0.1.0").Result);
        var limited = UpdateCheck.Evaluate(403, """{ "message": "API rate limit exceeded" }""", "0.1.0");
        Assert.Equal((UpdateResult.ServerError, 403), (limited.Result, limited.Status));
        Assert.Equal(UpdateResult.Unreadable, UpdateCheck.Evaluate(200, "<html>", "0.1.0").Result);
        Assert.Equal(UpdateResult.Unreadable, UpdateCheck.Evaluate(200, null, "0.1.0").Result);
    }

    [Fact]
    public void TheBackgroundCheckRunsAtMostOnceADay()
    {
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(UpdateCheck.IsDue(null, now));
        Assert.False(UpdateCheck.IsDue(now.AddHours(-23.9), now));
        Assert.True(UpdateCheck.IsDue(now.AddHours(-24), now));
        Assert.True(UpdateCheck.IsDue(now.AddDays(3), now)); // the clock was set back
    }

    [Fact]
    public void TheTimeOfTheLastCheckRoundTrips()
    {
        var time = new DateTime(2026, 12, 3, 4, 5, 6, DateTimeKind.Utc);
        Assert.Equal("1796270706", UpdateCheck.FormatTime(time));
        Assert.Equal(time, UpdateCheck.ParseTime(" 1796270706 "));
        Assert.Equal(DateTimeKind.Utc, UpdateCheck.ParseTime("1796270706")!.Value.Kind);
        Assert.Null(UpdateCheck.ParseTime("yesterday"));
        Assert.Null(UpdateCheck.ParseTime("-5"));
        Assert.Null(UpdateCheck.ParseTime("99999999999999999"));
        Assert.Null(UpdateCheck.ParseTime(null));
    }

    [Fact]
    public void TheRequestSaysOnlyTheProgramAndItsVersion()
    {
        Assert.Equal("ScreenShotX/0.1.0", UpdateCheck.UserAgent("0.1.0"));
        Assert.Equal("https://api.github.com/repos/amemiya02/ScreenShotX/releases/latest", "https://" + UpdateCheck.Host + UpdateCheck.Path);
    }
}

public class HotCornerTests
{
    private static readonly RectI Main = new(0, 0, 1920, 1080);
    private static readonly RectI Left = new(-1280, 56, 1280, 1024);

    [Theory]
    [InlineData(0, 0, ScreenCorner.TopLeft)]
    [InlineData(2, 2, ScreenCorner.TopLeft)]
    [InlineData(1919, 0, ScreenCorner.TopRight)]
    [InlineData(1917, 2, ScreenCorner.TopRight)]
    [InlineData(0, 1079, ScreenCorner.BottomLeft)]
    [InlineData(1919, 1079, ScreenCorner.BottomRight)]
    [InlineData(-1280, 56, ScreenCorner.TopLeft)] // the other screen has corners of its own
    [InlineData(-1, 1079, ScreenCorner.BottomRight)]
    public void FindsTheCorner(int x, int y, ScreenCorner expected) =>
        Assert.Equal(expected, HotCorner.At(new PointI(x, y), [Main, Left]));

    [Theory]
    [InlineData(3, 0)]
    [InlineData(0, 3)]
    [InlineData(960, 0)]
    [InlineData(960, 540)]
    [InlineData(1920, 0)] // just off the screen
    [InlineData(-5000, -5000)]
    public void ElsewhereIsNoCorner(int x, int y) => Assert.Null(HotCorner.At(new PointI(x, y), [Main, Left]));

    [Fact]
    public void NamesAreThoseOfTheSettingsFile()
    {
        Assert.Equal(["topLeft", "topRight", "bottomLeft", "bottomRight"], HotCorner.Names);
        Assert.Equal("bottomLeft", HotCorner.Name(ScreenCorner.BottomLeft));
    }

    [Fact]
    public void FiresAfterHalfASecondOfRest_OncePerVisit()
    {
        var tracker = new HotCornerTracker();
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 1000));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 1400));
        Assert.Equal(ScreenCorner.TopLeft, tracker.Update(ScreenCorner.TopLeft, false, 1500));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 1600));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 9000));

        // Leaving and coming back is a new visit.
        Assert.Null(tracker.Update(null, false, 9100));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 9200));
        Assert.Equal(ScreenCorner.TopLeft, tracker.Update(ScreenCorner.TopLeft, false, 9700));
    }

    [Fact]
    public void PassingThroughDoesNotFire()
    {
        var tracker = new HotCornerTracker();
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 0));
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 300));
        Assert.Null(tracker.Update(null, false, 400));
        Assert.Null(tracker.Update(null, false, 5000));
        // Moving straight to another corner starts the wait again.
        Assert.Null(tracker.Update(ScreenCorner.BottomRight, false, 5100));
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 5500));
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 5900));
        Assert.Equal(ScreenCorner.TopRight, tracker.Update(ScreenCorner.TopRight, false, 6000));
    }

    [Fact]
    public void AVisitWithAButtonDownNeverFires()
    {
        var tracker = new HotCornerTracker();
        // A drag that ends in the corner.
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, true, 0));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 600));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 2000));

        // A click while waiting.
        Assert.Null(tracker.Update(null, false, 2100));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 2200));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, true, 2400));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 3000));

        tracker.Reset();
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 3100));
        Assert.Equal(ScreenCorner.TopLeft, tracker.Update(ScreenCorner.TopLeft, false, 3600));
    }

    [Fact]
    public void WhileSuspendedTheVisitIsUsedUp()
    {
        var tracker = new HotCornerTracker();
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 0));
        Assert.Equal(ScreenCorner.TopLeft, tracker.Update(ScreenCorner.TopLeft, false, 500));
        // The command opened a capture; it ends with the pointer still in the corner.
        tracker.Suspend();
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 3000));
        Assert.Null(tracker.Update(ScreenCorner.TopLeft, false, 9000));
        // Arriving during a capture does not count as a rest either.
        Assert.Null(tracker.Update(null, false, 9100));
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 9200));
        tracker.Suspend();
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 9900));
        Assert.Null(tracker.Update(null, false, 10000));
        Assert.Null(tracker.Update(ScreenCorner.TopRight, false, 10100));
        Assert.Equal(ScreenCorner.TopRight, tracker.Update(ScreenCorner.TopRight, false, 10600));
    }

    [Fact]
    public void ACornersTextIsACommandLine()
    {
        Assert.Equal(new PinsCommand(Toggle.Flip), HotCorner.ParseCommand("toggle-pins", @"C:\home", out string? error));
        Assert.Null(error);

        var capture = Assert.IsType<CaptureCommand>(HotCorner.ParseCommand("  capture --full  -o \"clipboard;file:my shot.png\" ", @"C:\home", out error));
        Assert.Null(error);
        Assert.Equal(CaptureOutputs.Clipboard | CaptureOutputs.File, capture.Outputs);
        Assert.Equal([@"C:\home\my shot.png"], capture.Files);

        Assert.IsType<CustomCaptureCommand>(HotCorner.ParseCommand("custom-capture", @"C:\home", out _));
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    [InlineData("togle-pins", true)]
    [InlineData("capture --area 1 2", true)]
    [InlineData("--help", true)]
    [InlineData("--version", true)]
    [InlineData("--config x.json capture", true)]
    [InlineData("--config x.json", true)]
    public void EmptyMeansNothing_AndMistakesAreNamed(string? line, bool isError)
    {
        Assert.Null(HotCorner.ParseCommand(line, @"C:\home", out string? error));
        Assert.Equal(isError, error is not null);
    }
}

public class SplitWordsTests
{
    [Theory]
    [InlineData("toggle-pins", new[] { "toggle-pins" })]
    [InlineData("  capture   --full\t-o clipboard ", new[] { "capture", "--full", "-o", "clipboard" })]
    [InlineData("pin --text \"two words\"", new[] { "pin", "--text", "two words" })]
    [InlineData("pin --text \"\"", new[] { "pin", "--text", "" })]
    [InlineData("pin --file C:\\a\" \"b.png", new[] { "pin", "--file", "C:\\a b.png" })]
    [InlineData("", new string[0])]
    public void Splits(string line, string[] expected) => Assert.Equal(expected, CommandLine.SplitWords(line));
}

public class NewCommandTests
{
    [Fact]
    public void CustomCaptureAndCheckUpdatesTakeNoOptions()
    {
        Assert.IsType<CustomCaptureCommand>(CommandLine.Parse(["custom-capture"], @"C:\w", out _)!.Command);
        Assert.IsType<CheckUpdatesCommand>(CommandLine.Parse(["check-updates"], @"C:\w", out _)!.Command);
        Assert.Null(CommandLine.Parse(["check-updates", "now"], @"C:\w", out string? error));
        Assert.NotNull(error);
        Assert.Contains("custom-capture", CommandLine.Usage);
        Assert.Contains("check-updates", CommandLine.Usage);
    }
}

public class CustomCaptureTests
{
    [Fact]
    public void PositionAndSize()
    {
        var command = CustomCapture.Build(CaptureRegion.Area, "-100", " 20 ", "800", "600", "", false, out string? invalid)!;
        Assert.Null(invalid);
        Assert.Equal((CaptureRegion.Area, new RectI(-100, 20, 800, 600), 0.0, CaptureOutputs.None),
            (command.Region, command.Area, command.DelaySeconds, command.Outputs));
        Assert.False(command.IsSilent);
    }

    [Fact]
    public void CopyAtOnceMakesItSilent_ExceptWhenSelectingOnScreen()
    {
        Assert.True(CustomCapture.Build(CaptureRegion.Full, "", "", "", "", "1,5", true, out _) is { IsSilent: true, DelaySeconds: 1.5, Outputs: CaptureOutputs.Clipboard });
        Assert.True(CustomCapture.Build(CaptureRegion.Interactive, "", "", "", "", "2.25", true, out _) is { IsSilent: false, DelaySeconds: 2.25, Outputs: CaptureOutputs.None });
    }

    [Fact]
    public void OnlyTheFieldsTheRegionNeedsAreRead()
    {
        var size = CustomCapture.Build(CaptureRegion.Size, "junk", "junk", "300", "200", "0", false, out string? invalid)!;
        Assert.Null(invalid);
        Assert.Equal(new RectI(0, 0, 300, 200), size.Area);
        Assert.NotNull(CustomCapture.Build(CaptureRegion.Screen, "a", "b", "c", "d", "", false, out _));
    }

    [Theory]
    [InlineData("x", "1", "10", "10", "0", "x")]
    [InlineData("1", "", "10", "10", "0", "y")]
    [InlineData("1", "1", "0", "10", "0", "width")]
    [InlineData("1", "1", "10", "-4", "0", "height")]
    [InlineData("1", "1", "10", "10", "soon", "delay")]
    [InlineData("1", "1", "10", "10", "-1", "delay")]
    [InlineData("1", "1", "10", "10", "3601", "delay")]
    public void NamesTheFieldThatIsWrong(string x, string y, string w, string h, string delay, string field)
    {
        Assert.Null(CustomCapture.Build(CaptureRegion.Area, x, y, w, h, delay, false, out string? invalid));
        Assert.Equal(field, invalid);
    }
}

public class AutostartTaskTests
{
    private const string Sid = "S-1-5-21-1-2-3-1001";

    [Fact]
    public void TheDefinitionIsWellFormedAndNamesTheProgramAndTheUser()
    {
        string path = @"C:\Tools & more\截图 <x>\ScreenShotX.exe";
        var task = XDocument.Parse(AutostartTask.Xml(path, Sid).Replace("encoding=\"UTF-16\"", ""));
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("\"" + path + "\"", task.Descendants(ns + "Command").Single().Value);
        Assert.Equal(Sid, task.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal(Sid, task.Descendants(ns + "Principal").Single().Element(ns + "UserId")!.Value);
        Assert.Equal("HighestAvailable", task.Descendants(ns + "RunLevel").Single().Value);
        // Never stopped after three days, not held back on battery, and at normal priority.
        Assert.Equal("PT0S", task.Descendants(ns + "ExecutionTimeLimit").Single().Value);
        Assert.Equal("false", task.Descendants(ns + "DisallowStartIfOnBatteries").Single().Value);
        Assert.Equal("4", task.Descendants(ns + "Priority").Single().Value);
        Assert.Contains(AutostartTask.PathId(path), task.Descendants(ns + "Description").Single().Value);
    }

    [Fact]
    public void WithoutElevationItAsksForNoRights() =>
        Assert.Contains("<RunLevel>LeastPrivilege</RunLevel>", AutostartTask.Xml(@"C:\a.exe", Sid, elevated: false));

    [Fact]
    public void ThePathIdIsStableAsciiAndIgnoresCase()
    {
        string id = AutostartTask.PathId(@"C:\Apps\截图\ScreenShotX.exe");
        Assert.Matches("^path-id=[0-9A-F]{16}$", id);
        Assert.Equal(id, AutostartTask.PathId(@"c:\apps\截图\screenshotx.EXE"));
        Assert.NotEqual(id, AutostartTask.PathId(@"C:\Apps\截圖\ScreenShotX.exe"));
        Assert.Equal("path-id=7A8B58A9B5E43A01".Length, id.Length);
    }

    [Fact]
    public void TheNameIsPerUser() => Assert.Equal("ScreenShotX Autostart " + Sid, AutostartTask.Name(Sid));
}

public class SettingsByKeyTests
{
    [Fact]
    public void NewKeysHaveTheSpecsDefaults()
    {
        var s = new Settings();
        Assert.False(s.PlaySoundOnQuickSave);
        Assert.Equal("", s.SoundFile);
        Assert.Equal(@"C:\Sounds\click.wav", Settings.FromJson(new Settings { SoundFile = @"C:\Sounds\click.wav" }.ToJson()).SoundFile);
        Assert.Empty(s.HotCorners);
        Assert.True(s.HotCornersEnabled);
        Assert.True(s.CheckForUpdates);
        Assert.Equal("Shift+F1", s.Hotkeys.CustomCapture);
        Assert.Equal("Shift+F1", s.Hotkeys["customCapture"]);
        Assert.Equal("", s.Hotkeys["scrollCapture"]);
    }

    [Fact]
    public void A_hotkey_for_scrolling_capture_is_kept()
    {
        var s = Settings.FromJson("""{ "hotkeys": { "scrollCapture": "Mod+Shift+F1" } }""");
        Assert.Equal("Mod+Shift+F1", s.Hotkeys.ScrollCapture);
        Assert.Equal("Mod+Shift+F1", (string)JsonNode.Parse(s.ToJson())!["hotkeys"]!["scrollCapture"]!);
    }

    [Fact]
    public void HotCornersRoundTrip_UnknownCornerNamesIncluded()
    {
        var s = Settings.FromJson("""
            { "hotCorners": { "topLeft": "toggle-pins", "middle": "quit", "bottomRight": 7 }, "hotCornersEnabled": false,
              "checkForUpdates": false, "playSoundOnQuickSave": true, "hotkeys": { "customCapture": "Mod+Shift+F2" } }
            """);
        Assert.Equal("toggle-pins", s.HotCorners["topLeft"]);
        Assert.Equal("quit", s.HotCorners["middle"]);
        Assert.False(s.HotCorners.ContainsKey("bottomRight"));
        Assert.False(s.HotCornersEnabled);
        Assert.False(s.CheckForUpdates);
        Assert.True(s.PlaySoundOnQuickSave);

        var file = JsonNode.Parse(s.ToJson())!.AsObject();
        Assert.Equal("toggle-pins", (string)file["hotCorners"]!["topLeft"]!);
        Assert.Equal("quit", (string)file["hotCorners"]!["middle"]!);
        Assert.Equal("Mod+Shift+F2", (string)file["hotkeys"]!["customCapture"]!);
        Assert.False((bool)file["checkForUpdates"]!);
        Assert.Null(JsonNode.Parse(new Settings().ToJson())!["hotCorners"]);
    }

    [Fact]
    public void ValuesCanBeReadByKey()
    {
        var s = Settings.FromJson("""{ "pinDefaultOpacity": 60, "enterAction": "pin", "hotCorners": { "topRight": "capture --full" } }""");
        Assert.Equal(60, (int)s.Value("pinDefaultOpacity")!);
        Assert.Equal("pin", (string)s.Value("enterAction")!);
        Assert.True((bool)s.Value("detectWindows")!);
        Assert.Equal("F1", (string)s.Value("hotkeys.capture")!);
        Assert.Equal("", (string)s.Value("hotkeys.toggleClickThrough")!);
        Assert.Equal("capture --full", (string)s.Value("hotCorners.topRight")!);
        Assert.Equal("", (string)s.Value("hotCorners.topLeft")!);
        Assert.Null(s.Value("noSuchKey"));
        Assert.Null(s.Value("hotkeys.noSuchAction"));
    }

    [Fact]
    public void ValuesCanBeChangedByKey_ThroughTheSameLenientReading()
    {
        var s = Settings.FromJson("""{ "fromAnotherBuild": 1, "autoSave": true, "hotCorners": { "topLeft": "quit" } }""");
        var changed = s.With(new Dictionary<string, JsonNode?>
        {
            ["detectWindows"] = false,
            ["pinDefaultOpacity"] = 250,
            ["enterAction"] = "quickSave",
            ["quickSaveFolder"] = @"D:\shots",
            ["hotkeys.capture"] = "Mod+Shift+A",
            ["hotkeys.pin"] = "",
            ["hotCorners.topLeft"] = "  ",
            ["hotCorners.bottomRight"] = " toggle-pins ",
        });
        Assert.False(changed.DetectWindows);
        Assert.Equal(100, changed.PinDefaultOpacity);
        Assert.Equal(CaptureAction.QuickSave, changed.EnterAction);
        Assert.Equal(@"D:\shots", changed.QuickSaveFolder);
        Assert.Equal("Mod+Shift+A", changed.Hotkeys.Capture);
        Assert.Equal("", changed.Hotkeys.Pin);
        Assert.Equal("F3", s.Hotkeys.Pin); // the original is untouched
        Assert.False(changed.HotCorners.ContainsKey("topLeft"));
        Assert.Equal("toggle-pins", changed.HotCorners["bottomRight"]);
        Assert.True(changed.AutoSave);
        Assert.Contains("fromAnotherBuild", changed.ToJson());
    }

    [Fact]
    public void EveryKeyOfTheFileCanBeReadByKey()
    {
        // The preferences window relies on this for any key it is given.
        var file = JsonNode.Parse(Settings.FromJson("""{ "detectWindows": false, "pinDefaultOpacity": 50, "autoSave": true }""").ToJson())!.AsObject();
        var s = Settings.FromJson(file.ToJsonString());
        foreach (var (key, value) in file)
            if (key is not "version") Assert.True(JsonNode.DeepEquals(value, s.Value(key)), key);
    }
}
