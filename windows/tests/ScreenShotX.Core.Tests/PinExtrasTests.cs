using ScreenShotX.Core;
using Xunit;

namespace ScreenShotX.Core.Tests;

public class ClipboardRulesTests
{
    private static Settings With(bool textToImage = true, bool neverPinFilePaths = true, bool ignoreHtml = false) =>
        new() { TextToImage = textToImage, NeverPinFilePaths = neverPinFilePaths, PinIgnoreHtml = ignoreHtml };

    [Fact]
    public void APictureComesFirstAndIsAlwaysPinned()
    {
        Assert.Equal(ClipboardPick.Image, ClipboardRules.Order(true, true, true, true, true, With())[0]);
        Assert.Equal([ClipboardPick.Image], ClipboardRules.Order(true, false, true, true, false, With(textToImage: false)));
    }

    [Fact]
    public void TextIsTriedFormattedFirstThenPlain()
    {
        Assert.Equal([ClipboardPick.Html, ClipboardPick.Text], ClipboardRules.Order(false, false, true, true, false, With()));
        Assert.Equal([ClipboardPick.Text], ClipboardRules.Order(false, false, true, true, false, With(ignoreHtml: true)));
    }

    [Fact]
    public void WithTextToImageOffOnlyAColourValueIsPinnedFromText()
    {
        Assert.Empty(ClipboardRules.Order(false, false, true, true, false, With(textToImage: false)));
        Assert.Equal([ClipboardPick.Color], ClipboardRules.Order(false, true, true, true, false, With(textToImage: false)));
        Assert.Equal([ClipboardPick.Color, ClipboardPick.Html, ClipboardPick.Text], ClipboardRules.Order(false, true, true, true, false, With()));
    }

    [Fact]
    public void FilesComeLast()
    {
        Assert.Equal([ClipboardPick.Text, ClipboardPick.Files], ClipboardRules.Order(false, false, false, true, true, With()));
        Assert.Equal([ClipboardPick.Files], ClipboardRules.Order(false, false, false, true, true, With(textToImage: false)));
    }

    [Fact]
    public void FilePathsArePinnedOnlyWhenTextIsAndPathsAreNotExcluded()
    {
        Assert.False(ClipboardRules.PinsFilePaths(With()));
        Assert.True(ClipboardRules.PinsFilePaths(With(neverPinFilePaths: false)));
        Assert.False(ClipboardRules.PinsFilePaths(With(textToImage: false, neverPinFilePaths: false)));
    }
}

public class PinOrientationTests
{
    // A 3×2 picture whose every pixel is different.
    private static byte[] Picture()
    {
        var pixels = new byte[3 * 2 * 4];
        for (int i = 0; i < 6; i++) pixels[i * 4] = (byte)(i + 1);
        return pixels;
    }

    private static (byte[] Pixels, int Width, int Height) Apply(PinOrientation orientation)
    {
        int w = 3, h = 2;
        return (orientation.Apply(Picture(), ref w, ref h), w, h);
    }

    [Fact]
    public void EveryStepMatchesTheSameStepOnThePixels()
    {
        // All eight orientations, each followed by each of the four operations.
        var steps = new (Func<PinOrientation, PinOrientation> Turn, Func<byte[], int, int, (byte[], int, int)> Pixels)[]
        {
            (o => o.RotatedClockwise(), (p, w, h) => (ImageOps.RotateClockwise(p, w, h), h, w)),
            (o => o.RotatedCounterClockwise(), (p, w, h) => (ImageOps.RotateCounterClockwise(p, w, h), h, w)),
            (o => o.FlippedLeftToRight(), (p, w, h) => (ImageOps.FlipHorizontal(p, w, h), w, h)),
            (o => o.FlippedTopToBottom(), (p, w, h) => (ImageOps.FlipVertical(p, w, h), w, h)),
        };
        for (int turns = 0; turns < 4; turns++)
        foreach (bool flipped in new[] { false, true })
        foreach (var step in steps)
        {
            var start = new PinOrientation(turns, flipped);
            var (pixels, w, h) = Apply(start);
            var (expected, ew, eh) = step.Pixels(pixels, w, h);
            var (actual, aw, ah) = Apply(step.Turn(start));
            Assert.Equal((ew, eh), (aw, ah));
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void TheManifestsThreeFieldsAreReadAsOneOrientation()
    {
        for (int turns = -1; turns < 5; turns++)
        foreach (bool horizontal in new[] { false, true })
        foreach (bool vertical in new[] { false, true })
        {
            int w = 3, h = 2;
            byte[] expected = ImageOps.Orient(Picture(), ref w, ref h, turns, horizontal, vertical);
            var (actual, aw, ah) = Apply(PinOrientation.From(turns, horizontal, vertical));
            Assert.Equal((w, h), (aw, ah));
            Assert.Equal(expected, actual);
        }
        Assert.True(PinOrientation.From(4, false, false).IsIdentity);
        Assert.True(PinOrientation.From(2, true, true).IsIdentity);
    }
}

public class AnimationTests
{
    private static byte[] Fill(int width, int height, byte value, byte alpha = 255)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (value, value, value, alpha);
        return pixels;
    }

    private static byte At(byte[] frame, int x, int y, int width = 4) => frame[(y * width + x) * 4];

    [Fact]
    public void DelaysTooShortToBeMeantBecomeATenthOfASecond()
    {
        Assert.Equal(100, Animation.DelayMilliseconds(0));
        Assert.Equal(100, Animation.DelayMilliseconds(1));
        Assert.Equal(20, Animation.DelayMilliseconds(2));
        Assert.Equal(500, Animation.DelayMilliseconds(50));
        Assert.Equal(60_000, Animation.DelayMilliseconds(65_535));
    }

    [Fact]
    public void APieceIsDrawnOverWhatTheFramesBeforeLeft()
    {
        var frames = Animation.Compose(4, 3,
        [
            new AnimationPiece(0, 0, 4, 3, Fill(4, 3, 10), 1),
            new AnimationPiece(1, 1, 2, 1, Fill(2, 1, 20), 0),
        ]);
        Assert.Equal(2, frames.Count);
        Assert.Equal(10, At(frames[0], 1, 1));
        Assert.Equal(20, At(frames[1], 1, 1));
        Assert.Equal(20, At(frames[1], 2, 1));
        Assert.Equal(10, At(frames[1], 0, 1));
        Assert.Equal(10, At(frames[1], 3, 2));
    }

    [Fact]
    public void TransparentPixelsOfAPieceLeaveWhatIsUnderneath()
    {
        var piece = Fill(2, 1, 20);
        piece[3] = 0;
        var frames = Animation.Compose(4, 3, [new AnimationPiece(0, 0, 4, 3, Fill(4, 3, 10), 0), new AnimationPiece(1, 1, 2, 1, piece, 0)]);
        Assert.Equal(10, At(frames[1], 1, 1));
        Assert.Equal(20, At(frames[1], 2, 1));
    }

    [Fact]
    public void DisposalToBackgroundClearsThePieceForTheNextFrame()
    {
        var frames = Animation.Compose(4, 3,
        [
            new AnimationPiece(0, 0, 4, 3, Fill(4, 3, 10), 0),
            new AnimationPiece(1, 1, 2, 1, Fill(2, 1, 20), Animation.DisposeToBackground),
            new AnimationPiece(0, 0, 1, 1, Fill(1, 1, 30), 0),
        ]);
        Assert.Equal(20, At(frames[1], 1, 1));
        Assert.Equal(0, At(frames[2], 1, 1));
        Assert.Equal(0, frames[2][(1 * 4 + 1) * 4 + 3]);
        Assert.Equal(10, At(frames[2], 3, 1));
        Assert.Equal(30, At(frames[2], 0, 0));
    }

    [Fact]
    public void DisposalToPreviousPutsBackWhatWasThere()
    {
        var frames = Animation.Compose(4, 3,
        [
            new AnimationPiece(0, 0, 4, 3, Fill(4, 3, 10), 0),
            new AnimationPiece(1, 1, 2, 1, Fill(2, 1, 20), Animation.DisposeToPrevious),
            new AnimationPiece(0, 0, 1, 1, Fill(1, 1, 30), 0),
        ]);
        Assert.Equal(20, At(frames[1], 1, 1));
        Assert.Equal(10, At(frames[2], 1, 1));
        Assert.Equal(30, At(frames[2], 0, 0));
    }

    [Fact]
    public void APieceThatReachesBeyondTheCanvasIsCut()
    {
        var frames = Animation.Compose(4, 3, [new AnimationPiece(3, 2, 3, 3, Fill(3, 3, 20), Animation.DisposeToBackground), new AnimationPiece(-1, -1, 2, 2, Fill(2, 2, 30), 0)]);
        Assert.Equal(20, At(frames[0], 3, 2));
        Assert.Equal(0, At(frames[0], 2, 2));
        Assert.Equal(30, At(frames[1], 0, 0));
        Assert.Equal(0, At(frames[1], 3, 2));
        Assert.All(frames, f => Assert.Equal(4 * 3 * 4, f.Length));
    }
}

public class PrintLayoutTests
{
    [Fact]
    public void APictureKeepsItsSizeOnPaper()
    {
        // 192 pixels at 96 to the inch are two inches: 1200 dots on a 600 dpi printer.
        Assert.Equal(new RectI(1800, 3100, 1200, 600), PrintLayout.Fit(192, 96, 96, 4800, 6800, 600, 600));
        // The same picture from a screen at 200 % is one inch wide.
        Assert.Equal(new RectI(2100, 3250, 600, 300), PrintLayout.Fit(192, 96, 192, 4800, 6800, 600, 600));
    }

    [Fact]
    public void APictureTooLargeForThePageIsMadeSmallerInProportion()
    {
        var wide = PrintLayout.Fit(1920, 1080, 96, 4800, 6800, 600, 600);
        Assert.Equal(new RectI(0, 2050, 4800, 2700), wide);
        var tall = PrintLayout.Fit(500, 4000, 96, 4800, 6800, 600, 600);
        Assert.Equal(6800, tall.Height);
        Assert.Equal(850, tall.Width);
        Assert.Equal((4800 - 850) / 2, tall.X);
    }

    [Fact]
    public void APrinterWithDifferentResolutionsAcrossAndDownKeepsTheShape()
    {
        Assert.Equal(new RectI(900, 1350, 600, 300), PrintLayout.Fit(96, 96, 96, 2400, 3000, 600, 300));
    }

    [Fact]
    public void NothingIsPlacedWithoutAPictureOrAPage()
    {
        Assert.True(PrintLayout.Fit(0, 10, 96, 100, 100, 300, 300).IsEmpty);
        Assert.True(PrintLayout.Fit(10, 10, 96, 0, 100, 300, 300).IsEmpty);
        // Without a known resolution the picture counts as 96 pixels to the inch.
    }
}

public class PinManifestExtrasTests
{
    [Fact]
    public void AGroupIsMovedWithinTheList()
    {
        var manifest = new PinManifest { Groups = ["A", "B", "C"], CurrentGroup = "B" };
        Assert.Equal(GroupError.None, manifest.MoveGroup("C", 0));
        Assert.Equal(["C", "A", "B"], manifest.Groups);
        Assert.Equal(GroupError.None, manifest.MoveGroup("C", 99));
        Assert.Equal(["A", "B", "C"], manifest.Groups);
        Assert.Equal(GroupError.None, manifest.MoveGroup("A", -5));
        Assert.Equal(["A", "B", "C"], manifest.Groups);
        Assert.Equal(GroupError.Unknown, manifest.MoveGroup("Z", 0));
        Assert.Equal("B", manifest.CurrentGroup);
    }

    [Fact]
    public void TheOrderOfTheGroupsSurvivesTheFile()
    {
        var manifest = new PinManifest { Groups = ["A", "B", "C"], CurrentGroup = "A" };
        manifest.MoveGroup("C", 0);
        var read = PinManifest.FromJson(manifest.ToJson());
        Assert.Equal(["C", "A", "B"], read.Groups);
        Assert.Equal("B", new PinManifest { Groups = [.. read.Groups], CurrentGroup = "A" }.NextGroup);
    }

    [Fact]
    public void TheAnimationFileAndTheDesktopAreWrittenOnlyWhenSet()
    {
        var still = new PinRecord { Id = "a", ImageFile = "a.png", BaseWidth = 10, BaseHeight = 10 };
        var desktop = Guid.Parse("eabefb7a-eee8-44a9-a745-2e9033b706e4");
        var moving = new PinRecord { Id = "b", ImageFile = "b.png", BaseWidth = 10, BaseHeight = 10, AnimationFile = "b.gif", Desktop = desktop };
        var manifest = new PinManifest();
        manifest.Pins.AddRange([still, moving]);
        string json = manifest.ToJson();
        Assert.Equal(1, json.Split("animationFile").Length - 1);
        Assert.Equal(1, json.Split("\"desktop\"").Length - 1);
        Assert.Contains("EABEFB7A-EEE8-44A9-A745-2E9033B706E4", json);

        var read = PinManifest.FromJson(json);
        Assert.Null(read.Pins[0].AnimationFile);
        Assert.Null(read.Pins[0].Desktop);
        Assert.Equal("b.gif", read.Pins[1].AnimationFile);
        Assert.Equal(desktop, read.Pins[1].Desktop);
    }

    [Theory]
    [InlineData(@"..\\elsewhere.gif")]
    [InlineData("sub/dir.gif")]
    [InlineData("C:evil.gif")]
    [InlineData("..")]
    [InlineData("")]
    public void AnAnimationFileThatIsNotAPlainNameIsIgnored(string name)
    {
        string json = $$"""
            { "version": 1, "pins": [ { "id": "a", "imageFile": "a.png", "origin": [0, 0],
              "baseSize": [10, 10], "animationFile": "{{name.Replace("\\", "\\\\")}}", "desktop": "not a desktop" } ] }
            """;
        var read = PinManifest.FromJson(json);
        Assert.Single(read.Pins);
        Assert.Null(read.Pins[0].AnimationFile);
        Assert.Null(read.Pins[0].Desktop);
    }
}

public class PinCommandExtrasTests
{
    private const string Base = @"C:\Users\me";

    [Fact]
    public void TheNewGroupActionsAreParsed()
    {
        Assert.Equal(GroupAction.Previous, Assert.IsType<GroupCommand>(CommandLine.Parse(["group", "previous"], Base, out _)!.Command).Action);
        Assert.Equal(GroupAction.Manager, Assert.IsType<GroupCommand>(CommandLine.Parse(["group", "manager"], Base, out _)!.Command).Action);
        Assert.Null(CommandLine.Parse(["group", "previous", "extra"], Base, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ThePasteCommandsAreParsed()
    {
        Assert.True(Assert.IsType<PasteConvertedCommand>(CommandLine.Parse(["paste-as-image"], Base, out _)!.Command).AsImage);
        Assert.False(Assert.IsType<PasteConvertedCommand>(CommandLine.Parse(["paste-as-text"], Base, out _)!.Command).AsImage);
        Assert.Null(CommandLine.Parse(["paste-as-text", "now"], Base, out string? error));
        Assert.NotNull(error);
    }

    [Fact]
    public void ThePasteHotkeysAreNotSetByDefaultAndAreKeptInTheFile()
    {
        var defaults = new Settings();
        Assert.Equal("", defaults.Hotkeys.PasteAsImage);
        Assert.Equal("", defaults.Hotkeys.PasteAsText);
        var read = Settings.FromJson("""{ "version": 1, "hotkeys": { "pasteAsImage": "Mod+Alt+V", "pasteAsText": "Mod+Shift+V" } }""");
        Assert.Equal("Mod+Alt+V", read.Hotkeys.PasteAsImage);
        Assert.Equal("Mod+Shift+V", read.Hotkeys.PasteAsText);
        Assert.Equal("Mod+Alt+V", (string)read.Value("hotkeys.pasteAsImage")!);
        var changed = read.With(new Dictionary<string, System.Text.Json.Nodes.JsonNode?> { ["hotkeys.pasteAsText"] = "F9" });
        Assert.Equal("F9", changed.Hotkeys.PasteAsText);
        Assert.Equal("Mod+Alt+V", changed.Hotkeys.PasteAsImage);
    }
}
