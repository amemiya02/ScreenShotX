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
                { "id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "imageFile": "a.png", "origin": [1.6, 2], "baseSize": [10, 20], "somethingNew": true },
                { "id": "no-image", "origin": [0, 0], "baseSize": [1, 1] },
                { "id": "no-origin", "imageFile": "x.png", "baseSize": [1, 1] },
                { "id": "bad-size", "imageFile": "x.png", "origin": [0, 0], "baseSize": [0, 1] },
                { "id": "escape", "imageFile": "..\\..\\secret.png", "origin": [0, 0], "baseSize": [1, 1] },
                null,
                42,
                { "id": "7f9619ff-8b86-d011-b42d-00c04fc964ff", "imageFile": "b.png", "origin": [0, 0], "baseSize": [5, 5],
                  "kind": "sticker", "zoom": "big", "opacity": 3, "quarterTurns": -1, "shadow": "yes", "group": "Work" }
              ]
            }
            """);
        Assert.Equal([Id, "7F9619FF-8B86-D011-B42D-00C04FC964FF"], read.Pins.Select(p => p.Id));
        var a = read.Pins[0];
        Assert.Equal((new PointI(2, 2), PinKind.Image, 1.0, 100, true, null), (a.Origin, a.Kind, a.Zoom, a.Opacity, a.SmoothScaling, a.SourceText));
        var b = read.Pins[1];
        Assert.Equal((PinKind.Image, 1.0, 10, 3, true, "Work"), (b.Kind, b.Zoom, b.Opacity, b.QuarterTurns, b.Shadow, b.Group));
        Assert.True(b.IsOriented);
    }

    [Theory]
    [InlineData(@"C:\\Users\\someone\\cat")]
    [InlineData("../../cat")]
    [InlineData("a")]
    public void AnIdThatIsNotAUuidIsReplaced_ThePinStays(string id)
    {
        // Files are named after the id, so it must never lead out of the pins folder.
        var read = PinManifest.FromJson($$"""{ "pins": [ { "id": "{{id}}", "imageFile": "a.png", "origin": [0, 0], "baseSize": [1, 1] } ] }""");
        var pin = Assert.Single(read.Pins);
        Assert.True(Guid.TryParseExact(pin.Id, "D", out _), pin.Id);
        Assert.Equal("a.png", pin.ImageFile);
    }

    [Fact]
    public void OneEntryThatThrowsDoesNotTakeTheOthersAlong_AndNoIdIsUsedTwice()
    {
        const string good = """{ "id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "imageFile": "a.png", "origin": [0, 0], "baseSize": [1, 1] }""";
        var read = PinManifest.FromJson("""{ "pins": [ { "id": "x", "id": "y" }, { "id": "\ud800" }, """ + good + ", " + good + " ] }");
        Assert.Equal(2, read.Skipped);
        Assert.Equal(2, read.Pins.Count);
        Assert.Equal(Id, read.Pins[0].Id);
        Assert.NotEqual(Id, read.Pins[1].Id);
    }

    [Fact]
    public void APinWhoseFileCouldNotBeWrittenIsListedAsItWasBefore()
    {
        PinRecord Pin(string id, string file, string group = "Default") => new() { Id = id, ImageFile = file, BaseWidth = 1, BaseHeight = 1, Group = group };
        var before = new PinManifest { Pins = [Pin("1", "1.png"), Pin("2", "2.png")] };
        var now = new PinManifest { Groups = ["Work"], CurrentGroup = "Work", Pins = [Pin("1", "1-new.png", "Work"), Pin("2", "2-new.png"), Pin("3", "3.png")] };

        var held = now.Without(new HashSet<string> { "1-new.png", "3.png" }, before);
        // The turned picture is not there, so the pin keeps the old one; the new pin cannot come back yet.
        Assert.Equal([("1", "1.png", "Work"), ("2", "2-new.png", "Default")], held.Pins.Select(p => (p.Id, p.ImageFile, p.Group)));
        Assert.Equal("Work", held.CurrentGroup);
    }

    [Theory]
    [InlineData("6F9619FF-8B86-D011-B42D-00C04FC964FF.png", true)]
    [InlineData("6f9619ff-8b86-d011-b42d-00c04fc964ff-1A2B3C4D.GIF", true)]
    [InlineData("~ssx0123456789ab.tmp", true)]
    [InlineData("holiday.png", false)]
    [InlineData("manifest.json", false)]
    [InlineData("6F9619FF-8B86-D011-B42D-00C04FC964FF.txt", false)]
    public void OnlyFilesNamedLikeOursAreOurs(string name, bool ours) => Assert.Equal(ours, PinRecord.IsPinFile(name));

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

public class PinGroupTests
{
    private static PinRecord Pin(string group) => new() { ImageFile = "a.png", BaseWidth = 4, BaseHeight = 4, Group = group };

    [Fact]
    public void Groups_are_added_once_and_names_are_trimmed()
    {
        var m = new PinManifest();
        Assert.Equal(GroupError.None, m.AddGroup("  Work "));
        Assert.Equal(["Default", "Work"], m.Groups);
        Assert.Equal(GroupError.Duplicate, m.AddGroup("Work"));
        Assert.Equal(GroupError.EmptyName, m.AddGroup("   "));
    }

    [Fact]
    public void Next_group_wraps_around()
    {
        var m = new PinManifest { Groups = ["A", "B", "C"], CurrentGroup = "B" };
        Assert.Equal("C", m.NextGroup);
        m.CurrentGroup = "C";
        Assert.Equal("A", m.NextGroup);
        m.CurrentGroup = "gone";
        Assert.Equal("A", m.NextGroup);
    }

    [Fact]
    public void Removing_the_current_group_moves_on_and_drops_its_pins()
    {
        var m = new PinManifest { Groups = ["A", "B", "C"], CurrentGroup = "B" };
        m.Pins.AddRange([Pin("A"), Pin("B"), Pin("B")]);
        Assert.Equal(GroupError.None, m.RemoveGroup("B"));
        Assert.Equal(["A", "C"], m.Groups);
        Assert.Equal("C", m.CurrentGroup);
        Assert.Equal("A", Assert.Single(m.Pins).Group);
        Assert.Equal(GroupError.Unknown, m.RemoveGroup("B"));
    }

    [Fact]
    public void The_last_group_cannot_be_removed()
    {
        var m = new PinManifest();
        Assert.Equal(GroupError.LastGroup, m.RemoveGroup("Default"));
        Assert.Equal(["Default"], m.Groups);
    }

    [Fact]
    public void Renaming_follows_through_to_the_current_group_and_the_pins()
    {
        var m = new PinManifest { Groups = ["A", "B"], CurrentGroup = "A" };
        m.Pins.AddRange([Pin("A"), Pin("B")]);
        Assert.Equal(GroupError.Duplicate, m.RenameGroup("A", "B"));
        Assert.Equal(GroupError.EmptyName, m.RenameGroup("A", " "));
        Assert.Equal(GroupError.Unknown, m.RenameGroup("X", "Y"));
        Assert.Equal(GroupError.None, m.RenameGroup("A", " Home "));
        Assert.Equal(["Home", "B"], m.Groups);
        Assert.Equal("Home", m.CurrentGroup);
        Assert.Equal(["Home", "B"], m.Pins.Select(p => p.Group));
    }

    [Fact]
    public void Repair_lists_every_group_in_use()
    {
        var m = new PinManifest { Groups = ["A"], CurrentGroup = "Lost" };
        m.Pins.Add(Pin("Other"));
        m.RepairGroups();
        // The current group is added like any other, and stays the current one (spec 03 §3.10).
        Assert.Equal(["A", "Lost", "Other"], m.Groups);
        Assert.Equal("Lost", m.CurrentGroup);
    }

    [Fact]
    public void Groups_and_new_keys_survive_a_round_trip()
    {
        var m = new PinManifest { Groups = ["Default", "Work"], CurrentGroup = "Work" };
        m.Pins.Add(Pin("Work") with { Thumbnail = true, ThumbnailAnchor = new PointI(30, 40), Background = PinBackground.DarkCheckerboard });
        m.Pins.Add(Pin("Default"));
        string json = m.ToJson();
        Assert.Contains("\"thumbnailAnchor\"", json);
        Assert.Contains("\"backgroundMode\": \"darkCheckerboard\"", json);

        var read = PinManifest.FromJson(json);
        Assert.Equal("Work", read.CurrentGroup);
        Assert.Equal(new PointI(30, 40), read.Pins[0].ThumbnailAnchor);
        Assert.Equal(PinBackground.DarkCheckerboard, read.Pins[0].Background);
        // Not written for a pin that is not a thumbnail, nor when no mode was chosen.
        Assert.Null(read.Pins[1].ThumbnailAnchor);
        Assert.Null(read.Pins[1].Background);
        Assert.DoesNotContain("backgroundMode", read.Pins[1].ToJson().ToJsonString());
    }

    [Fact]
    public void A_manifest_as_macos_writes_it_is_read()
    {
        var read = PinManifest.FromJson("""
            { "version": 1, "allHidden": false, "currentGroup": "Work", "groups": ["Default", "Work"],
              "pins": [ { "id": "6F9619FF-8B86-D011-B42D-00C04FC964FF", "kind": "image", "imageFile": "a.png",
                          "origin": [10.5, 20], "baseSize": [40, 30], "zoom": 1, "opacity": 100, "quarterTurns": 0,
                          "flippedHorizontally": false, "flippedVertically": false, "shadow": true, "smoothScaling": true,
                          "clickThrough": false, "group": "Work", "thumbnail": true, "thumbnailAnchor": [12.4, 7.6] } ] }
            """);
        var pin = Assert.Single(read.Pins);
        Assert.Equal("Work", pin.Group);
        Assert.Equal(new PointI(12, 8), pin.ThumbnailAnchor);
    }
}

public class PinPlacementTests
{
    private static readonly RectI Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void A_pin_with_enough_showing_is_reachable()
    {
        Assert.True(PinPlacement.IsReachable(new RectI(100, 100, 300, 200), [Screen], 24));
        Assert.True(PinPlacement.IsReachable(new RectI(1896, 1056, 300, 200), [Screen], 24));
    }

    [Fact]
    public void A_sliver_or_nothing_is_not()
    {
        Assert.False(PinPlacement.IsReachable(new RectI(1900, 100, 300, 200), [Screen], 24));
        Assert.False(PinPlacement.IsReachable(new RectI(3000, 100, 300, 200), [Screen], 24));
        Assert.False(PinPlacement.IsReachable(new RectI(100, -190, 300, 200), [Screen], 24));
    }

    [Fact]
    public void A_tiny_pin_only_has_to_show_itself()
    {
        Assert.True(PinPlacement.IsReachable(new RectI(10, 10, 8, 8), [Screen], 24));
        Assert.False(PinPlacement.IsReachable(new RectI(-4, 10, 8, 8), [Screen], 24));
    }

    [Fact]
    public void A_second_screen_counts()
    {
        Assert.True(PinPlacement.IsReachable(new RectI(2000, 100, 300, 200), [Screen, new RectI(1920, 0, 1280, 1024)], 24));
    }

    [Fact]
    public void Centered_never_starts_off_the_screen()
    {
        Assert.Equal(new PointI(810, 440), PinPlacement.Centered(Screen, 300, 200));
        Assert.Equal(new PointI(0, 0), PinPlacement.Centered(Screen, 4000, 3000));
    }

    [Fact]
    public void Keeping_an_anchor_moves_the_corner_by_the_growth_before_it()
    {
        // Doubling around the point (50, 20): the corner moves left by 50 and up by 20.
        Assert.Equal(new PointI(50, 80), PinPlacement.KeepAnchor(new PointI(100, 100), new PointI(50, 20), 200, 100, 400, 200));
        // The top-left corner as the anchor: nothing moves.
        Assert.Equal(new PointI(100, 100), PinPlacement.KeepAnchor(new PointI(100, 100), new PointI(0, 0), 200, 100, 400, 200));
    }
}

/// <summary>What <see cref="AlphaImage.Render"/> draws, as an array of its own.</summary>
internal static class Shown
{
    public static byte[] Render(byte[] source, int sourceWidth, int sourceHeight, RectI area, int width, int height, bool smooth, PinBackground mode, int cell = 8)
    {
        var target = new uint[Math.Max(0, width * height)];
        AlphaImage.Render(source, sourceWidth, sourceHeight, area, target, width, width, height, smooth, mode, cell);
        return System.Runtime.InteropServices.MemoryMarshal.AsBytes<uint>(target).ToArray();
    }
}

public class AlphaImageTests
{
    // 2×1: an opaque red pixel and a fully transparent one.
    private static readonly byte[] RedAndNothing = [0, 0, 255, 255, 9, 9, 9, 0];

    [Fact]
    public void Transparency_is_detected()
    {
        Assert.True(AlphaImage.HasTransparency(RedAndNothing));
        Assert.False(AlphaImage.HasTransparency([1, 2, 3, 255, 4, 5, 6, 255]));
    }

    [Fact]
    public void Flatten_puts_the_image_on_a_background()
    {
        Assert.Equal(new byte[] { 0, 0, 255, 255, 255, 255, 255, 255 }, AlphaImage.Flatten(RedAndNothing));
        Assert.Equal(new byte[] { 0x30, 0x20, 0x10, 255 }, AlphaImage.Flatten([0, 0, 0, 0], 0x102030));
        // Half-transparent black over white is mid grey.
        Assert.Equal(128, AlphaImage.Flatten([0, 0, 0, 128])[0], 1.0);
    }

    [Fact]
    public void Transparent_mode_keeps_nothing_where_there_is_nothing()
    {
        byte[] shown = Shown.Render(RedAndNothing, 2, 1, new RectI(0, 0, 2, 1), 4, 2, smooth: false, PinBackground.Transparent);
        Assert.Equal(4 * 2 * 4, shown.Length);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, shown[..4]);
        // The colour of a transparent pixel is dropped: premultiplied.
        Assert.Equal(new byte[] { 0, 0, 0, 0 }, shown[12..16]);
    }

    [Fact]
    public void Pseudo_transparent_mode_leaves_something_for_the_mouse()
    {
        byte[] shown = Shown.Render(RedAndNothing, 2, 1, new RectI(0, 0, 2, 1), 2, 1, smooth: false, PinBackground.PseudoTransparent);
        Assert.Equal(1, shown[7]);
        Assert.True(shown[4] <= 1 && shown[5] <= 1 && shown[6] <= 1);
        Assert.Equal(255, shown[3]);
    }

    [Theory]
    [InlineData(PinBackground.DarkCheckerboard, 0x26, 0x3A)]
    [InlineData(PinBackground.LightCheckerboard, 0xFF, 0xCC)]
    public void A_checkerboard_fills_transparent_areas_and_is_opaque(PinBackground mode, int even, int odd)
    {
        var nothing = new byte[4 * 4 * 4];
        byte[] shown = Shown.Render(nothing, 4, 4, new RectI(0, 0, 4, 4), 4, 4, smooth: true, mode, cell: 2);
        Assert.All(Enumerable.Range(0, 16), i => Assert.Equal(255, shown[i * 4 + 3]));
        Assert.Equal(even, shown[0]);
        Assert.Equal(odd, shown[2 * 4]);
        Assert.Equal(odd, shown[(2 * 4 + 0) * 4]);
        Assert.Equal(even, shown[(2 * 4 + 2) * 4]);
    }

    [Fact]
    public void Smooth_scaling_of_an_opaque_image_stays_opaque_and_in_range()
    {
        byte[] source = [10, 20, 30, 255, 200, 100, 50, 255, 10, 20, 30, 255, 200, 100, 50, 255];
        byte[] shown = Shown.Render(source, 2, 2, new RectI(0, 0, 2, 2), 8, 8, smooth: true, PinBackground.Transparent);
        for (int i = 0; i < shown.Length; i += 4)
        {
            Assert.Equal(255, shown[i + 3]);
            Assert.InRange(shown[i], 10, 200);
        }
        Assert.Equal(10, shown[0]);
        Assert.Equal(200, shown[7 * 4]);
    }

    [Fact]
    public void A_part_of_the_source_can_be_shown()
    {
        byte[] shown = Shown.Render(RedAndNothing, 2, 1, new RectI(1, 0, 1, 1), 3, 3, smooth: false, PinBackground.Transparent);
        Assert.All(shown, b => Assert.Equal(0, b));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_image_is_drawn_into_the_middle_of_a_larger_surface(bool smooth)
    {
        byte[] source = [10, 20, 30, 255, 200, 100, 50, 128, 1, 2, 3, 0, 90, 80, 70, 255];
        byte[] alone = Shown.Render(source, 2, 2, new RectI(0, 0, 2, 2), 5, 4, smooth, PinBackground.LightCheckerboard, cell: 2);
        var surface = Enumerable.Repeat(0xDEADBEEFu, 9 * 7).ToArray();
        AlphaImage.Render(source, 2, 2, new RectI(0, 0, 2, 2), surface.AsSpan(9 + 2), 9, 5, 4, smooth, PinBackground.LightCheckerboard, 2);
        for (int y = 0; y < 7; y++)
            for (int x = 0; x < 9; x++)
                Assert.Equal(x is >= 2 and < 7 && y is >= 1 and < 5 ? BitConverter.ToUInt32(alone, ((y - 1) * 5 + x - 2) * 4) : 0xDEADBEEFu, surface[y * 9 + x]);
        Assert.Throws<ArgumentOutOfRangeException>(() => AlphaImage.Render(source, 2, 2, new RectI(0, 0, 2, 2), new uint[19], 5, 5, 4, smooth, PinBackground.Transparent));
    }

    [Fact]
    public void Fingerprints_tell_images_and_texts_apart()
    {
        byte[] a = [1, 2, 3, 255, 4, 5, 6, 255], b = [1, 2, 3, 255, 4, 5, 7, 255];
        Assert.Equal(AlphaImage.Fingerprint(a, 2, 1), AlphaImage.Fingerprint((byte[])a.Clone(), 2, 1));
        Assert.NotEqual(AlphaImage.Fingerprint(a, 2, 1), AlphaImage.Fingerprint(b, 2, 1));
        Assert.NotEqual(AlphaImage.Fingerprint(a, 2, 1), AlphaImage.Fingerprint(a, 1, 2));
        Assert.NotEqual(AlphaImage.Fingerprint(a, 2, 1, "x"), AlphaImage.Fingerprint(a, 2, 1, "y"));
        Assert.NotEqual(AlphaImage.Fingerprint(a, 2, 1), AlphaImage.Fingerprint(a, 2, 1, "x"));
        // The same text drawn for a screen of another scale factor is still the same content.
        Assert.Equal(AlphaImage.Fingerprint(a, 2, 1, "x"), AlphaImage.Fingerprint(b, 1, 2, "x"));
    }
}

public class PinZoomTests
{
    [Theory]
    [InlineData(1, 1920, 1080, 1)]
    [InlineData(0.33333, 800, 600, 0.333)]
    [InlineData(20, 100, 100, 8)]
    [InlineData(0, 100, 100, 0.1)]
    [InlineData(1, 1200, 32_000, 1)]
    [InlineData(1, 1200, 60_000, 0.533)]
    [InlineData(8, 5000, 400, 6.4)]
    [InlineData(1, 1_000_000, 10, 0.1)]
    public void Zoom_stays_within_what_a_window_can_show(double asked, int width, int height, double given) =>
        Assert.Equal(given, PinRecord.FitZoom(asked, width, height), 6);

    [Theory]
    [InlineData(3840, 2400)]
    [InlineData(7680, 4320)]
    [InlineData(20_000, 20_000)]
    [InlineData(3, 30_000)]
    public void The_area_of_a_pin_is_limited_too(int width, int height)
    {
        // Every pixel shown costs four bytes, twice while the pin is drawn: 4K at 800 % would be 2.4 GB.
        double zoom = PinRecord.FitZoom(8, width, height);
        Assert.InRange(width * zoom * height * zoom, 1, 100_100_000);
        Assert.InRange(zoom, PinRecord.MinZoom, PinRecord.MaxZoom);
    }
}
