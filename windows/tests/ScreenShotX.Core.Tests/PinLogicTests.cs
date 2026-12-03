using System.Text.Json.Nodes;
using ScreenShotX.Core;

namespace ScreenShotX.Core.Tests;

public class ColorTextTests
{
    [Theory]
    [InlineData("#2D7FF9", 0x2D7FF9u)]
    [InlineData(" #fff ", 0xFFFFFFu)]
    [InlineData("255, 128, 0", 0xFF8000u)]
    [InlineData("12 34 56", 0x0C2238u)]
    [InlineData("rgb(1,2,3)", 0x010203u)]
    [InlineData("1.0, 0.5, 0.0", 0xFF8000u)]
    public void RecognisesColours(string text, uint expected)
    {
        Assert.True(ColorText.TryParse(text, out uint rgb));
        Assert.Equal(expected, rgb);
    }

    [Theory]
    [InlineData("")]
    [InlineData("hello")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("256, 0, 0")]
    [InlineData("1, 2")]
    [InlineData("1, 2, 3, 4")]
    [InlineData("1.5, 0.2, 0.2")]
    [InlineData("0.5, 1, 0")]          // mixed notations
    [InlineData("call 12 34 56 now")]  // ordinary text containing numbers
    [InlineData("-1, 2, 3")]
    public void LeavesOrdinaryTextAlone(string text) => Assert.False(ColorText.TryParse(text, out _));
}

public class SnappingTests
{
    [Fact]
    public void SnapsToANearbyEdge()
    {
        var other = new RectI(500, 100, 200, 200);
        // Right edge at 495, five pixels short of the other's left edge.
        var moved = Snapping.Snap(new RectI(395, 150, 100, 100), [other], 20);
        Assert.Equal(new PointI(400, 150), moved);
    }

    [Fact]
    public void AlignsTopsWhenSideBySide()
    {
        var other = new RectI(500, 100, 200, 200);
        var moved = Snapping.Snap(new RectI(400, 108, 100, 100), [other], 20);
        Assert.Equal(new PointI(400, 100), moved);
    }

    [Fact]
    public void LeavesFarRectanglesAlone()
    {
        var other = new RectI(500, 100, 200, 200);
        var moving = new RectI(100, 600, 100, 100);
        Assert.Equal(new PointI(100, 600), Snapping.Snap(moving, [other], 20));
    }

    [Fact]
    public void DoesNotSnapToAnEdgeThatIsFarAwayAlongIt()
    {
        // Lined up horizontally with the other's left edge, but 500 pixels below it.
        var other = new RectI(500, 100, 200, 200);
        var moving = new RectI(395, 800, 100, 100);
        Assert.Equal(new PointI(395, 800), Snapping.Snap(moving, [other], 20));
    }

    [Fact]
    public void PicksTheClosestOfSeveralEdges()
    {
        RectI[] others = [new(500, 0, 100, 400), new(497, 0, 100, 400)];
        var moved = Snapping.Snap(new RectI(390, 100, 100, 100), others, 20);
        Assert.Equal(397, moved.X);
    }
}

public class PinManifestTests
{
    private const string Id = "6F9619FF-8B86-D011-B42D-00C04FC964FF";

    [Fact]
    public void WritesTheSharedShape()
    {
        var manifest = new PinManifest { AllHidden = true };
        manifest.Pins.Add(new PinRecord
        {
            Id = Id, Kind = PinKind.Text, ImageFile = Id + ".png", Origin = new PointI(-10, 20),
            BaseWidth = 400, BaseHeight = 300, Zoom = 1.5, Opacity = 60, SourceText = "原文",
        });
        var json = JsonNode.Parse(manifest.ToJson())!.AsObject();

        Assert.Equal(["version", "currentGroup", "groups", "allHidden", "pins"], json.Select(p => p.Key));
        Assert.Equal(1, (int)json["version"]!);
        Assert.Equal("Default", (string)json["currentGroup"]!);
        Assert.Equal("Default", (string)json["groups"]![0]!);
        var pin = json["pins"]![0]!.AsObject();
        Assert.Equal(["id", "kind", "imageFile", "origin", "baseSize", "zoom", "opacity", "quarterTurns", "flippedHorizontally",
            "flippedVertically", "shadow", "smoothScaling", "clickThrough", "thumbnail", "sourceText", "group"], pin.Select(p => p.Key));
        Assert.Equal("text", (string)pin["kind"]!);
        Assert.Equal(-10, (int)pin["origin"]![0]!);
        Assert.Equal(300, (int)pin["baseSize"]![1]!);
        Assert.Equal(60, (int)pin["opacity"]!);
        Assert.Contains("原文", manifest.ToJson());
    }

    [Fact]
    public void RoundTrips()
    {
        var manifest = new PinManifest();
        manifest.Pins.Add(new PinRecord
        {
            Id = Id, Kind = PinKind.Color, ImageFile = Id + ".png", Origin = new PointI(-10, 20), BaseWidth = 4, BaseHeight = 3,
            Zoom = 0.5, Opacity = 80, ClickThrough = true, Thumbnail = true, Shadow = false, SourceText = "#fff",
        });

        var pin = Assert.Single(PinManifest.FromJson(manifest.ToJson()).Pins);

        Assert.Equal((Id, PinKind.Color, Id + ".png", new PointI(-10, 20), 4, 3, 0.5, 80, true, true, false, "#fff"),
            (pin.Id, pin.Kind, pin.ImageFile, pin.Origin, pin.BaseWidth, pin.BaseHeight, pin.Zoom, pin.Opacity, pin.ClickThrough, pin.Thumbnail, pin.Shadow, pin.SourceText));
        Assert.Equal(PinManifest.DefaultGroup, pin.Group);
    }

    [Fact]
    public void NewIdsAreUpperCaseUuids()
    {
        string id = PinRecord.NewId();
        Assert.True(Guid.TryParseExact(id, "D", out _));
        Assert.Equal(id.ToUpperInvariant(), id);
    }

    [Fact]
    public void OnlyIdImageOriginAndSizeAreRequired_ABadEntryIsSkipped()
    {
        var read = PinManifest.FromJson("""
            {
              "version": 1,
              "pins": [
                { "id": "a", "imageFile": "a.png", "origin": [1.6, 2], "baseSize": [10, 20], "somethingNew": true },
                { "id": "no-image", "origin": [0, 0], "baseSize": [1, 1] },
                { "id": "no-origin", "imageFile": "x.png", "baseSize": [1, 1] },
                { "id": "bad-size", "imageFile": "x.png", "origin": [0, 0], "baseSize": [0, 1] },
                { "id": "escape", "imageFile": "..\\..\\secret.png", "origin": [0, 0], "baseSize": [1, 1] },
                null,
                42,
                { "id": "b", "imageFile": "b.png", "origin": [0, 0], "baseSize": [5, 5],
                  "kind": "sticker", "zoom": "big", "opacity": 3, "quarterTurns": -1, "shadow": "yes", "group": "Work" }
              ]
            }
            """);
        Assert.Equal(["a", "b"], read.Pins.Select(p => p.Id));
        var a = read.Pins[0];
        Assert.Equal((new PointI(2, 2), PinKind.Image, 1.0, 100, true, null), (a.Origin, a.Kind, a.Zoom, a.Opacity, a.SmoothScaling, a.SourceText));
        var b = read.Pins[1];
        Assert.Equal((PinKind.Image, 1.0, 10, 3, true, "Work"), (b.Kind, b.Zoom, b.Opacity, b.QuarterTurns, b.Shadow, b.Group));
        Assert.True(b.IsOriented);
    }

    [Fact]
    public void KeepsTheGroups()
    {
        var read = PinManifest.FromJson("""{ "currentGroup": "Work", "groups": ["Default", "Work"], "pins": [] }""");
        Assert.Equal("Work", read.CurrentGroup);
        Assert.Equal(["Default", "Work"], read.Groups);
        Assert.Equal(["Default", "Work"], PinManifest.FromJson(read.ToJson()).Groups);
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[]")]
    [InlineData("""{ "version": 1 }""")]
    [InlineData("""{ "pins": {} }""")]
    public void SomethingThatIsNotAManifestCannotBeRead(string text) =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => PinManifest.FromJson(text));
}
