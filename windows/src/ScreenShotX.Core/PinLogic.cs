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
            int r = int.Parse(parts[0], CultureInfo.InvariantCulture);
            int g = int.Parse(parts[1], CultureInfo.InvariantCulture);
            int b = int.Parse(parts[2], CultureInfo.InvariantCulture);
            if (r > 255 || g > 255 || b > 255) return false;
            rgb = (uint)((r << 16) | (g << 8) | b);
            return true;
        }

        // Decimals: every part must be written with a decimal point, or "1 0 0" would be ambiguous
        // (already handled above as integers).
        Span<double> d = stackalloc double[3];
        for (int i = 0; i < 3; i++)
        {
            if (!parts[i].Contains('.') ||
                !double.TryParse(parts[i], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d[i]) ||
                !double.IsFinite(d[i]) || d[i] < 0 || d[i] > 1) return false;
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
        if (distance < 0) return new PointI(moving.X, moving.Y);
        long dist = distance;
        long bestDx = 0, bestDy = 0, bestX = dist + 1, bestY = dist + 1;
        long ml = moving.X, mr = ml + moving.Width, mt = moving.Y, mb = mt + moving.Height;

        static void Check(long delta, ref long bestAbs, ref long bestDelta)
        {
            long abs = Math.Abs(delta);
            if (abs < bestAbs) (bestAbs, bestDelta) = (abs, delta);
        }

        foreach (var o in others)
        {
            long ol = o.X, or = ol + o.Width, ot = o.Y, ob = ot + o.Height;
            bool nearVertically = mt <= ob + dist && mb >= ot - dist;
            bool nearHorizontally = ml <= or + dist && mr >= ol - dist;

            if (nearVertically)
            {
                // Outer edges meeting, and same-side edges aligning.
                Check(ol - mr, ref bestX, ref bestDx);
                Check(or - ml, ref bestX, ref bestDx);
                Check(ol - ml, ref bestX, ref bestDx);
                Check(or - mr, ref bestX, ref bestDx);
            }
            if (nearHorizontally)
            {
                Check(ot - mb, ref bestY, ref bestDy);
                Check(ob - mt, ref bestY, ref bestDy);
                Check(ot - mt, ref bestY, ref bestDy);
                Check(ob - mb, ref bestY, ref bestDy);
            }
        }
        return new PointI(
            (int)Math.Clamp(ml + (bestX <= dist ? bestDx : 0), int.MinValue, int.MaxValue),
            (int)Math.Clamp(mt + (bestY <= dist ? bestDy : 0), int.MinValue, int.MaxValue));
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

    /// <summary>
    /// Reads a manifest. A pin entry that cannot be read is skipped; the call throws
    /// <see cref="JsonException"/> only when the text is not a manifest at all.
    /// </summary>
    public static PinManifest FromJson(string json)
    {
        if (JsonNode.Parse(json, documentOptions: Json.ReadOptions) is not JsonObject file || file["pins"] is not JsonArray pins)
            throw new JsonException("Not a pin manifest");

        string currentGroup = NormalizeGroupName(Json.String(file["currentGroup"]));
        var manifest = new PinManifest
        {
            CurrentGroup = currentGroup.Length > 0 ? currentGroup : DefaultGroup,
            AllHidden = Json.Bool(file["allHidden"]) ?? false,
        };
        if (file["groups"] is JsonArray groups)
        {
            var names = groups.Select(g => NormalizeGroupName(Json.String(g))).Where(g => g.Length > 0).Distinct().ToList();
            if (names.Count > 0) manifest.Groups = names;
        }
        var ids = new HashSet<string>();
        foreach (var entry in pins)
        {
            if (Read(entry) is not { } record) manifest.Skipped++;
            else manifest.Pins.Add(ids.Add(record.Id) ? record : record with { Id = PinRecord.NewId() });
        }
        return manifest;

        static PinRecord? Read(JsonNode? entry)
        {
            try
            {
                return entry is JsonObject o ? PinRecord.FromJson(o) : null;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return null; // a key given twice, a text that is no valid Unicode
            }
        }
    }

    /// <summary>The same list, to be changed on its own; the records themselves never change.</summary>
    public PinManifest Copy() => new() { CurrentGroup = CurrentGroup, Groups = [.. Groups], AllHidden = AllHidden, Pins = [.. Pins] };

    /// <summary>
    /// The list as the pins folder can hold it when some files could not be written: a pin that
    /// needs one of them is listed as it was in the folder before, or left out when it is new.
    /// </summary>
    public PinManifest Without(IReadOnlySet<string> unwritten, PinManifest before) => new()
    {
        CurrentGroup = CurrentGroup,
        Groups = Groups,
        AllHidden = AllHidden,
        Pins = [.. Pins.Select(pin => pin.Files.Any(unwritten.Contains)
            ? before.Pins.Find(p => p.Id == pin.Id) is { } old ? old with { Group = pin.Group } : null
            : pin).OfType<PinRecord>()],
    };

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
        for (int i = 0; i < Pins.Count; i++)
            if (Pins[i].Group == old) Pins[i] = Pins[i] with { Group = renamed };
        return GroupError.None;
    }

    /// <summary>After reading: every pin's group and the current group are in the list.</summary>
    public void RepairGroups()
    {
        foreach (string group in Pins.Select(p => p.Group).Prepend(CurrentGroup))
            if (!Groups.Contains(group)) Groups.Add(group);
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
        return file.ToJsonString(Json.WriteOptions);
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
        if (pin.IsEmpty) return false;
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
public sealed record PinRecord
{
    public const double MinZoom = 0.1, MaxZoom = 8.0;

    /// <summary>
    /// Longest side of a pin on the screen, in pixels. Positions inside a window have sixteen
    /// bits in the system's mouse messages, so a longer pin could not be used at its far end.
    /// </summary>
    public const int MaxSide = 32_000;

    /// <summary>Most pixels of a pin on the screen. Each takes four bytes in the system, and four more while the pin is drawn.</summary>
    public const int MaxArea = 100_000_000;

    /// <summary>The zoom nearest to the one asked for that a picture of this size can have, to a tenth of a percent.</summary>
    public static double FitZoom(double zoom, int width, int height)
    {
        (width, height) = (Math.Max(1, width), Math.Max(1, height));
        double largest = Math.Min(MaxSide * 1000.0 / Math.Max(width, height), Math.Sqrt(MaxArea / ((double)width * height)) * 1000);
        return Math.Clamp(Math.Round(zoom * 1000) / 1000, MinZoom, Math.Clamp(Math.Floor(largest) / 1000, MinZoom, MaxZoom));
    }

    /// <summary>A UUID in its usual text form, upper case.</summary>
    public string Id { get; init; } = NewId();
    public PinKind Kind { get; init; }

    /// <summary>File name of the image inside the pins folder.</summary>
    public string ImageFile { get; init; } = "";

    /// <summary>Screen position of the image's top-left corner.</summary>
    public PointI Origin { get; init; }

    /// <summary>Size at 100 % zoom before rotation.</summary>
    public int BaseWidth { get; init; }
    public int BaseHeight { get; init; }
    public double Zoom { get; init; } = 1;

    /// <summary>Percent, 10–100.</summary>
    public int Opacity { get; init; } = 100;

    /// <summary>Clockwise, 0–3. Windows turns the image itself and writes 0.</summary>
    public int QuarterTurns { get; init; }
    public bool FlippedHorizontally { get; init; }
    public bool FlippedVertically { get; init; }
    public bool Shadow { get; init; } = true;
    public bool SmoothScaling { get; init; } = true;
    public bool ClickThrough { get; init; }
    public bool Thumbnail { get; init; }

    /// <summary>
    /// The point the thumbnail is centred on, from the pin's top-left corner at its current
    /// zoom. Only written for a pin in thumbnail mode.
    /// </summary>
    public PointI? ThumbnailAnchor { get; init; }

    /// <summary>How the transparent parts of the image are shown; null leaves it to the reader's default.</summary>
    public PinBackground? Background { get; init; }

    /// <summary>The text the pin was made from, if any.</summary>
    public string? SourceText { get; init; }
    public string Group { get; init; } = PinManifest.DefaultGroup;

    /// <summary>
    /// File name, inside the pins folder, of the animated image the pin plays; the image file
    /// is then its first frame. Null for a still pin.
    /// </summary>
    public string? AnimationFile { get; init; }

    /// <summary>
    /// The virtual desktop the pin is fixed to, as the system names it; all zeros when the pin
    /// is fixed but the desktop is not known. Null for a pin that shows on every desktop.
    /// </summary>
    public Guid? Desktop { get; init; }

    /// <summary>True if the image file has to be turned or mirrored before it is shown.</summary>
    public bool IsOriented => QuarterTurns != 0 || FlippedHorizontally || FlippedVertically;

    /// <summary>The names of the pin's files in the pins folder.</summary>
    public IEnumerable<string> Files => AnimationFile is null ? [ImageFile] : [ImageFile, AnimationFile];

    public static string NewId() => Guid.NewGuid().ToString("D").ToUpperInvariant();

    /// <summary>Whether a file in the pins folder is one of ours: named after a pin, or a write that a crash cut short.</summary>
    public static bool IsPinFile(string name) => SafeFile.IsLeftOver(name) ||
        (name.Length > 36 && Guid.TryParseExact(name[..36], "D", out _) && Path.GetExtension(name).ToLowerInvariant() is ".png" or ".gif");

    /// <summary>
    /// True when <paramref name="name"/> is a plain file name safe on Windows: no path separators,
    /// no drive/stream colons, no control chars, no trailing dot/space, not "."/"..", not a device name.
    /// </summary>
    private static bool IsSafeFileName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name[^1] is ' ' or '.') return false;
        foreach (char c in name)
            if (c < ' ' || c is '/' or '\\' or ':' or '<' or '>' or '"' or '|' or '?' or '*') return false;
        string trimmed = name.Trim(' ', '.');
        if (trimmed.Length == 0) return false;
        return !UpdatePackage.IsReservedDeviceName(name);
    }

    /// <summary>
    /// Reads one entry. Only the id, the image file, the origin and the size are required;
    /// everything else falls back to its default. Returns null for an entry that cannot be used.
    /// </summary>
    public static PinRecord? FromJson(JsonObject o)
    {
        // New files are named after the id: one that is not a UUID is replaced, and the pin stays.
        if (Json.String(o["id"]) is not { Length: > 0 } text) return null;
        string id = Guid.TryParse(text, out var uuid) ? uuid.ToString("D").ToUpperInvariant() : NewId();
        // A file name inside the pins folder, never a path leading out of it or a Windows device.
        if (Json.String(o["imageFile"]) is not { } image || !IsSafeFileName(image)) return null;
        if (Json.Pair(o["origin"]) is not { } origin || Json.Pair(o["baseSize"]) is not { } size) return null;
        double rw = Math.Round(size.A), rh = Math.Round(size.B);
        if (rw < 1 || rh < 1 || rw > int.MaxValue || rh > int.MaxValue) return null;
        int width = (int)rw, height = (int)rh;

        double zoom = Json.Number(o["zoom"]) is { } z && z > 0 ? z : 1;
        double rawTurns = Json.Number(o["quarterTurns"]) ?? 0;
        int turns = rawTurns is >= int.MinValue and <= int.MaxValue ? (int)rawTurns : 0;
        string group = PinManifest.NormalizeGroupName(Json.String(o["group"]));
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
            Origin = new PointI(
                (int)Math.Clamp(Math.Round(origin.A), int.MinValue, int.MaxValue),
                (int)Math.Clamp(Math.Round(origin.B), int.MinValue, int.MaxValue)),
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
            ThumbnailAnchor = Json.Pair(o["thumbnailAnchor"]) is { } anchor
                ? new PointI(
                    (int)Math.Clamp(Math.Round(anchor.A), int.MinValue, int.MaxValue),
                    (int)Math.Clamp(Math.Round(anchor.B), int.MinValue, int.MaxValue))
                : null,
            Background = PinBackgrounds.Parse(Json.String(o["backgroundMode"])),
            SourceText = Json.String(o["sourceText"]),
            Group = group.Length > 0 ? group : PinManifest.DefaultGroup,
            // The same rule as for the image: a safe file name, never a path or device.
            AnimationFile = Json.String(o["animationFile"]) is { } animation && IsSafeFileName(animation) ? animation : null,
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

/// <summary>Shared lenient JSON helpers and serializer options across Core data formats.</summary>
internal static class Json
{
    public static readonly JsonDocumentOptions ReadOptions = new()
    {
        // Hand-edited files on Windows may carry comments and trailing commas (spec 05 §5.5).
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // Hotkeys contain "+", and paths may contain any script: write them as they are, not as \u escapes.
    public static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string? String(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    public static bool? Bool(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>() : null;

    public static bool True(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.True;

    public static double? Number(JsonNode? node)
    {
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return null;
        double d;
        if (v.TryGetValue(out double dv)) d = dv;
        else if (v.TryGetValue(out int iv)) d = iv;
        else if (v.TryGetValue(out long lv)) d = lv;
        else if (v.TryGetValue(out float fv)) d = fv;
        else if (v.TryGetValue(out decimal dec)) d = (double)dec;
        else if (v.TryGetValue(out uint uiv)) d = uiv;
        else if (v.TryGetValue(out ulong ulv)) d = ulv;
        else return null;
        return double.IsFinite(d) ? d : null;
    }

    public static float? Float(JsonNode? node) =>
        Number(node) is { } d && (float)d is var f && float.IsFinite(f) ? f : null;

    public static int Int(JsonNode? node, int standard, int min, int max) =>
        Number(node) is { } d && d == Math.Floor(d) ? (int)Math.Clamp(d, min, max) : standard;

    /// <summary>An array of exactly two numbers.</summary>
    public static (double A, double B)? Pair(JsonNode? node) =>
        node is JsonArray { Count: 2 } a && Number(a[0]) is { } x && Number(a[1]) is { } y ? (x, y) : null;
}
