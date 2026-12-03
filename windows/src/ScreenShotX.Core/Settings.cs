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
    private JsonObject _unknown = new();
    private JsonObject _unknownHotkeys = new();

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
    /// <summary>The cross lines are never shown, whatever Alt does.</summary>
    public bool CrossLinesDisabled { get; set; }
    /// <summary>Named sizes for the selection (spec 01 §1.4).</summary>
    public List<RegionPreset> RegionPresets { get; set; } = [];
    public int MaxHistoryRecords { get; set; } = 20;
    public int MaxHistoryAreas { get; set; } = 8;
    public bool PlaySoundOnCopy { get; set; }
    public bool PlaySoundOnQuickSave { get; set; }
    /// <summary>A .wav file played instead of the system's default sound; empty for the default. Windows only.</summary>
    public string SoundFile { get; set; } = "";
    public CaptureAction EnterAction { get; set; } = CaptureAction.Copy;
    public CaptureAction DoubleClickAction { get; set; } = CaptureAction.Copy;
    public CaptureAction MiddleClickAction { get; set; } = CaptureAction.Pin;
    public bool WheelChangesStrokeWidth { get; set; } = true;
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
    public bool PinEdgeResize { get; set; } = true;
    public bool PinDuplicateCheck { get; set; } = true;
    public bool PinMultiSelectIncludesActive { get; set; }
    public bool PinConfirmCloseMultiple { get; set; } = true;
    public bool PinConfirmDestroyMultiple { get; set; } = true;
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
    /// <summary>Windows: a press of the Windows key on its own does nothing while a capture is open.</summary>
    public bool BlockWinKey { get; set; }
    /// <summary>Windows: programs (file names such as "app.exe") whose windows are not offered as a region.</summary>
    public List<string> DetectExcludeProcesses { get; set; } = [];
    /// <summary>Windows: programs whose interface elements are found without asking the program itself.</summary>
    public List<string> DetectConservativeProcesses { get; set; } = [];

    /// <summary>The keys that hold a list of texts; the preferences window shows each as one line.</summary>
    private static readonly string[] TextLists = ["colorFormats", "detectExcludeProcesses", "detectConservativeProcesses"];

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        // Hand-edited files on Windows may carry comments and trailing commas (spec 05 §5.5).
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    // Hotkeys contain "+", and paths may contain any script: write them as they are, not as \u escapes.
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Reads the file's text. Throws <see cref="JsonException"/> only when it is not a JSON object at all.</summary>
    public static Settings FromJson(string json)
    {
        if (JsonNode.Parse(json, documentOptions: ReadOptions) is not JsonObject file)
            throw new JsonException("The settings file is not a JSON object");

        var s = new Settings();
        s.DetectWindows = Bool(file, "detectWindows", s.DetectWindows);
        s.DetectElements = Bool(file, "detectElements", s.DetectElements);
        s.CaptureCursor = Bool(file, "captureCursor", s.CaptureCursor);
        s.CancelOnDeactivate = Bool(file, "cancelOnDeactivate", s.CancelOnDeactivate);
        s.ConfirmOnEscape = Bool(file, "confirmOnEscape", s.ConfirmOnEscape);
        s.SelectionBorderWidth = Int(file, "selectionBorderWidth", s.SelectionBorderWidth, 1, 10);
        s.ShowAnchors = Bool(file, "showAnchors", s.ShowAnchors);
        s.ShowKeyTips = Bool(file, "showKeyTips", s.ShowKeyTips);
        s.CrossLinesOnStart = Bool(file, "crossLinesOnStart", s.CrossLinesOnStart);
        s.CrossLinesDisabled = Bool(file, "crossLinesDisabled", s.CrossLinesDisabled);
        s.RegionPresets = Presets(file, "regionPresets");
        s.MaxHistoryRecords = Int(file, "maxHistoryRecords", s.MaxHistoryRecords, 0, 1000);
        s.MaxHistoryAreas = Int(file, "maxHistoryAreas", s.MaxHistoryAreas, 1, 100);
        s.PlaySoundOnCopy = Bool(file, "playSoundOnCopy", s.PlaySoundOnCopy);
        s.PlaySoundOnQuickSave = Bool(file, "playSoundOnQuickSave", s.PlaySoundOnQuickSave);
        s.SoundFile = String(file, "soundFile", s.SoundFile);
        s.EnterAction = Action(file, "enterAction", s.EnterAction);
        s.DoubleClickAction = Action(file, "doubleClickAction", s.DoubleClickAction);
        s.MiddleClickAction = Action(file, "middleClickAction", s.MiddleClickAction);
        s.WheelChangesStrokeWidth = Bool(file, "wheelChangesStrokeWidth", s.WheelChangesStrokeWidth);
        s.ColorFormats = Strings(file, "colorFormats", s.ColorFormats);
        s.UppercaseHex = Bool(file, "uppercaseHex", s.UppercaseHex);
        s.OmitHexHash = Bool(file, "omitHexHash", s.OmitHexHash);
        s.PinShadow = Bool(file, "pinShadow", s.PinShadow);
        s.PinDefaultOpacity = Int(file, "pinDefaultOpacity", s.PinDefaultOpacity, 10, 100);
        s.PinUseCapturePosition = Bool(file, "pinUseCapturePosition", s.PinUseCapturePosition);
        s.PinZoomAtPointer = Bool(file, "pinZoomAtPointer", s.PinZoomAtPointer);
        s.PinSmoothScaling = Bool(file, "pinSmoothScaling", s.PinSmoothScaling);
        s.PinOnAllSpaces = Bool(file, "pinOnAllSpaces", s.PinOnAllSpaces);
        s.PinActivateOnCreate = Bool(file, "pinActivateOnCreate", s.PinActivateOnCreate);
        s.MaxRecoverableClosedPins = Int(file, "maxRecoverableClosedPins", s.MaxRecoverableClosedPins, 0, 100);
        s.ThumbnailSize = Int(file, "thumbnailSize", s.ThumbnailSize, 1, 500);
        s.PinSnapDistance = Int(file, "pinSnapDistance", s.PinSnapDistance, 0, 200);
        s.PinFlashOnGroupSwitch = Bool(file, "pinFlashOnGroupSwitch", s.PinFlashOnGroupSwitch);
        s.PinKeepOriginalOnDrop = Bool(file, "pinKeepOriginalOnDrop", s.PinKeepOriginalOnDrop);
        s.PinBackgroundMode = PinBackgrounds.Parse(String(file, "pinBackgroundMode", "")) ?? s.PinBackgroundMode;
        s.PinIgnoreHtml = Bool(file, "pinIgnoreHtml", s.PinIgnoreHtml);
        s.PinEdgeResize = Bool(file, "pinEdgeResize", s.PinEdgeResize);
        s.PinDuplicateCheck = Bool(file, "pinDuplicateCheck", s.PinDuplicateCheck);
        s.PinMultiSelectIncludesActive = Bool(file, "pinMultiSelectIncludesActive", s.PinMultiSelectIncludesActive);
        s.PinConfirmCloseMultiple = Bool(file, "pinConfirmCloseMultiple", s.PinConfirmCloseMultiple);
        s.PinConfirmDestroyMultiple = Bool(file, "pinConfirmDestroyMultiple", s.PinConfirmDestroyMultiple);
        s.TextToImage = Bool(file, "textToImage", s.TextToImage);
        s.NeverPinFilePaths = Bool(file, "neverPinFilePaths", s.NeverPinFilePaths);
        s.TextPinMargin = Int(file, "textPinMargin", s.TextPinMargin, 0, 200);
        s.TextPinMaxWidth = Int(file, "textPinMaxWidth", s.TextPinMaxWidth, 50, 10000);
        s.TextPinFontSize = Int(file, "textPinFontSize", s.TextPinFontSize, 6, 200);
        s.AutoBackup = Bool(file, "autoBackup", s.AutoBackup);
        s.ImageQuality = Int(file, "imageQuality", s.ImageQuality, -1, 100);
        s.FileNameTemplate = String(file, "fileNameTemplate", s.FileNameTemplate);
        s.QuickSaveFolder = String(file, "quickSaveFolder", s.QuickSaveFolder);
        s.QuickSaveNotification = Bool(file, "quickSaveNotification", s.QuickSaveNotification);
        s.AutoSave = Bool(file, "autoSave", s.AutoSave);
        s.AutoSaveFolder = String(file, "autoSaveFolder", s.AutoSaveFolder);
        s.RememberLastExtension = Bool(file, "rememberLastExtension", s.RememberLastExtension);
        s.LastExtension = String(file, "lastExtension", s.LastExtension);
        s.HotkeysEnabled = Bool(file, "hotkeysEnabled", s.HotkeysEnabled);
        s.AllowSimpleHotkeys = Bool(file, "allowSimpleHotkeys", s.AllowSimpleHotkeys);
        s.HotCorners = Texts(file, "hotCorners");
        s.HotCornersEnabled = Bool(file, "hotCornersEnabled", s.HotCornersEnabled);
        s.CheckForUpdates = Bool(file, "checkForUpdates", s.CheckForUpdates);
        s.Language = String(file, "language", s.Language);
        s.BlockWinKey = Bool(file, "blockWinKey", s.BlockWinKey);
        s.DetectExcludeProcesses = Strings(file, "detectExcludeProcesses", s.DetectExcludeProcesses);
        s.DetectConservativeProcesses = Strings(file, "detectConservativeProcesses", s.DetectConservativeProcesses);

        if (file["hotkeys"] is JsonObject hotkeys)
        {
            var h = s.Hotkeys;
            h.Capture = String(hotkeys, "capture", h.Capture);
            h.CaptureAndCopy = String(hotkeys, "captureAndCopy", h.CaptureAndCopy);
            h.CustomCapture = String(hotkeys, "customCapture", h.CustomCapture);
            h.Pin = String(hotkeys, "pin", h.Pin);
            h.TogglePins = String(hotkeys, "togglePins", h.TogglePins);
            h.SwitchGroup = String(hotkeys, "switchGroup", h.SwitchGroup);
            h.ToggleClickThrough = String(hotkeys, "toggleClickThrough", h.ToggleClickThrough);
            h.PasteAsImage = String(hotkeys, "pasteAsImage", h.PasteAsImage);
            h.PasteAsText = String(hotkeys, "pasteAsText", h.PasteAsText);
            s._unknownHotkeys = Unknown(hotkeys, HotkeySettings.Actions);
        }

        var known = new Settings().Values();
        s._unknown = Unknown(file, [.. known.Select(p => p.Key), "version", "hotkeys"]);
        return s;
    }

    /// <summary>The file's text: <c>version</c>, the values that differ from the defaults, then the keys this build does not know.</summary>
    public string ToJson()
    {
        var result = new JsonObject { ["version"] = CurrentVersion };
        var defaults = new Settings().Values();
        foreach (var (key, value) in Values())
            if (!JsonNode.DeepEquals(value, defaults[key])) result[key] = value?.DeepClone();

        var hotkeys = new JsonObject();
        var standard = new HotkeySettings();
        foreach (string action in HotkeySettings.Actions)
            if (Hotkeys[action] != standard[action]) hotkeys[action] = Hotkeys[action];
        foreach (var (key, value) in _unknownHotkeys) hotkeys[key] = value?.DeepClone();
        if (hotkeys.Count > 0) result["hotkeys"] = hotkeys;

        foreach (var (key, value) in _unknown) result[key] = value?.DeepClone();
        return result.ToJsonString(WriteOptions);
    }

    /// <summary>An independent copy, unknown keys included.</summary>
    public Settings Clone() => FromJson(ToJson());

    // Every key except the version and the hotkeys, in the order of the spec's table.
    private JsonObject Values() => new()
    {
        ["detectWindows"] = DetectWindows,
        ["detectElements"] = DetectElements,
        ["captureCursor"] = CaptureCursor,
        ["cancelOnDeactivate"] = CancelOnDeactivate,
        ["confirmOnEscape"] = ConfirmOnEscape,
        ["selectionBorderWidth"] = SelectionBorderWidth,
        ["showAnchors"] = ShowAnchors,
        ["showKeyTips"] = ShowKeyTips,
        ["crossLinesOnStart"] = CrossLinesOnStart,
        ["crossLinesDisabled"] = CrossLinesDisabled,
        ["regionPresets"] = new JsonArray([.. RegionPresets.Select(p => (JsonNode?)new JsonObject { ["name"] = p.Name, ["width"] = p.Width, ["height"] = p.Height })]),
        ["maxHistoryRecords"] = MaxHistoryRecords,
        ["maxHistoryAreas"] = MaxHistoryAreas,
        ["playSoundOnCopy"] = PlaySoundOnCopy,
        ["playSoundOnQuickSave"] = PlaySoundOnQuickSave,
        ["soundFile"] = SoundFile,
        ["enterAction"] = ActionName(EnterAction),
        ["doubleClickAction"] = ActionName(DoubleClickAction),
        ["middleClickAction"] = ActionName(MiddleClickAction),
        ["wheelChangesStrokeWidth"] = WheelChangesStrokeWidth,
        ["colorFormats"] = new JsonArray([.. ColorFormats.Select(f => (JsonNode?)f)]),
        ["uppercaseHex"] = UppercaseHex,
        ["omitHexHash"] = OmitHexHash,
        ["pinShadow"] = PinShadow,
        ["pinDefaultOpacity"] = PinDefaultOpacity,
        ["pinUseCapturePosition"] = PinUseCapturePosition,
        ["pinZoomAtPointer"] = PinZoomAtPointer,
        ["pinSmoothScaling"] = PinSmoothScaling,
        ["pinOnAllSpaces"] = PinOnAllSpaces,
        ["pinActivateOnCreate"] = PinActivateOnCreate,
        ["maxRecoverableClosedPins"] = MaxRecoverableClosedPins,
        ["thumbnailSize"] = ThumbnailSize,
        ["pinSnapDistance"] = PinSnapDistance,
        ["pinFlashOnGroupSwitch"] = PinFlashOnGroupSwitch,
        ["pinKeepOriginalOnDrop"] = PinKeepOriginalOnDrop,
        ["pinBackgroundMode"] = PinBackgrounds.Name(PinBackgroundMode),
        ["pinIgnoreHtml"] = PinIgnoreHtml,
        ["pinEdgeResize"] = PinEdgeResize,
        ["pinDuplicateCheck"] = PinDuplicateCheck,
        ["pinMultiSelectIncludesActive"] = PinMultiSelectIncludesActive,
        ["pinConfirmCloseMultiple"] = PinConfirmCloseMultiple,
        ["pinConfirmDestroyMultiple"] = PinConfirmDestroyMultiple,
        ["textToImage"] = TextToImage,
        ["neverPinFilePaths"] = NeverPinFilePaths,
        ["textPinMargin"] = TextPinMargin,
        ["textPinMaxWidth"] = TextPinMaxWidth,
        ["textPinFontSize"] = TextPinFontSize,
        ["autoBackup"] = AutoBackup,
        ["imageQuality"] = ImageQuality,
        ["fileNameTemplate"] = FileNameTemplate,
        ["quickSaveFolder"] = QuickSaveFolder,
        ["quickSaveNotification"] = QuickSaveNotification,
        ["autoSave"] = AutoSave,
        ["autoSaveFolder"] = AutoSaveFolder,
        ["rememberLastExtension"] = RememberLastExtension,
        ["lastExtension"] = LastExtension,
        ["hotkeysEnabled"] = HotkeysEnabled,
        ["allowSimpleHotkeys"] = AllowSimpleHotkeys,
        ["hotCorners"] = new JsonObject(HotCorners.Select(c => KeyValuePair.Create(c.Key, (JsonNode?)c.Value))),
        ["hotCornersEnabled"] = HotCornersEnabled,
        ["checkForUpdates"] = CheckForUpdates,
        ["language"] = Language,
        ["blockWinKey"] = BlockWinKey,
        ["detectExcludeProcesses"] = new JsonArray([.. DetectExcludeProcesses.Select(f => (JsonNode?)f)]),
        ["detectConservativeProcesses"] = new JsonArray([.. DetectConservativeProcesses.Select(f => (JsonNode?)f)]),
    };

    // ---- Access by key, for the preferences window ----

    private const string HotkeyPrefix = "hotkeys.", CornerPrefix = "hotCorners.";

    /// <summary>
    /// The value of one key of the file as JSON, or null for a key this build does not know.
    /// "hotkeys.NAME" is one hotkey and "hotCorners.NAME" one corner's command line.
    /// </summary>
    public JsonNode? Value(string key)
    {
        if (key.StartsWith(HotkeyPrefix, StringComparison.Ordinal))
            return HotkeySettings.Actions.Contains(key[HotkeyPrefix.Length..]) ? Hotkeys[key[HotkeyPrefix.Length..]] : null;
        if (key.StartsWith(CornerPrefix, StringComparison.Ordinal))
            return HotCorners.GetValueOrDefault(key[CornerPrefix.Length..], "");
        // A list of texts is shown, and typed, as one line with commas (see With).
        if (TextLists.Contains(key) && Values()[key] is JsonArray list)
            return string.Join(", ", list.Select(item => item!.GetValue<string>()));
        return Values()[key]?.DeepClone();
    }

    /// <summary>
    /// A copy with some keys changed, named as for <see cref="Value"/>. The values go through the
    /// same lenient reading as the file: numbers are clamped, a value of the wrong type becomes
    /// the default. An empty corner command removes the corner.
    /// </summary>
    public Settings With(IEnumerable<KeyValuePair<string, JsonNode?>> changes)
    {
        var file = JsonNode.Parse(ToJson())!.AsObject();
        JsonObject Child(string name)
        {
            if (file[name] is not JsonObject child) file[name] = child = new JsonObject();
            return child;
        }
        foreach (var (key, value) in changes)
        {
            if (key.StartsWith(HotkeyPrefix, StringComparison.Ordinal))
                Child("hotkeys")[key[HotkeyPrefix.Length..]] = value?.DeepClone();
            else if (key.StartsWith(CornerPrefix, StringComparison.Ordinal))
            {
                if (value is JsonValue text && text.GetValueKind() == JsonValueKind.String && text.GetValue<string>().Trim().Length > 0)
                    Child("hotCorners")[key[CornerPrefix.Length..]] = text.GetValue<string>().Trim();
                else
                    Child("hotCorners").Remove(key[CornerPrefix.Length..]);
            }
            // A list of texts typed as one line (see Value) goes back into the file as a list.
            else if (TextLists.Contains(key) && value is JsonValue line && line.GetValueKind() == JsonValueKind.String)
                file[key] = new JsonArray([.. line.GetValue<string>().Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => (JsonNode?)t)]);
            else file[key] = value?.DeepClone();
        }
        return FromJson(file.ToJsonString());
    }

    // ---- Lenient reading ----

    private static bool Bool(JsonObject o, string key, bool standard) =>
        o[key] is JsonValue v && v.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? v.GetValue<bool>() : standard;

    /// <summary>A whole number, clamped into range. Anything else keeps the default.</summary>
    private static int Int(JsonObject o, string key, int standard, int min, int max)
    {
        if (o[key] is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return standard;
        double d = v.GetValue<double>();
        if (!double.IsFinite(d) || d != Math.Floor(d)) return standard;
        return (int)Math.Clamp(d, min, max);
    }

    private static string String(JsonObject o, string key, string standard) =>
        o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : standard;

    private static List<string> Strings(JsonObject o, string key, List<string> standard) =>
        o[key] is JsonArray a
            ? [.. a.OfType<JsonValue>().Where(v => v.GetValueKind() == JsonValueKind.String).Select(v => v.GetValue<string>())]
            : standard;

    /// <summary>An object of texts; entries that are not text are left out.</summary>
    private static Dictionary<string, string> Texts(JsonObject o, string key)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (o[key] is JsonObject map)
            foreach (var (name, value) in map)
                if (value is JsonValue v && v.GetValueKind() == JsonValueKind.String) result[name] = v.GetValue<string>();
        return result;
    }

    /// <summary>Entries without a name or with a size that is not a positive whole number are dropped.</summary>
    private static List<RegionPreset> Presets(JsonObject o, string key)
    {
        var result = new List<RegionPreset>();
        if (o[key] is not JsonArray list) return result;
        foreach (var node in list)
        {
            if (node is not JsonObject item) continue;
            string name = String(item, "name", "").Trim();
            int width = Int(item, "width", 0, 0, RegionPreset.MaxSide), height = Int(item, "height", 0, 0, RegionPreset.MaxSide);
            if (name.Length > 0 && width > 0 && height > 0) result.Add(new RegionPreset(name, width, height));
        }
        return result;
    }

    private static CaptureAction Action(JsonObject o, string key, CaptureAction standard) =>
        String(o, key, "") switch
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

    private static JsonObject Unknown(JsonObject o, IEnumerable<string> known)
    {
        var names = new HashSet<string>(known, StringComparer.Ordinal);
        var rest = new JsonObject();
        foreach (var (key, value) in o)
            if (!names.Contains(key)) rest[key] = value?.DeepClone();
        return rest;
    }
}

/// <summary>Global hotkeys in the notation of <see cref="Hotkey"/>. An empty string means "not set".</summary>
public sealed class HotkeySettings
{
    /// <summary>The action names used as keys in the file.</summary>
    public static readonly string[] Actions = ["capture", "captureAndCopy", "customCapture", "pin", "togglePins", "toggleClickThrough", "switchGroup", "pasteAsImage", "pasteAsText"];

    public string Capture { get; set; } = "F1";
    public string CaptureAndCopy { get; set; } = "Mod+F1";
    /// <summary>Opens the custom capture dialog (spec 04 §4.2).</summary>
    public string CustomCapture { get; set; } = "Shift+F1";
    public string Pin { get; set; } = "F3";
    public string TogglePins { get; set; } = "Shift+F3";

    /// <summary>Switches to the next pin group (spec 03 §3.5).</summary>
    public string SwitchGroup { get; set; } = "Mod+F3";

    /// <summary>Toggles click-through for the pin under the pointer (spec 03 §3.3). Not set by default.</summary>
    public string ToggleClickThrough { get; set; } = "";

    /// <summary>Pastes the clipboard's text into the program in front as a picture (spec 03 §3.8). Not set by default.</summary>
    public string PasteAsImage { get; set; } = "";

    /// <summary>Pastes the clipboard's formatted text there as plain text. Not set by default.</summary>
    public string PasteAsText { get; set; } = "";

    /// <summary>The hotkey of an action, by its name in <see cref="Actions"/>.</summary>
    public string this[string action]
    {
        get => action switch
        {
            "capture" => Capture,
            "captureAndCopy" => CaptureAndCopy,
            "customCapture" => CustomCapture,
            "pin" => Pin,
            "togglePins" => TogglePins,
            "switchGroup" => SwitchGroup,
            "toggleClickThrough" => ToggleClickThrough,
            "pasteAsImage" => PasteAsImage,
            "pasteAsText" => PasteAsText,
            _ => throw new ArgumentOutOfRangeException(nameof(action)),
        };
        set
        {
            switch (action)
            {
                case "capture": Capture = value; break;
                case "captureAndCopy": CaptureAndCopy = value; break;
                case "customCapture": CustomCapture = value; break;
                case "pin": Pin = value; break;
                case "togglePins": TogglePins = value; break;
                case "switchGroup": SwitchGroup = value; break;
                case "toggleClickThrough": ToggleClickThrough = value; break;
                case "pasteAsImage": PasteAsImage = value; break;
                case "pasteAsText": PasteAsText = value; break;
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
        string path = Environment.ExpandEnvironmentVariables(setting.Trim());
        if (path == "~" || path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal))
        {
            string rest = path.Length > 2 ? path[2..] : "";
            string? known = rest.Length > 0 && rest.IndexOfAny(['/', '\\']) < 0 ? knownFolder?.Invoke(rest) : null;
            path = known ?? Path.Combine(home, rest);
        }
        return Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar));
    }
}
