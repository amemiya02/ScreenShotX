using ScreenShotX.Core;
using Xunit;

namespace ScreenShotX.Core.Tests;

public class CaptureExtrasTests
{
    // ---- Colour formats (spec 01 §1.6) ----

    [Theory]
    [InlineData(0xFF0000u, "rgb", "255, 0, 0")]
    [InlineData(0x1E88E5u, "hex", "#1e88e5")]
    [InlineData(0xFF0000u, "hsv", "hsv(0, 100, 100)")]
    [InlineData(0x00FF00u, "hsl", "hsl(120, 100, 50)")]
    [InlineData(0x0000FFu, "hsv", "hsv(240, 100, 100)")]
    [InlineData(0x808080u, "hsl", "hsl(0, 0, 50)")]
    [InlineData(0xFFFFFFu, "hsi", "hsi(0, 0, 100)")]
    [InlineData(0xFF0000u, "hsi", "hsi(0, 100, 33)")]
    [InlineData(0x336699u, "hsv", "hsv(210, 67, 60)")]
    [InlineData(0x336699u, "hsl", "hsl(210, 50, 40)")]
    [InlineData(0x000000u, "hsi", "hsi(0, 0, 0)")]
    [InlineData(0x123456u, "nonsense", "18, 52, 86")]
    public void ColoursAreFormatted(uint rgb, string format, string expected) =>
        Assert.Equal(expected, ColorFormats.Format(rgb, format));

    [Fact]
    public void HexFollowsTheCaseAndHashSettings()
    {
        Assert.Equal("#1E88E5", ColorFormats.Format(0x1E88E5, "hex", uppercaseHex: true));
        Assert.Equal("1e88e5", ColorFormats.Format(0x1E88E5, "hex", omitHash: true));
    }

    [Fact]
    public void OnlyKnownFormatsAreOffered_EachOnce_AndNeverNone()
    {
        Assert.Equal(["hex", "hsl"], ColorFormats.Usable([" HEX ", "cmyk", "hsl", "hex"]));
        Assert.Equal(["rgb"], ColorFormats.Usable(["cmyk"]));
        Assert.Equal(["rgb"], ColorFormats.Usable([]));
    }

    // ---- Printing (spec 04 §4.7) ----

    [Fact]
    public void ASmallPictureIsPrintedAtItsNaturalSizeInTheMiddle()
    {
        // 192×96 pixels from a 200 % screen are one inch by half an inch: 600×300 dots at 600 dpi.
        var place = PrintLayout.Fit(192, 96, 192, 4800, 6600, 600, 600);
        Assert.Equal(new RectI(2100, 3150, 600, 300), place);
    }

    [Fact]
    public void ALargePictureIsShrunkToThePage_KeepingItsProportions()
    {
        var place = PrintLayout.Fit(3840, 2160, 96, 4800, 6600, 600, 600);
        Assert.Equal(4800, place.Width);
        Assert.Equal(2700, place.Height);
        Assert.Equal(0, place.X);
        Assert.Equal((6600 - 2700) / 2, place.Y);
    }

    [Fact]
    public void ATallPictureIsLimitedByThePageHeight()
    {
        var place = PrintLayout.Fit(1000, 4000, 96, 4800, 6600, 600, 600);
        Assert.Equal(6600, place.Height);
        Assert.Equal(1650, place.Width);
        Assert.Equal((4800 - 1650) / 2, place.X);
    }

    [Fact]
    public void PrintersWithUnequalResolutionKeepThePictureInProportion()
    {
        // Twice as many dots across as down: the same inches need twice the dots across.
        var place = PrintLayout.Fit(96, 96, 96, 2000, 1000, 600, 300);
        Assert.Equal((600, 300), (place.Width, place.Height));
    }

    [Fact]
    public void NothingToPrintOnGivesNoPlace()
    {
        Assert.True(PrintLayout.Fit(100, 100, 96, 0, 500, 600, 600).IsEmpty);
        Assert.True(PrintLayout.Fit(0, 100, 96, 500, 500, 600, 600).IsEmpty);
    }

    // ---- Text recognition (spec 01 §1.10) ----

    [Fact]
    public void RecognizedLinesAreJoined_WithoutEmptyOnes()
    {
        Assert.Equal("Hello world\nSecond line", OcrText.Join(["Hello world", "  ", "Second line "]));
        Assert.Equal("", OcrText.Join([]));
        Assert.Equal("", OcrText.Join([" ", ""]));
    }

    [Fact]
    public void Codes_follow_the_text_without_repeating_what_is_there()
    {
        Assert.Equal("Scan me\nhttps://example.com", OcrText.WithCodes("Scan me", ["https://example.com"]));
        Assert.Equal("Scan me\nhttps://example.com", OcrText.WithCodes("Scan me\nhttps://example.com", ["https://example.com"]));
        Assert.Equal("a\nb", OcrText.WithCodes("", ["a", "b", "a"]));
        Assert.Equal("Scan me", OcrText.WithCodes("Scan me", []));
        Assert.Equal("", OcrText.WithCodes("", []));
    }

    [Fact]
    public void SpacesBetweenChineseCharactersAreTakenOut_ButNotBetweenWords()
    {
        Assert.Equal("截图工具", OcrText.Clean("截 图 工 具"));
        Assert.Equal("使用 ScreenShotX 截图", OcrText.Clean("使 用 ScreenShotX 截 图"));
        Assert.Equal("你好，世界。", OcrText.Clean("你 好 ， 世 界 。"));
        Assert.Equal("two words", OcrText.Clean("two  words"));
        Assert.Equal("한국어", OcrText.Clean("한 국 어"));
        Assert.Equal("ひらがな", OcrText.Clean("ひ ら が な"));
    }

    // ---- Typed size (spec 01 §1.4) ----

    [Theory]
    [InlineData("800 × 600", 800, 600)]
    [InlineData("800x600", 800, 600)]
    [InlineData(" 1920 * 1080 px ", 1920, 1080)]
    [InlineData("640,480", 640, 480)]
    [InlineData("320 240", 320, 240)]
    [InlineData("100px X 50px", 100, 50)]
    public void SizesAreRead(string text, int width, int height)
    {
        Assert.True(RegionSize.TryParse(text, out int w, out int h));
        Assert.Equal((width, height), (w, h));
    }

    [Theory]
    [InlineData("")]
    [InlineData("800")]
    [InlineData("800 × 600 × 2")]
    [InlineData("0 × 600")]
    [InlineData("-5 × 600")]
    [InlineData("wide × tall")]
    [InlineData("1.5 × 2")]
    [InlineData("999999 × 5")]
    [InlineData(null)]
    public void OtherTextIsNotASize(string? text) => Assert.False(RegionSize.TryParse(text, out _, out _));

    // ---- Stroke smoothing (spec 02 §2.2) ----

    [Fact]
    public void ThinningDropsJitter_ButKeepsTheEnds()
    {
        PointF2[] stroke = [new(0, 0), new(0.5f, 0), new(1, 0), new(5, 0), new(5.5f, 0), new(6, 0)];
        Assert.Equal([new(0, 0), new(5, 0), new(6, 0)], StrokeSmoothing.Thin(stroke, 2));
        Assert.Same(stroke, StrokeSmoothing.Thin(stroke, 0));
        PointF2[] two = [new(0, 0), new(0.1f, 0)];
        Assert.Same(two, StrokeSmoothing.Thin(two, 5));
    }

    [Fact]
    public void TheCurveStartsAndEndsOnTheStroke_AndMeetsHalfwayBetweenPoints()
    {
        PointF2[] stroke = [new(0, 0), new(10, 0), new(10, 10), new(20, 10)];
        var curve = StrokeSmoothing.Curve(stroke);
        Assert.Equal(2, curve.Count);
        Assert.Equal((new PointF2(10, 0), new PointF2(10, 5)), curve[0]);
        // The last piece ends on the last point itself.
        Assert.Equal((new PointF2(10, 10), new PointF2(20, 10)), curve[1]);
        Assert.Single(StrokeSmoothing.Curve([new(0, 0), new(4, 4)]));
        Assert.Empty(StrokeSmoothing.Curve([new(0, 0)]));
    }

    // ---- Element steps (spec 01 §1.5) ----

    [Fact]
    public void TheChainRunsFromTheWindowDown_WithoutRepeatsOrStrangers()
    {
        var window = new RectI(0, 0, 800, 600);
        var chain = ElementSteps.Chain(window, [new RectI(0, 0, 800, 600), new RectI(100, 100, 400, 300), new RectI(900, 0, 50, 50), new RectI(150, 150, 50, 20)],
            new PointI(160, 160), new RectI(0, 0, 1920, 1080));
        Assert.Equal([window, new RectI(100, 100, 400, 300), new RectI(150, 150, 50, 20)], chain);
    }

    [Fact]
    public void ElementsAreCutToTheLimit()
    {
        var chain = ElementSteps.Chain(null, [new RectI(-50, -50, 300, 300)], new PointI(10, 10), new RectI(0, 0, 100, 100));
        Assert.Equal([new RectI(0, 0, 100, 100)], chain);
    }

    [Fact]
    public void TheWheelGoesToTheParentAndBack_AndStopsAtTheEnds()
    {
        RectI window = new(0, 0, 800, 600), panel = new(100, 100, 400, 300), button = new(150, 150, 50, 20);
        RectI[] chain = [window, panel, button];
        Assert.Equal(panel, ElementSteps.Step(chain, button, 1));
        Assert.Equal(window, ElementSteps.Step(chain, panel, 1));
        Assert.Equal(window, ElementSteps.Step(chain, window, 1));
        Assert.Equal(panel, ElementSteps.Step(chain, window, -1));
        Assert.Equal(button, ElementSteps.Step(chain, button, -1));
        Assert.Equal(window, ElementSteps.Step(chain, button, 5));
        // Something not in the chain counts as the smallest element.
        Assert.Equal(panel, ElementSteps.Step(chain, new RectI(1, 2, 3, 4), 1));
        Assert.Equal(panel, ElementSteps.Step(chain, null, 1));
        Assert.Null(ElementSteps.Step([], button, 1));
    }

    // ---- Windows key (spec 05 §5.1) ----

    [Fact]
    public void TheGuardAsksForAMaskOncePerPressOfTheWindowsKey()
    {
        var guard = new WinKeyGuard();
        Assert.False(guard.OnKey(isWindowsKey: false, down: true));
        Assert.True(guard.OnKey(true, true));
        // Auto-repeat while it is held.
        Assert.False(guard.OnKey(true, true));
        Assert.False(guard.OnKey(false, true));
        Assert.False(guard.OnKey(true, false));
        Assert.True(guard.OnKey(true, true));
    }

    // ---- Tooltip placement (spec 02 §2.7) ----

    [Fact]
    public void TheLabelSitsUnderTheBar_OrAboveItWhenThereIsNoRoom_AndStaysOnScreen()
    {
        var screen = new RectI(0, 0, 1000, 800);
        var bar = new RectI(100, 100, 400, 60);
        Assert.Equal(new RectI(90, 166, 80, 20), TooltipPlacement.Place(new RectI(115, 104, 30, 30), bar, 80, 20, 6, screen));
        var low = new RectI(100, 730, 400, 60);
        Assert.Equal(730 - 6 - 20, TooltipPlacement.Place(new RectI(115, 734, 30, 30), low, 80, 20, 6, screen).Y);
        var left = new RectI(0, 100, 400, 60);
        Assert.Equal(0, TooltipPlacement.Place(new RectI(4, 104, 30, 30), left, 200, 20, 6, screen).X);
    }

    // ---- Program lists (spec 05 §5.1) ----

    [Fact]
    public void ProgramsAreMatchedByFileName_WhateverTheCaseOrTheExtension()
    {
        string[] list = ["Notepad.exe", "code", @"C:\Tools\Viewer.EXE"];
        Assert.True(ProcessList.Contains(list, "notepad.exe"));
        Assert.True(ProcessList.Contains(list, "NOTEPAD"));
        Assert.True(ProcessList.Contains(list, "Code.exe"));
        Assert.True(ProcessList.Contains(list, "viewer.exe"));
        Assert.False(ProcessList.Contains(list, "notepad2.exe"));
        Assert.False(ProcessList.Contains(list, null));
        Assert.False(ProcessList.Contains([], "notepad.exe"));
    }
}
