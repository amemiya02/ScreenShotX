using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScreenShotX.Core;

/// <summary>
/// The settings file (spec 05 §5.5): one flat JSON object shared with the other platform; change
/// the spec first. Every property's initial value is its default.
///
/// Reading is lenient: a missing key keeps its default, a value of the wrong type falls back to
/// the default and a number out of range is clamped, so one bad value never costs the rest of
/// the file. Keys this build does not know are kept and written back unchanged. Only values
/// that differ from the defaults are written, plus <c>version</c>.
/// </summary>
public sealed class Settings
{
    public const int CurrentVersion = 1;

    // Keys from the file that this build does not know, in file order, written back as they were.
    private readonly JsonObject _unknown = new();
    private readonly JsonObject _unknownHotkeys = new();
    private int _version = CurrentVersion;

    public bool DetectWindows { get; set; } = true;
    public bool DetectElements { get; set; }
    public bool CaptureCursor { get; set; }
    public bool CancelOnDeactivate { get; set; } = true;
    public bool ConfirmOnEscape { get; set; }
    public int SelectionBorderWidth { get; set; } = 2;
    public bool ShowAnchors { get; set; } = true;
    public bool ShowKeyTips { get; set; } = true;
    /// <summary>The full-screen cross lines through the pointer are on when a capture starts.</summary>
    public bool CrossLinesOnStart { get; set; }
    /// <summary>Named sizes for the selection (spec 01 §1.4).</summary>
    public List<RegionPreset> RegionPresets { get; set; } = [];
    public int MaxHistoryRecords { get; set; } = 20;
    public int MaxHistoryAreas { get; set; } = 8;
    public bool PlaySoundOnCopy { get; set; }
    public bool PlaySoundOnQuickSave { get; set; }
    public CaptureAction EnterAction { get; set; } = CaptureAction.Copy;
    public CaptureAction DoubleClickAction { get; set; } = CaptureAction.Copy;
    public CaptureAction MiddleClickAction { get; set; } = CaptureAction.Pin;
    public List<string> ColorFormats { get; set; } = ["rgb", "hex"];
    public bool UppercaseHex { get; set; }
    public bool OmitHexHash { get; set; }
    public bool PinShadow { get; set; } = true;
    /// <summary>Percent, 10–100.</summary>
    public int PinDefaultOpacity { get; set; } = 100;
    public bool PinUseCapturePosition { get; set; } = true;
    public bool PinZoomAtPointer { get; set; } = true;
    public bool PinSmoothScaling { get; set; } = true;
    /// <summary>New pins show on every virtual desktop; off fixes each to the desktop it is made on (spec 03 §3.8).</summary>
    public bool PinOnAllSpaces { get; set; } = true;
    public bool PinActivateOnCreate { get; set; } = true;
    public int MaxRecoverableClosedPins { get; set; } = 1;
    public int ThumbnailSize { get; set; } = 50;
    /// <summary>In logical units; 0 turns snapping off.</summary>
    public int PinSnapDistance { get; set; } = 20;
    public bool PinFlashOnGroupSwitch { get; set; } = true;
    public bool PinKeepOriginalOnDrop { get; set; }
    /// <summary>How transparent parts of a new pin are shown (spec 03 §3.3).</summary>
    public PinBackground PinBackgroundMode { get; set; } = PinBackground.PseudoTransparent;
    public bool PinIgnoreHtml { get; set; }
    public bool TextToImage { get; set; } = true;
    public bool NeverPinFilePaths { get; set; } = true;
    public int TextPinMargin { get; set; } = 10;
    public int TextPinMaxWidth { get; set; } = 600;
    public int TextPinFontSize { get; set; } = 13;
    public bool AutoBackup { get; set; } = true;
    /// <summary>-1 lets the encoder choose, otherwise 0–100.</summary>
    public int ImageQuality { get; set; } = -1;
    /// <summary>See <see cref="Core.FileNameTemplate"/>.</summary>
    public string FileNameTemplate { get; set; } = Core.FileNameTemplate.Default;
    public string QuickSaveFolder { get; set; } = "~/Desktop";
    public bool QuickSaveNotification { get; set; } = true;
    public bool AutoSave { get; set; }
    public string AutoSaveFolder { get; set; } = "~/Pictures";
    public bool RememberLastExtension { get; set; } = true;
    public string LastExtension { get; set; } = "png";
    public HotkeySettings Hotkeys { get; set; } = new();
    public bool HotkeysEnabled { get; set; } = true;
    public bool AllowSimpleHotkeys { get; set; }
    /// <summary>Corner name (see <see cref="HotCorner.Names"/>) to a command line without the program name (spec 04 §4.7).</summary>
    public Dictionary<string, string> HotCorners { get; set; } = new(StringComparer.Ordinal);
    public bool HotCornersEnabled { get; set; } = true;
    public bool CheckForUpdates { get; set; } = true;
    /// <summary>The interface language (spec 05 §5.7): "system", "en" or "zh-Hans". Any other text behaves as "system" and is kept.</summary>
    public string Language { get; set; } = InterfaceLanguages.SystemSetting;
    /// <summary>Windows: programs (file names such as "app.exe") whose windows are not offered as a region.</summary>
    public List<string> DetectExcludeProcesses { get; set; } = [];

    private sealed record Field(string Key, Action<Settings, JsonNode?> Apply, Func<Settings, JsonNode?> Read, bool IsTextList = false, (int Min, int Max) Range = default);

    private static readonly Settings Defaults = new();
    private static readonly HotkeySettings DefaultHotkeys = new();

    // Every key of the file, in the order it is written, defined once for reading, writing and access by key.
    private static readonly Field[] Fields =
    [
        BoolF("detectWindows", s => s.DetectWindows, (s, v) => s.DetectWindows = v),
        BoolF("detectElements", s => s.DetectElements, (s, v) => s.DetectElements = v),
        BoolF("captureCursor", s => s.CaptureCursor, (s, v) => s.CaptureCursor = v),
        BoolF("cancelOnDeactivate", s => s.CancelOnDeactivate, (s, v) => s.CancelOnDeactivate = v),
        BoolF("confirmOnEscape", s => s.ConfirmOnEscape, (s, v) => s.ConfirmOnEscape = v),
        IntF("selectionBorderWidth", 1, 10, s => s.SelectionBorderWidth, (s, v) => s.SelectionBorderWidth = v),
        BoolF("showAnchors", s => s.ShowAnchors, (s, v) => s.ShowAnchors = v),
        BoolF("showKeyTips", s => s.ShowKeyTips, (s, v) => s.ShowKeyTips = v),
        BoolF("crossLinesOnStart", s => s.CrossLinesOnStart, (s, v) => s.CrossLinesOnStart = v),
        new("regionPresets",
            (s, n) => s.RegionPresets = ReadPresets(n),
            s => new JsonArray([.. s.RegionPresets.Select(p => (JsonNode?)new JsonObject { ["name"] = p.Name, ["width"] = p.Width, ["height"] = p.Height })])),
        IntF("maxHistoryRecords", 0, 1000, s => s.MaxHistoryRecords, (s, v) => s.MaxHistoryRecords = v),
        IntF("maxHistoryAreas", 1, 100, s => s.MaxHistoryAreas, (s, v) => s.MaxHistoryAreas = v),
        BoolF("playSoundOnCopy", s => s.PlaySoundOnCopy, (s, v) => s.PlaySoundOnCopy = v),
        BoolF("playSoundOnQuickSave", s => s.PlaySoundOnQuickSave, (s, v) => s.PlaySoundOnQuickSave = v),
        ActionF("enterAction", s => s.EnterAction, (s, v) => s.EnterAction = v),
        ActionF("doubleClickAction", s => s.DoubleClickAction, (s, v) => s.DoubleClickAction = v),
        ActionF("middleClickAction", s => s.MiddleClickAction, (s, v) => s.MiddleClickAction = v),
        StrListF("colorFormats", s => s.ColorFormats, (s, v) => s.ColorFormats = v),
        BoolF("uppercaseHex", s => s.UppercaseHex, (s, v) => s.UppercaseHex = v),
        BoolF("omitHexHash", s => s.OmitHexHash, (s, v) => s.OmitHexHash = v),
        BoolF("pinShadow", s => s.PinShadow, (s, v) => s.PinShadow = v),
        IntF("pinDefaultOpacity", 10, 100, s => s.PinDefaultOpacity, (s, v) => s.PinDefaultOpacity = v),
        BoolF("pinUseCapturePosition", s => s.PinUseCapturePosition, (s, v) => s.PinUseCapturePosition = v),
        BoolF("pinZoomAtPointer", s => s.PinZoomAtPointer, (s, v) => s.PinZoomAtPointer = v),
        BoolF("pinSmoothScaling", s => s.PinSmoothScaling, (s, v) => s.PinSmoothScaling = v),
        BoolF("pinOnAllSpaces", s => s.PinOnAllSpaces, (s, v) => s.PinOnAllSpaces = v),
        BoolF("pinActivateOnCreate", s => s.PinActivateOnCreate, (s, v) => s.PinActivateOnCreate = v),
        IntF("maxRecoverableClosedPins", 0, 100, s => s.MaxRecoverableClosedPins, (s, v) => s.MaxRecoverableClosedPins = v),
        IntF("thumbnailSize", 1, 500, s => s.ThumbnailSize, (s, v) => s.ThumbnailSize = v),
        IntF("pinSnapDistance", 0, 200, s => s.PinSnapDistance, (s, v) => s.PinSnapDistance = v),
        BoolF("pinFlashOnGroupSwitch", s => s.PinFlashOnGroupSwitch, (s, v) => s.PinFlashOnGroupSwitch = v),
        BoolF("pinKeepOriginalOnDrop", s => s.PinKeepOriginalOnDrop, (s, v) => s.PinKeepOriginalOnDrop = v),
        new("pinBackgroundMode",
            (s, n) => s.PinBackgroundMode = PinBackgrounds.Parse(Json.String(n)) ?? Defaults.PinBackgroundMode,
            s => PinBackgrounds.Name(s.PinBackgroundMode)),
        BoolF("pinIgnoreHtml", s => s.PinIgnoreHtml, (s, v) => s.PinIgnoreHtml = v),
        BoolF("textToImage", s => s.TextToImage, (s, v) => s.TextToImage = v),
        BoolF("neverPinFilePaths", s => s.NeverPinFilePaths, (s, v) => s.NeverPinFilePaths = v),
        IntF("textPinMargin", 0, 200, s => s.TextPinMargin, (s, v) => s.TextPinMargin = v),
        IntF("textPinMaxWidth", 50, 10000, s => s.TextPinMaxWidth, (s, v) => s.TextPinMaxWidth = v),
        IntF("textPinFontSize", 6, 200, s => s.TextPinFontSize, (s, v) => s.TextPinFontSize = v),
        BoolF("autoBackup", s => s.AutoBackup, (s, v) => s.AutoBackup = v),
        IntF("imageQuality", -1, 100, s => s.ImageQuality, (s, v) => s.ImageQuality = v),
        StrF("fileNameTemplate", s => s.FileNameTemplate, (s, v) => s.FileNameTemplate = v),
        StrF("quickSaveFolder", s => s.QuickSaveFolder, (s, v) => s.QuickSaveFolder = v),
        BoolF("quickSaveNotification", s => s.QuickSaveNotification, (s, v) => s.QuickSaveNotification = v),
        BoolF("autoSave", s => s.AutoSave, (s, v) => s.AutoSave = v),
        StrF("autoSaveFolder", s => s.AutoSaveFolder, (s, v) => s.AutoSaveFolder = v),
        BoolF("rememberLastExtension", s => s.RememberLastExtension, (s, v) => s.RememberLastExtension = v),
        StrF("lastExtension", s => s.LastExtension, (s, v) => s.LastExtension = v),
        BoolF("hotkeysEnabled", s => s.HotkeysEnabled, (s, v) => s.HotkeysEnabled = v),
        BoolF("allowSimpleHotkeys", s => s.AllowSimpleHotkeys, (s, v) => s.AllowSimpleHotkeys = v),
        new("hotCorners",
            (s, n) => s.HotCorners = ReadTexts(n),
            s => new JsonObject(s.HotCorners.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value)))),
        BoolF("hotCornersEnabled", s => s.HotCornersEnabled, (s, v) => s.HotCornersEnabled = v),
        BoolF("checkForUpdates", s => s.CheckForUpdates, (s, v) => s.CheckForUpdates = v),
        StrF("language", s => s.Language, (s, v) => s.Language = v),
        StrListF("detectExcludeProcesses", s => s.DetectExcludeProcesses, (s, v) => s.DetectExcludeProcesses = v),
        new("hotkeys",
            (s, n) =>
            {
                if (n is not JsonObject hotkeys) return;
                foreach (var (action, key) in hotkeys) s.SetHotkey(action, key);
            },
            s => s.ReadHotkeys()),
    ];

    private static readonly Dictionary<string, Field> FieldMap = Fields.ToDictionary(f => f.Key, StringComparer.Ordinal);
    private static readonly Dictionary<string, JsonNode?> DefaultValues = Fields.ToDictionary(f => f.Key, f => f.Read(Defaults), StringComparer.Ordinal);

    private static Field BoolF(string key, Func<Settings, bool> get, Action<Settings, bool> set)
    {
        bool def = get(Defaults);
        return new(key, (s, n) => set(s, Json.Bool(n) ?? def), s => get(s));
    }

    private static Field IntF(string key, int min, int max, Func<Settings, int> get, Action<Settings, int> set)
    {
        int def = get(Defaults);
        return new(key, (s, n) => set(s, Json.Int(n, def, min, max)), s => get(s), Range: (min, max));
    }

    private static Field StrF(string key, Func<Settings, string> get, Action<Settings, string> set)
    {
        string def = get(Defaults);
        return new(key, (s, n) => set(s, Json.String(n) ?? def), s => get(s));
    }

    private static Field ActionF(string key, Func<Settings, CaptureAction> get, Action<Settings, CaptureAction> set)
    {
        var def = get(Defaults);
        return new(key, (s, n) => set(s, ParseAction(Json.String(n), def)), s => ActionName(get(s)));
    }

    private static Field StrListF(string key, Func<Settings, List<string>> get, Action<Settings, List<string>> set)
    {
        var def = get(Defaults);
        return new(key, (s, n) => set(s, ReadStrings(n, def)), s => new JsonArray([.. get(s).Select(f => (JsonNode?)f)]), IsTextList: true);
    }

    /// <summary>Reads the file's text. Throws <see cref="JsonException"/> only when it is not a JSON object at all.</summary>
    public static Settings FromJson(string json)
    {
        try
        {
            return JsonNode.Parse(json, documentOptions: Json.ReadOptions) is JsonObject file
                ? FromObject(file)
                : throw new JsonException("The settings file is not a JSON object");
        }
        catch (ArgumentException ex)
        {
            throw new JsonException("Invalid UTF-16 or a key given twice in settings JSON", ex);
        }
    }

    /// <summary>The file's text: <c>version</c>, the values that differ from the defaults, then the keys this build does not know.</summary>
    public string ToJson() => ToObject().ToJsonString(Json.WriteOptions);

    private static Settings FromObject(JsonObject file)
    {
        var settings = new Settings();
        foreach (var (key, value) in file) settings.Set(key, value);
        return settings;
    }

    private JsonObject ToObject()
    {
        var file = new JsonObject { ["version"] = _version };
        foreach (var field in Fields)
            if (field.Read(this) is var value && !JsonNode.DeepEquals(value, DefaultValues[field.Key])) file[field.Key] = value;
        foreach (var (key, value) in _unknown) file[key] = value?.DeepClone();
        return file;
    }

    private void Set(string key, JsonNode? value)
    {
        if (FieldMap.TryGetValue(key, out var field)) field.Apply(this, value);
        else if (key == "version") _version = Json.Int(value, CurrentVersion, CurrentVersion, int.MaxValue);
        else _unknown[key] = value?.DeepClone();
    }

    private void SetHotkey(string action, JsonNode? value)
    {
        if (HotkeySettings.Actions.Contains(action)) Hotkeys[action] = Json.String(value) ?? DefaultHotkeys[action];
        else _unknownHotkeys[action] = value?.DeepClone();
    }

    /// <summary>The hotkeys that differ from the defaults, and those this build does not know.</summary>
    private JsonObject ReadHotkeys()
    {
        var hotkeys = new JsonObject();
        foreach (string action in HotkeySettings.Actions)
            if (Hotkeys[action] != DefaultHotkeys[action]) hotkeys[action] = Hotkeys[action];
        foreach (var (key, value) in _unknownHotkeys) hotkeys[key] = value?.DeepClone();
        return hotkeys;
    }

    /// <summary>An independent copy, unknown keys included.</summary>
    public Settings Clone() => FromObject(ToObject());

    /// <summary>
    /// A copy of these settings that also has what changed between two others: a key that is the
    /// same in both stays as it is here. Hotkeys and corners count one by one.
    /// </summary>
    public Settings WithChanges(Settings before, Settings after)
    {
        var result = ToObject();
        CarryOver(before.ToObject(), after.ToObject(), result);
        return FromObject(result);
    }

    private static void CarryOver(JsonObject before, JsonObject after, JsonObject onto)
    {
        foreach (string key in before.Concat(after).Select(p => p.Key).Distinct().ToList())
        {
            bool was = before.TryGetPropertyValue(key, out var old), stays = after.TryGetPropertyValue(key, out var now);
            if (was == stays && JsonNode.DeepEquals(old, now)) continue;
            if ((!was || old is JsonObject) && (!stays || now is JsonObject))
            {
                if (onto[key] is not JsonObject inner) onto[key] = inner = new JsonObject();
                CarryOver(old as JsonObject ?? new(), now as JsonObject ?? new(), inner);
                if (!stays && inner.Count == 0) onto.Remove(key);
            }
            else if (stays) onto[key] = now?.DeepClone();
            else onto.Remove(key);
        }
    }

    // ---- Access by key, for the preferences window ----

    private const string HotkeyPrefix = "hotkeys.", CornerPrefix = "hotCorners.";

    /// <summary>
    /// The value of one key of the file as JSON, or null for a key this build does not know.
    /// "hotkeys.NAME" is one hotkey and "hotCorners.NAME" one corner's command line.
    /// </summary>
    public JsonNode? Value(string key)
    {
        if (key.StartsWith(HotkeyPrefix, StringComparison.Ordinal))
            return key[HotkeyPrefix.Length..] is var action && HotkeySettings.Actions.Contains(action) ? Hotkeys[action] : null;
        if (key.StartsWith(CornerPrefix, StringComparison.Ordinal))
            return HotCorners.GetValueOrDefault(key[CornerPrefix.Length..], "");
        if (!FieldMap.TryGetValue(key, out var field)) return null;
        var value = field.Read(this);
        return field.IsTextList ? string.Join(", ", value!.AsArray().Select(t => t!.GetValue<string>())) : value;
    }

    /// <summary>The smallest and the largest value of a key that holds a number.</summary>
    public static (int Min, int Max) Range(string key) => FieldMap[key].Range;

    /// <summary>
    /// A copy with some keys changed, named as for <see cref="Value"/>. The values go through the
    /// same lenient reading as the file: numbers are clamped, a value of the wrong type becomes
    /// the default. An empty corner command removes the corner.
    /// </summary>
    public Settings With(IEnumerable<KeyValuePair<string, JsonNode?>> changes)
    {
        var copy = Clone();
        foreach (var (key, value) in changes)
        {
            if (key.StartsWith(HotkeyPrefix, StringComparison.Ordinal))
            {
                copy.SetHotkey(key[HotkeyPrefix.Length..], value);
            }
            else if (key.StartsWith(CornerPrefix, StringComparison.Ordinal))
            {
                string corner = key[CornerPrefix.Length..];
                if (Json.String(value)?.Trim() is { Length: > 0 } command) copy.HotCorners[corner] = command;
                else copy.HotCorners.Remove(corner);
            }
            else if (FieldMap.TryGetValue(key, out var field) && field.IsTextList && Json.String(value) is { } line)
            {
                field.Apply(copy, new JsonArray([.. line.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => (JsonNode?)t)]));
            }
            else
            {
                copy.Set(key, value);
            }
        }
        return copy;
    }

    // ---- Lenient reading ----

    private static List<string> ReadStrings(JsonNode? node, List<string> standard) =>
        node is JsonArray a
            ? [.. a.OfType<JsonValue>().Where(v => v.GetValueKind() == JsonValueKind.String).Select(v => v.GetValue<string>())]
            : [.. standard];

    /// <summary>An object of texts; entries that are not text are left out.</summary>
    private static Dictionary<string, string> ReadTexts(JsonNode? node)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node is JsonObject map)
            foreach (var (name, value) in map)
                if (Json.String(value) is { } text) result[name] = text;
        return result;
    }

    /// <summary>Entries without a name or with a size that is not a positive whole number are dropped.</summary>
    private static List<RegionPreset> ReadPresets(JsonNode? node)
    {
        var result = new List<RegionPreset>();
        if (node is not JsonArray list) return result;
        foreach (var itemNode in list)
        {
            if (itemNode is not JsonObject item) continue;
            string name = (Json.String(item["name"]) ?? "").Trim();
            int width = Json.Int(item["width"], 0, 0, RegionPreset.MaxSide);
            int height = Json.Int(item["height"], 0, 0, RegionPreset.MaxSide);
            if (name.Length > 0 && width > 0 && height > 0) result.Add(new RegionPreset(name, width, height));
        }
        return result;
    }

    private static CaptureAction ParseAction(string? name, CaptureAction standard) => name switch
    {
        "copy" => CaptureAction.Copy,
        "pin" => CaptureAction.Pin,
        "save" => CaptureAction.Save,
        "quickSave" => CaptureAction.QuickSave,
        "none" => CaptureAction.None,
        _ => standard,
    };

    private static string ActionName(CaptureAction action) => action switch
    {
        CaptureAction.Pin => "pin",
        CaptureAction.Save => "save",
        CaptureAction.QuickSave => "quickSave",
        CaptureAction.None => "none",
        _ => "copy",
    };
}

/// <summary>Global hotkeys in the notation of <see cref="Hotkey"/>. An empty string means "not set".</summary>
public sealed class HotkeySettings
{
    /// <summary>The action names used as keys in the file.</summary>
    public static readonly string[] Actions = ["capture", "captureAndCopy", "scrollCapture", "customCapture", "pin", "togglePins", "toggleClickThrough", "switchGroup"];

    public string Capture { get; set; } = "F1";
    public string CaptureAndCopy { get; set; } = "Mod+F1";
    /// <summary>Starts a scrolling capture (spec 01 §1.15). Not set by default.</summary>
    public string ScrollCapture { get; set; } = "";
    /// <summary>Opens the custom capture dialog (spec 04 §4.2).</summary>
    public string CustomCapture { get; set; } = "Shift+F1";
    public string Pin { get; set; } = "F3";
    public string TogglePins { get; set; } = "Shift+F3";

    /// <summary>Switches to the next pin group (spec 03 §3.5).</summary>
    public string SwitchGroup { get; set; } = "Mod+F3";

    /// <summary>Toggles click-through for the pin under the pointer (spec 03 §3.3). Not set by default.</summary>
    public string ToggleClickThrough { get; set; } = "";

    /// <summary>The hotkey of an action, by its name in <see cref="Actions"/>.</summary>
    public string this[string action]
    {
        get => action switch
        {
            "capture" => Capture,
            "captureAndCopy" => CaptureAndCopy,
            "scrollCapture" => ScrollCapture,
            "customCapture" => CustomCapture,
            "pin" => Pin,
            "togglePins" => TogglePins,
            "switchGroup" => SwitchGroup,
            "toggleClickThrough" => ToggleClickThrough,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        set
        {
            switch (action)
            {
                case "capture": Capture = value; break;
                case "captureAndCopy": CaptureAndCopy = value; break;
                case "scrollCapture": ScrollCapture = value; break;
                case "customCapture": CustomCapture = value; break;
                case "pin": Pin = value; break;
                case "togglePins": TogglePins = value; break;
                case "switchGroup": SwitchGroup = value; break;
                case "toggleClickThrough": ToggleClickThrough = value; break;
                default: throw new ArgumentOutOfRangeException(nameof(action));
            }
        }
    }
}

/// <summary>A named size for the selection (spec 01 §1.4, 05 §5.5), in the units the command line uses.</summary>
public sealed record RegionPreset(string Name, int Width, int Height)
{
    public const int MaxSide = 100000;
}

/// <summary>What Enter, a double click or a middle click does with the selection (spec 05 §5.5).</summary>
public enum CaptureAction
{
    Copy,
    Pin,
    Save,
    QuickSave,
    None,
}

/// <summary>Folder settings (spec 05 §5.5): "~" at the start is the user's home, environment variables are expanded.</summary>
public static class SettingsFolder
{
    /// <param name="setting">The folder as written in the settings.</param>
    /// <param name="home">The user's home folder.</param>
    /// <param name="knownFolder">
    /// Where Windows really keeps a well-known folder such as "Desktop" or "Pictures" (it can be
    /// moved, to OneDrive for example), or null to use the plain path under the home folder.
    /// </param>
    public static string Resolve(string setting, string home, Func<string, string?>? knownFolder = null)
    {
        string path = Environment.ExpandEnvironmentVariables((setting ?? "").Trim());
        if (path.Length == 0 || path.Contains('\0'))
            return Path.GetFullPath(home);

        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            string rest = path.Length > 2 ? path[2..] : "";
            string normalizedRest = rest.Replace('/', Path.DirectorySeparatorChar);
            // Prevent "~/C:/Windows" or "~/\\server\share" from discarding home via Path.Combine.
            if (Path.IsPathRooted(normalizedRest))
            {
                path = home;
            }
            else if (normalizedRest.Length > 0 && knownFolder is not null)
            {
                int sep = normalizedRest.IndexOf(Path.DirectorySeparatorChar);
                string head = sep < 0 ? normalizedRest : normalizedRest[..sep];
                string tail = sep < 0 ? "" : normalizedRest[(sep + 1)..].TrimStart(Path.DirectorySeparatorChar);
                if (knownFolder(head) is { Length: > 0 } known)
                    path = tail.Length == 0 || Path.IsPathRooted(tail) ? known : Path.Combine(known, tail);
                else
                    path = Path.Combine(home, normalizedRest);
            }
            else
            {
                path = normalizedRest.Length == 0 ? home : Path.Combine(home, normalizedRest);
            }
        }

        try
        {
            return Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Path.GetFullPath(home);
        }
    }
}
