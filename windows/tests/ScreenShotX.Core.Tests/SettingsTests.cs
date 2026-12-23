using System.Text.Json;
using System.Text.Json.Nodes;
using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class HotkeyTests
{
    [Theory]
    [InlineData("Mod+F1", "ctrl + f1", true)]
    [InlineData("Shift+Alt+a", "Alt+Shift+A", true)]
    [InlineData("F1", "F2", false)]
    [InlineData("F1", "Shift+F1", false)]
    [InlineData("", "", false)] // two commands without a shortcut do not share one
    [InlineData("nonsense", "nonsense", false)]
    public void TwoTextsForOneCombinationAreRecognized(string one, string other, bool same) => Assert.Equal(same, Hotkey.Same(one, other));

    [Theory]
    [InlineData("F1", HotkeyModifiers.None, "F1")]
    [InlineData("shift+f3", HotkeyModifiers.Shift, "F3")]
    [InlineData("Ctrl + Shift + a", HotkeyModifiers.Ctrl | HotkeyModifiers.Shift, "A")]
    [InlineData("mod+F1", HotkeyModifiers.Ctrl, "F1")]
    [InlineData("Mod+Ctrl+F1", HotkeyModifiers.Ctrl, "F1")] // the same key on Windows
    [InlineData("Meta+PrintScreen", HotkeyModifiers.Meta, "PrintScreen")]
    [InlineData("Win+PrintScreen", HotkeyModifiers.Meta, "PrintScreen")]
    [InlineData("Mod+,", HotkeyModifiers.Ctrl, ",")]
    public void Parses(string text, HotkeyModifiers modifiers, string key)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(new Hotkey(modifiers, key), hotkey);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+A+B")]
    [InlineData("Ctrl+Banana")]
    [InlineData("Ctrl++")]
    public void RejectsWhatIsNotAHotkey(string text) => Assert.False(Hotkey.TryParse(text, out _));

    [Fact]
    public void WritesModToTheFile_AndCtrlForPeople()
    {
        Assert.True(Hotkey.TryParse("shift+ctrl+printscreen", out var hotkey));
        Assert.Equal("Mod+Shift+PrintScreen", hotkey.ToString());
        Assert.Equal("Ctrl+Shift+PrintScreen", hotkey.ToDisplayString());
        Assert.Equal("Shift+F3", new Hotkey(HotkeyModifiers.Shift, "F3").ToString());
    }

    [Theory]
    [InlineData("A", true)]
    [InlineData("Shift+A", true)]
    [InlineData("Esc", true)]
    [InlineData("Left", true)]
    [InlineData("Shift+Left", false)] // explicitly outside the restriction
    [InlineData("Shift+Esc", false)]
    [InlineData("F1", false)]
    [InlineData("Shift+F3", false)]
    [InlineData("PrintScreen", false)]
    [InlineData("Mod+A", false)]
    public void KnowsSimpleKeys(string text, bool simple)
    {
        Assert.True(Hotkey.TryParse(text, out var hotkey));
        Assert.Equal(simple, hotkey.IsSimple);
    }
}

public class SettingsTests
{
    private static JsonObject Written(Settings s) => JsonNode.Parse(s.ToJson())!.AsObject();

    [Fact]
    public void Defaults_AreThoseOfTheSpec()
    {
        var s = new Settings();
        Assert.True(s.DetectWindows);
        Assert.False(s.CaptureCursor);
        Assert.Equal(20, s.MaxHistoryRecords);
        Assert.Equal(8, s.MaxHistoryAreas);
        Assert.Equal(CaptureAction.Copy, s.EnterAction);
        Assert.Equal(CaptureAction.Pin, s.MiddleClickAction);
        Assert.Equal(["rgb", "hex"], s.ColorFormats);
        Assert.Equal(100, s.PinDefaultOpacity);
        Assert.Equal(-1, s.ImageQuality);
        Assert.Equal("ScreenShotX_$yyyy-MM-dd_HH-mm-ss$.png", s.FileNameTemplate);
        Assert.Equal("~/Desktop", s.QuickSaveFolder);
        Assert.Equal("~/Pictures", s.AutoSaveFolder);
        Assert.Equal(("F1", "Mod+F1", "F3", "Shift+F3", ""),
            (s.Hotkeys.Capture, s.Hotkeys.CaptureAndCopy, s.Hotkeys.Pin, s.Hotkeys.TogglePins, s.Hotkeys.ToggleClickThrough));
    }

    [Fact]
    public void Defaults_WriteOnlyTheVersion()
    {
        Assert.Equal("{\"version\":1}", new Settings().ToJson().Replace(" ", "").Replace("\r", "").Replace("\n", ""));
    }

    [Fact]
    public void OnlyChangedValuesAreWritten_FlatAndCamelCase()
    {
        var s = new Settings { MaxHistoryAreas = 12, MiddleClickAction = CaptureAction.QuickSave };
        s.Hotkeys.Capture = "Mod+Shift+A";
        var json = Written(s);

        Assert.Equal(["version", "maxHistoryAreas", "middleClickAction", "hotkeys"], json.Select(p => p.Key));
        Assert.Equal(1, (int)json["version"]!);
        Assert.Equal(12, (int)json["maxHistoryAreas"]!);
        Assert.Equal("quickSave", (string)json["middleClickAction"]!);
        Assert.Equal("Mod+Shift+A", (string)json["hotkeys"]!["capture"]!);
        Assert.Single(json["hotkeys"]!.AsObject());
    }

    [Fact]
    public void RoundTripsEveryKindOfValue()
    {
        var s = new Settings
        {
            HotkeysEnabled = false,
            PinDefaultOpacity = 60,
            ColorFormats = ["hex"],
            QuickSaveFolder = @"D:\截图",
            FileNameTemplate = "%title%_$yyMMdd$.jpg",
            ImageQuality = 0,
        };
        s.Hotkeys.ToggleClickThrough = "Mod+Alt+T";

        var read = Settings.FromJson(s.ToJson());

        Assert.False(read.HotkeysEnabled);
        Assert.Equal(60, read.PinDefaultOpacity);
        Assert.Equal(["hex"], read.ColorFormats);
        Assert.Equal(@"D:\截图", read.QuickSaveFolder);
        Assert.Equal("%title%_$yyMMdd$.jpg", read.FileNameTemplate);
        Assert.Equal(0, read.ImageQuality);
        Assert.Equal("Mod+Alt+T", read.Hotkeys.ToggleClickThrough);
        Assert.Equal("F3", read.Hotkeys.Pin);
        Assert.Contains(@"D:\\截图", s.ToJson()); // written as it is, not as \u escapes
    }

    [Fact]
    public void WrongTypesFallBackToTheDefault_WithoutLosingTheRest()
    {
        var read = Settings.FromJson("""
            {
              "version": 1,
              "detectWindows": "no",
              "maxHistoryRecords": "many",
              "maxHistoryAreas": 2.5,
              "enterAction": "explode",
              "colorFormats": "rgb",
              "fileNameTemplate": 42,
              "hotkeys": { "capture": 7, "pin": "Mod+F3" },
              "autoSave": true
            }
            """);
        Assert.True(read.DetectWindows);
        Assert.Equal(20, read.MaxHistoryRecords);
        Assert.Equal(8, read.MaxHistoryAreas);
        Assert.Equal(CaptureAction.Copy, read.EnterAction);
        Assert.Equal(["rgb", "hex"], read.ColorFormats);
        Assert.Equal(FileNameTemplate.Default, read.FileNameTemplate);
        Assert.Equal("F1", read.Hotkeys.Capture);
        Assert.Equal("Mod+F3", read.Hotkeys.Pin);
        Assert.True(read.AutoSave);
    }

    [Theory]
    [InlineData("selectionBorderWidth", 0, 1)]
    [InlineData("selectionBorderWidth", 99, 10)]
    [InlineData("maxHistoryRecords", -5, 0)]
    [InlineData("maxHistoryRecords", 5000, 1000)]
    [InlineData("maxHistoryAreas", 0, 1)]
    [InlineData("pinDefaultOpacity", 5, 10)]
    [InlineData("pinDefaultOpacity", 150, 100)]
    [InlineData("imageQuality", -9, -1)]
    [InlineData("textPinMaxWidth", 1e12, 10000)]
    public void NumbersOutOfRangeAreClamped(string key, double value, int expected)
    {
        var read = Settings.FromJson($"{{ \"{key}\": {value.ToString(System.Globalization.CultureInfo.InvariantCulture)} }}");
        int actual = key switch
        {
            "selectionBorderWidth" => read.SelectionBorderWidth,
            "maxHistoryRecords" => read.MaxHistoryRecords,
            "maxHistoryAreas" => read.MaxHistoryAreas,
            "pinDefaultOpacity" => read.PinDefaultOpacity,
            "imageQuality" => read.ImageQuality,
            _ => read.TextPinMaxWidth,
        };
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ToleratesCommentsAndTrailingCommas()
    {
        var read = Settings.FromJson("""
            {
              // hand-edited files on Windows may carry comments
              "captureCursor": true, /* and this */
              "hotkeys": { "capture": "PrintScreen", },
            }
            """);
        Assert.True(read.CaptureCursor);
        Assert.Equal("PrintScreen", read.Hotkeys.Capture);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    [InlineData("42")]
    public void SomethingThatIsNotAnObjectCannotBeRead(string text) =>
        Assert.ThrowsAny<JsonException>(() => Settings.FromJson(text));

    [Fact]
    public void UnknownKeysSurviveARewrite()
    {
        var read = Settings.FromJson("""
            {
              "version": 1,
              "somethingFromTheFuture": { "nested": [1, 2] },
              "hotkeys": { "commandOfTheFuture": "Mod+F4", "pin": "F4" },
              "uppercaseHex": true
            }
            """);
        read.OmitHexHash = true;
        var json = Written(read);

        Assert.Equal(2, json["somethingFromTheFuture"]!["nested"]!.AsArray().Count);
        Assert.Equal("Mod+F4", (string)json["hotkeys"]!["commandOfTheFuture"]!);
        Assert.Equal("F4", (string)json["hotkeys"]!["pin"]!);
        Assert.True((bool)json["uppercaseHex"]!);
        Assert.True((bool)json["omitHexHash"]!);
        // And they stay through a copy, as the preferences window makes one.
        Assert.Equal(read.ToJson(), read.Clone().ToJson());
    }

    [Fact]
    public void AFileOfALaterVersionKeepsItsNumber()
    {
        Assert.Equal(3, (int)Written(Settings.FromJson("""{ "version": 3, "autoSave": true }""").Clone())["version"]!);
        foreach (string odd in new[] { "0", "-1", "\"x\"", "1.5" })
            Assert.Equal(1, (int)Written(Settings.FromJson($"{{ \"version\": {odd} }}"))["version"]!);
    }

    [Fact]
    public void AKeyGivenTwiceIsAFileThatCannotBeRead() =>
        Assert.Throws<JsonException>(() => Settings.FromJson("""{ "autoSave": true, "autoSave": false }"""));

    [Fact]
    public void WhatChangedBetweenTwoVersionsIsCarriedOverToAThird()
    {
        var before = Settings.FromJson("""
            { "autoSave": true, "maxHistoryAreas": 3, "hotkeys": { "pin": "F9", "future": "F7" }, "hotCorners": { "topLeft": "pin", "topRight": "quit" },
              "colorFormats": ["hex"], "goes": { "a": 1 }, "partly": { "a": 1, "b": 2 }, "stays": null }
            """);
        var after = Settings.FromJson("""
            { "maxHistoryAreas": 4, "hotkeys": { "capture": "F8", "future": "F7" }, "hotCorners": { "topLeft": "pin", "bottomLeft": "capture" },
              "colorFormats": ["rgb"], "partly": { "a": 5 }, "stays": null, "comes": { "c": 1 } }
            """);
        var third = Settings.FromJson("""
            { "autoSave": true, "uppercaseHex": true, "hotkeys": { "pin": "F9", "togglePins": "F6" }, "hotCorners": { "topLeft": "whiteboard", "topRight": "quit" },
              "goes": { "a": 1 }, "partly": { "a": 1, "b": 2, "c": 3 } }
            """);
        var result = third.WithChanges(before, after);
        var expected = Settings.FromJson("""
            { "maxHistoryAreas": 4, "uppercaseHex": true, "hotkeys": { "capture": "F8", "togglePins": "F6" }, "hotCorners": { "topLeft": "whiteboard", "bottomLeft": "capture" },
              "colorFormats": ["rgb"], "partly": { "a": 5, "c": 3 }, "comes": { "c": 1 } }
            """);
        Assert.True(JsonNode.DeepEquals(Written(expected), Written(result)), result.ToJson());
        // Nothing changed: nothing is carried over.
        Assert.Equal(third.ToJson(), third.WithChanges(before, before).ToJson());
    }

    [Fact]
    public void KnownKeysWithTheDefaultValueAreDropped()
    {
        var read = Settings.FromJson("""{ "version": 1, "detectWindows": true, "hotkeys": { "capture": "F1" } }""");
        Assert.Equal(["version"], Written(read).Select(p => p.Key));
    }
}

public class SettingsFolderTests
{
    private const string Home = @"C:\Users\someone";

    [Theory]
    [InlineData("~", Home)]
    [InlineData("~/Shots", Home + @"\Shots")]
    [InlineData(@"~\a\b", Home + @"\a\b")]
    [InlineData(@"D:\Shots", @"D:\Shots")]
    [InlineData("D:/Shots/2026", @"D:\Shots\2026")]
    public void ExpandsTheHomeFolder(string setting, string expected) =>
        Assert.Equal(expected, SettingsFolder.Resolve(setting, Home));

    [Fact]
    public void ExpandsEnvironmentVariables()
    {
        Environment.SetEnvironmentVariable("SSX_TEST_FOLDER", @"E:\x");
        Assert.Equal(@"E:\x\y", SettingsFolder.Resolve(@"%SSX_TEST_FOLDER%\y", Home));
    }

    [Fact]
    public void WellKnownFoldersGoWhereWindowsKeepsThem()
    {
        string? Known(string name) => name.Equals("Desktop", StringComparison.OrdinalIgnoreCase) ? @"D:\OneDrive\Desktop" : null;
        Assert.Equal(@"D:\OneDrive\Desktop", SettingsFolder.Resolve("~/Desktop", Home, Known));
        Assert.Equal(@"D:\OneDrive\Desktop\sub", SettingsFolder.Resolve("~/Desktop/sub", Home, Known));
        Assert.Equal(Home + @"\Music", SettingsFolder.Resolve("~/Music", Home, Known));
    }
}

public class FileNameTemplateTests
{
    private static readonly DateTime When = new(2026, 3, 4, 5, 6, 7, 89);

    [Theory]
    [InlineData(FileNameTemplate.Default, "ScreenShotX_2026-03-04_05-06-07.png")]
    [InlineData("$yy.M.d H-m-s.SSS$.jpg", "26.3.4 5-6-7.089.jpg")]
    [InlineData("shot $dd$ costs $5.bmp", "shot 04 costs $5.bmp")] // a lone $ is text
    [InlineData("$yyyy$$MM$", "202603.png")]                     // no extension: written as PNG
    [InlineData("a:b?$HH:mm$", "ab0506.png")]                    // forbidden characters go
    [InlineData("report.v2", "report.v2.png")]                  // an unknown extension is not a format
    [InlineData("  ", "ScreenShotX_2026-03-04_05-06-07.png")]
    [InlineData("Shot.JPEG", "Shot.JPEG")]
    public void Renders(string template, string expected) =>
        Assert.Equal(expected, FileNameTemplate.Render(template, When));

    [Fact]
    public void InsertsTheCleanedWindowTitle()
    {
        Assert.Equal("Notepad - ab.txt_04.png", FileNameTemplate.Render("%title%_$dd$.png", When, "Notepad - a/b.txt*"));
        Assert.Equal("_04.png", FileNameTemplate.Render("%title%_$dd$.png", When, null));
        string longTitle = new('x', 300);
        Assert.Equal(new string('x', 120) + ".png", FileNameTemplate.Render("%title%.png", When, longTitle));
    }

    [Fact]
    public void KnowsTheFormatFromTheExtension()
    {
        Assert.Equal("jpg", FileNameTemplate.ExtensionOf("a.JPG"));
        Assert.Equal("png", FileNameTemplate.ExtensionOf("a.png"));
        Assert.Null(FileNameTemplate.ExtensionOf("a.gif"));
        Assert.Null(FileNameTemplate.ExtensionOf("a"));
    }

    [Fact]
    public void CollisionsGetANumberBeforeTheExtension()
    {
        var taken = new HashSet<string> { @"C:\s\a.png", @"C:\s\a (2).png" };
        Assert.Equal(@"C:\s\a (3).png", FileNameTemplate.Unique(@"C:\s\a.png", taken.Contains));
        Assert.Equal(@"C:\s\b.png", FileNameTemplate.Unique(@"C:\s\b.png", taken.Contains));
    }

    [Fact]
    public void Pin_keys_have_their_defaults_and_round_trip()
    {
        var s = new Settings();
        Assert.Equal((20, true, false, PinBackground.PseudoTransparent, false),
            (s.PinSnapDistance, s.PinFlashOnGroupSwitch, s.PinKeepOriginalOnDrop, s.PinBackgroundMode, s.PinIgnoreHtml));
        Assert.Equal("Mod+F3", s.Hotkeys.SwitchGroup);

        var read = Settings.FromJson("""
            { "pinSnapDistance": 900, "pinFlashOnGroupSwitch": false, "pinKeepOriginalOnDrop": true,
              "pinBackgroundMode": "lightCheckerboard", "pinIgnoreHtml": true, "hotkeys": { "switchGroup": "Mod+Alt+G" } }
            """);
        Assert.Equal(200, read.PinSnapDistance);
        Assert.False(read.PinFlashOnGroupSwitch);
        Assert.True(read.PinKeepOriginalOnDrop);
        Assert.Equal(PinBackground.LightCheckerboard, read.PinBackgroundMode);
        Assert.True(read.PinIgnoreHtml);
        Assert.Equal("Mod+Alt+G", read.Hotkeys.SwitchGroup);

        var again = Settings.FromJson(read.ToJson());
        Assert.Equal(PinBackground.LightCheckerboard, again.PinBackgroundMode);
        Assert.Equal("Mod+Alt+G", again.Hotkeys.SwitchGroup);
        // An unknown mode keeps the default.
        Assert.Equal(PinBackground.PseudoTransparent, Settings.FromJson("""{ "pinBackgroundMode": "plaid" }""").PinBackgroundMode);
    }

    [Theory]
    [InlineData("wheelChangesStrokeWidth", "false")]
    [InlineData("blockWinKey", "true")]
    [InlineData("crossLinesDisabled", "true")]
    [InlineData("soundFile", "\"C:\\\\click.wav\"")]
    [InlineData("detectConservativeProcesses", "[\"a.exe\"]")]
    [InlineData("pinEdgeResize", "false")]
    [InlineData("pinDuplicateCheck", "false")]
    [InlineData("pinMultiSelectIncludesActive", "true")]
    [InlineData("pinConfirmCloseMultiple", "false")]
    [InlineData("pinConfirmDestroyMultiple", "false")]
    [InlineData("hotkeys.pasteAsImage", "\"F9\"")]
    [InlineData("hotkeys.pasteAsText", "\"F10\"")]
    public void A_setting_that_is_gone_does_nothing_and_stays_in_the_file(string key, string value)
    {
        // The other platform, or an older version going back to, may still read it (spec 05 §5.1).
        string[] path = key.Split('.');
        string file = path.Length == 1 ? $"{{ \"{key}\": {value} }}" : $"{{ \"{path[0]}\": {{ \"{path[1]}\": {value} }} }}";
        var read = Settings.FromJson(file);
        Assert.Null(read.Value(key));
        read.PinSnapDistance = 33;
        var written = JsonNode.Parse(read.ToJson())!;
        Assert.Equal(JsonNode.Parse(value)!.ToJsonString(), (path.Length == 1 ? written[key] : written[path[0]]![path[1]])!.ToJsonString());
        Assert.Equal(33, (int)written["pinSnapDistance"]!);
    }
}
