using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScreenShotX.Core;

/// <summary>
/// Recognises text that is nothing but a colour value, so it can be pinned as a colour card
/// (spec 03 §3.2). Deliberately strict: ordinary text must never be mistaken for a colour.
/// </summary>
public static class ColorText
{
    /// <summary>Accepts "#RGB", "#RRGGBB", three integers 0–255, or three decimals 0–1.</summary>
    public static bool TryParse(string? text, out uint rgb)
    {
        rgb = 0;
        if (text is null) return false;
        text = text.Trim();
        if (text.Length is 0 or > 40) return false;

        if (text[0] == '#')
        {
            string hex = text[1..];
            if (hex.Length == 3) hex = string.Concat(hex[0], hex[0], hex[1], hex[1], hex[2], hex[2]);
            return hex.Length == 6 && uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out rgb);
        }

        // "rgb(1, 2, 3)" and plain "1, 2, 3" or "1 2 3".
        if (text.StartsWith("rgb(", StringComparison.OrdinalIgnoreCase) && text.EndsWith(')')) text = text[4..^1];
        string[] parts = text.Split([',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 3) return false;

        if (parts.All(p => p.All(char.IsAsciiDigit) && p.Length <= 3))
        {
            int[] v = parts.Select(int.Parse).ToArray();
            if (v.Any(c => c > 255)) return false;
            rgb = (uint)((v[0] << 16) | (v[1] << 8) | v[2]);
            return true;
        }

        // Decimals: every part must be written with a decimal point, or "1 0 0" would be ambiguous
        // (already handled above as integers).
        var d = new double[3];
        for (int i = 0; i < 3; i++)
        {
            if (!parts[i].Contains('.') ||
                !double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d[i]) ||
                d[i] < 0 || d[i] > 1) return false;
        }
        rgb = (uint)(((int)Math.Round(d[0] * 255) << 16) | ((int)Math.Round(d[1] * 255) << 8) | (int)Math.Round(d[2] * 255));
        return true;
    }
}

/// <summary>Snapping a dragged rectangle to the edges of others (spec 03 §3.3).</summary>
public static class Snapping
{
    /// <summary>
    /// Returns where the moving rectangle's top-left corner should go so that its edges line up
    /// with nearby edges of the others. Each axis snaps independently to the closest edge within
    /// distance, and only to rectangles that are near on the other axis too.
    /// </summary>
    public static PointI Snap(RectI moving, IEnumerable<RectI> others, int distance)
    {
        int bestDx = 0, bestDy = 0, bestX = distance + 1, bestY = distance + 1;
        foreach (var o in others)
        {
            bool nearVertically = moving.Top <= o.Bottom + distance && moving.Bottom >= o.Top - distance;
            bool nearHorizontally = moving.Left <= o.Right + distance && moving.Right >= o.Left - distance;

            if (nearVertically)
            {
                // Outer edges meeting, and same-side edges aligning.
                foreach (int delta in (int[])[o.Left - moving.Right, o.Right - moving.Left, o.Left - moving.Left, o.Right - moving.Right])
                    if (Math.Abs(delta) < bestX) (bestX, bestDx) = (Math.Abs(delta), delta);
            }
            if (nearHorizontally)
            {
                foreach (int delta in (int[])[o.Top - moving.Bottom, o.Bottom - moving.Top, o.Top - moving.Top, o.Bottom - moving.Bottom])
                    if (Math.Abs(delta) < bestY) (bestY, bestDy) = (Math.Abs(delta), delta);
            }
        }
        return new PointI(moving.X + (bestX <= distance ? bestDx : 0), moving.Y + (bestY <= distance ? bestDy : 0));
    }
}

/// <summary>
/// The list of pins kept on disk so they survive a restart (spec 03 §3.10). The format is
/// shared with the other platform: change the spec first. Images are ordinary PNG files next to
/// the manifest.
/// </summary>
public sealed class PinManifest
{
    public const int CurrentVersion = 1;
    public const string DefaultGroup = "Default";

    public string CurrentGroup { get; set; } = DefaultGroup;
    public List<string> Groups { get; set; } = [DefaultGroup];

    /// <summary>"Hide all" was in effect; the pins are still there (spec 03 §3.4).</summary>
    public bool AllHidden { get; set; }

    /// <summary>Back to front.</summary>
    public List<PinRecord> Pins { get; set; } = new();

    /// <summary>How many entries <see cref="FromJson"/> had to skip. Not part of the file.</summary>
    public int Skipped { get; private set; }

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Reads a manifest. A pin entry that cannot be read is skipped; the call throws
    /// <see cref="JsonException"/> only when the text is not a manifest at all.
    /// </summary>
    public static PinManifest FromJson(string json)
    {
        if (JsonNode.Parse(json, documentOptions: ReadOptions) is not JsonObject file || file["pins"] is not JsonArray pins)
            throw new JsonException("Not a pin manifest");

        var manifest = new PinManifest
        {
            CurrentGroup = Json.String(file["currentGroup"]) is { Length: > 0 } current ? current : DefaultGroup,
            AllHidden = Json.Bool(file["allHidden"]) ?? false,
        };
        if (file["groups"] is JsonArray groups)
        {
            var names = groups.Select(Json.String).OfType<string>().Where(g => g.Length > 0).Distinct().ToList();
            if (names.Count > 0) manifest.Groups = names;
        }
        foreach (var entry in pins)
        {
            if (entry is JsonObject o && PinRecord.FromJson(o) is { } record) manifest.Pins.Add(record);
            else manifest.Skipped++;
        }
        return manifest;
    }

    // ---- Groups (spec 03 §3.5, §3.9) ----

    /// <summary>A group name as it is stored: without blank space around it.</summary>
    public static string NormalizeGroupName(string? name) => (name ?? "").Trim();

    /// <summary>Adds a group at the end of the list.</summary>
    public GroupError AddGroup(string name)
    {
        name = NormalizeGroupName(name);
        if (name.Length == 0) return GroupError.EmptyName;
        if (Groups.Contains(name)) return GroupError.Duplicate;
        Groups.Add(name);
        return GroupError.None;
    }

    /// <summary>The group after the current one, wrapping around.</summary>
    public string NextGroup
    {
        get
        {
            int index = Groups.IndexOf(CurrentGroup);
            if (Groups.Count == 0) return DefaultGroup;
            return index < 0 ? Groups[0] : Groups[(index + 1) % Groups.Count];
        }
    }

    /// <summary>
    /// Takes a group off the list; the caller destroys its pins. The last group cannot be
    /// removed. Removing the current group makes the one after it current.
    /// </summary>
    public GroupError RemoveGroup(string name)
    {
        if (!Groups.Contains(name)) return GroupError.Unknown;
        if (Groups.Count <= 1) return GroupError.LastGroup;
        string following = NextGroup;
        Groups.Remove(name);
        if (CurrentGroup == name) CurrentGroup = following == name ? Groups[0] : following;
        Pins.RemoveAll(p => p.Group == name);
        return GroupError.None;
    }

    /// <summary>Renames a group, in the list, as the current group and on every pin record.</summary>
    public GroupError RenameGroup(string old, string renamed)
    {
        renamed = NormalizeGroupName(renamed);
        int index = Groups.IndexOf(old);
        if (index < 0) return GroupError.Unknown;
        if (renamed.Length == 0) return GroupError.EmptyName;
        if (renamed != old && Groups.Contains(renamed)) return GroupError.Duplicate;
        Groups[index] = renamed;
        if (CurrentGroup == old) CurrentGroup = renamed;
        foreach (var pin in Pins)
            if (pin.Group == old) pin.Group = renamed;
        return GroupError.None;
    }

    /// <summary>
    /// Puts a group at another place in the list (spec 03 §3.5: reordering). The index is
    /// brought into range. The order of the list is the order of <c>groups</c> in the file.
    /// </summary>
    public GroupError MoveGroup(string name, int index)
    {
        int from = Groups.IndexOf(name);
        if (from < 0) return GroupError.Unknown;
        index = Math.Clamp(index, 0, Groups.Count - 1);
        if (index == from) return GroupError.None;
        Groups.RemoveAt(from);
        Groups.Insert(index, name);
        return GroupError.None;
    }

    /// <summary>After reading: every pin's group and the current group are in the list.</summary>
    public void RepairGroups()
    {
        if (Groups.Count == 0) Groups.Add(DefaultGroup);
        foreach (var pin in Pins)
            if (!Groups.Contains(pin.Group)) Groups.Add(pin.Group);
        if (!Groups.Contains(CurrentGroup)) CurrentGroup = Groups[0];
    }

    public string ToJson()
    {
        // Every group a pin is in is listed, whatever the list said before.
        var groups = Groups.Concat([CurrentGroup]).Concat(Pins.Select(p => p.Group)).Distinct().ToList();
        var file = new JsonObject
        {
            ["version"] = CurrentVersion,
            ["currentGroup"] = CurrentGroup,
            ["groups"] = new JsonArray([.. groups.Select(g => (JsonNode?)g)]),
            ["allHidden"] = AllHidden,
            ["pins"] = new JsonArray([.. Pins.Select(p => (JsonNode?)p.ToJson())]),
        };
        return file.ToJsonString(WriteOptions);
    }
}

/// <summary>Why a group operation was refused.</summary>
public enum GroupError
{
    None,
    EmptyName,
    Duplicate,
    Unknown,
    LastGroup,
}

/// <summary>Where pins are on the screens (spec 03 §3.3 "restore off-screen pins").</summary>
public static class PinPlacement
{
    /// <summary>
    /// True if the pin can be reached with the mouse: some screen shows a piece of it at least
    /// reach wide and high (or all of it, for a pin smaller than that).
    /// </summary>
    public static bool IsReachable(RectI pin, IEnumerable<RectI> screens, int reach)
    {
        int needWidth = Math.Min(reach, pin.Width), needHeight = Math.Min(reach, pin.Height);
        foreach (var screen in screens)
        {
            var shown = screen.Intersect(pin);
            if (!shown.IsEmpty && shown.Width >= needWidth && shown.Height >= needHeight) return true;
        }
        return false;
    }

    /// <summary>The top-left corner that puts a rectangle of this size in the middle of the screen, never above or left of it.</summary>
    public static PointI Centered(RectI screen, int width, int height) => new(
        Math.Max(screen.Left, screen.Left + (screen.Width - width) / 2),
        Math.Max(screen.Top, screen.Top + (screen.Height - height) / 2));

    /// <summary>
    /// The new top-left corner of a rectangle that changes size while the point anchor (relative
    /// to its old top-left corner) stays where it is on screen (spec 03 §3.3 "zoom at the pointer").
    /// </summary>
    public static PointI KeepAnchor(PointI origin, PointI anchor, int oldWidth, int oldHeight, int newWidth, int newHeight)
    {
        if (oldWidth <= 0 || oldHeight <= 0) return origin;
        return new PointI(
            origin.X + anchor.X - (int)Math.Round(anchor.X * (double)newWidth / oldWidth),
            origin.Y + anchor.Y - (int)Math.Round(anchor.Y * (double)newHeight / oldHeight));
    }
}

/// <summary>What a pin was made from (spec 03 §3.10).</summary>
public enum PinKind
{
    Image,
    Text,
    Color,
}

/// <summary>One pin in the manifest (spec 03 §3.10). Positions and sizes are physical pixels on Windows.</summary>
public sealed class PinRecord
{
    public const double MinZoom = 0.1, MaxZoom = 8.0;

    /// <summary>A UUID in its usual text form, upper case.</summary>
    public string Id { get; set; } = NewId();
    public PinKind Kind { get; set; }

    /// <summary>File name of the image inside the pins folder.</summary>
    public string ImageFile { get; set; } = "";

    /// <summary>Screen position of the image's top-left corner.</summary>
    public PointI Origin { get; set; }

    /// <summary>Size at 100 % zoom before rotation.</summary>
    public int BaseWidth { get; set; }
    public int BaseHeight { get; set; }
    public double Zoom { get; set; } = 1;

    /// <summary>Percent, 10–100.</summary>
    public int Opacity { get; set; } = 100;

    /// <summary>Clockwise, 0–3. Windows turns the image itself and writes 0.</summary>
    public int QuarterTurns { get; set; }
    public bool FlippedHorizontally { get; set; }
    public bool FlippedVertically { get; set; }
    public bool Shadow { get; set; } = true;
    public bool SmoothScaling { get; set; } = true;
    public bool ClickThrough { get; set; }
    public bool Thumbnail { get; set; }

    /// <summary>
    /// The point the thumbnail is centred on, from the pin's top-left corner at its current
    /// zoom. Only written for a pin in thumbnail mode.
    /// </summary>
    public PointI? ThumbnailAnchor { get; set; }

    /// <summary>How the transparent parts of the image are shown; null leaves it to the reader's default.</summary>
    public PinBackground? Background { get; set; }

    /// <summary>The text the pin was made from, if any.</summary>
    public string? SourceText { get; set; }
    public string Group { get; set; } = PinManifest.DefaultGroup;

    /// <summary>
    /// File name, inside the pins folder, of the animated image the pin plays; the image file
    /// is then its first frame. Null for a still pin.
    /// </summary>
    public string? AnimationFile { get; set; }

    /// <summary>
    /// The virtual desktop the pin is fixed to, as the system names it; all zeros when the pin
    /// is fixed but the desktop is not known. Null for a pin that shows on every desktop.
    /// </summary>
    public Guid? Desktop { get; set; }

    /// <summary>True if the image file has to be turned or mirrored before it is shown.</summary>
    public bool IsOriented => QuarterTurns != 0 || FlippedHorizontally || FlippedVertically;

    public static string NewId() => Guid.NewGuid().ToString("D").ToUpperInvariant();

    /// <summary>
    /// Reads one entry. Only the id, the image file, the origin and the size are required;
    /// everything else falls back to its default. Returns null for an entry that cannot be used.
    /// </summary>
    public static PinRecord? FromJson(JsonObject o)
    {
        if (Json.String(o["id"]) is not { Length: > 0 } id) return null;
        // A file name inside the pins folder, never a path leading out of it.
        if (Json.String(o["imageFile"]) is not { Length: > 0 } image || image.IndexOfAny(['/', '\\', ':']) >= 0 || image is "." or "..") return null;
        if (Json.Pair(o["origin"]) is not { } origin || Json.Pair(o["baseSize"]) is not { } size) return null;
        int width = (int)Math.Round(size.A), height = (int)Math.Round(size.B);
        if (width < 1 || height < 1) return null;

        double zoom = Json.Number(o["zoom"]) is { } z && z > 0 ? z : 1;
        int turns = (int)(Json.Number(o["quarterTurns"]) ?? 0);
        return new PinRecord
        {
            Id = id,
            Kind = Json.String(o["kind"]) switch
            {
                "text" => PinKind.Text,
                "color" => PinKind.Color,
                _ => PinKind.Image,
            },
            ImageFile = image,
            Origin = new PointI((int)Math.Round(origin.A), (int)Math.Round(origin.B)),
            BaseWidth = width,
            BaseHeight = height,
            Zoom = Math.Clamp(zoom, MinZoom, MaxZoom),
            Opacity = (int)Math.Clamp(Math.Round(Json.Number(o["opacity"]) ?? 100), 10, 100),
            QuarterTurns = (turns % 4 + 4) % 4,
            FlippedHorizontally = Json.Bool(o["flippedHorizontally"]) ?? false,
            FlippedVertically = Json.Bool(o["flippedVertically"]) ?? false,
            Shadow = Json.Bool(o["shadow"]) ?? true,
            SmoothScaling = Json.Bool(o["smoothScaling"]) ?? true,
            ClickThrough = Json.Bool(o["clickThrough"]) ?? false,
            Thumbnail = Json.Bool(o["thumbnail"]) ?? false,
            ThumbnailAnchor = Json.Pair(o["thumbnailAnchor"]) is { } anchor ? new PointI((int)Math.Round(anchor.A), (int)Math.Round(anchor.B)) : null,
            Background = PinBackgrounds.Parse(Json.String(o["backgroundMode"])),
            SourceText = Json.String(o["sourceText"]),
            Group = Json.String(o["group"]) is { Length: > 0 } group ? group : PinManifest.DefaultGroup,
            // The same rule as for the image: a file name, never a path.
            AnimationFile = Json.String(o["animationFile"]) is { Length: > 0 } animation && animation.IndexOfAny(['/', '\\', ':']) < 0
                && animation is not ("." or "..") ? animation : null,
            Desktop = Guid.TryParse(Json.String(o["desktop"]), out var desktop) ? desktop : null,
        };
    }

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["id"] = Id,
            ["kind"] = Kind switch { PinKind.Text => "text", PinKind.Color => "color", _ => "image" },
            ["imageFile"] = ImageFile,
            ["origin"] = new JsonArray(Origin.X, Origin.Y),
            ["baseSize"] = new JsonArray(BaseWidth, BaseHeight),
            ["zoom"] = Zoom,
            ["opacity"] = Opacity,
            ["quarterTurns"] = QuarterTurns,
            ["flippedHorizontally"] = FlippedHorizontally,
            ["flippedVertically"] = FlippedVertically,
            ["shadow"] = Shadow,
            ["smoothScaling"] = SmoothScaling,
            ["clickThrough"] = ClickThrough,
            ["thumbnail"] = Thumbnail,
        };
        if (Thumbnail && ThumbnailAnchor is { } anchor) o["thumbnailAnchor"] = new JsonArray(anchor.X, anchor.Y);
        if (Background is { } background) o["backgroundMode"] = PinBackgrounds.Name(background);
        // Only for pins made from text (spec 03 §3.10).
        if (SourceText is not null) o["sourceText"] = SourceText;
        o["group"] = Group;
        if (AnimationFile is not null) o["animationFile"] = AnimationFile;
        if (Desktop is { } desktop) o["desktop"] = desktop.ToString("D").ToUpperInvariant();
        return o;
    }
}

/// <summary>Reading single JSON values without failing on the wrong type.</summary>
internal static class Json
{
    public static string? String(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    public static bool? Bool(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>() : null;

    public static double? Number(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.GetValue<double>() is var d && double.IsFinite(d) ? d : null;

    /// <summary>An array of exactly two numbers.</summary>
    public static (double A, double B)? Pair(JsonNode? node) =>
        node is JsonArray { Count: 2 } a && Number(a[0]) is { } x && Number(a[1]) is { } y ? (x, y) : null;
}
