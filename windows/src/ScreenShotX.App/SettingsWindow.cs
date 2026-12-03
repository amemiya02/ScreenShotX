using System.Text.Json;
using System.Text.Json.Nodes;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.Shell;

namespace ScreenShotX.App;

/// <summary>
/// The preferences window (spec 05 §5.1, §5.6): one tab per page, built from standard system
/// controls out of the table in <see cref="Pages"/>. Nothing is applied until OK is pressed.
///
/// To show a setting, add one line to its page: <c>Check("key", label)</c>, <c>Number</c>,
/// <c>Text</c>, <c>Folder</c>, <c>Choice</c> or <c>HotkeyField</c>, with the key as it is named
/// in the settings file. The value is read and written through <see cref="Settings.Value"/> and
/// <see cref="Settings.With"/>, so ranges and defaults are those of the file format.
/// </summary>
internal sealed unsafe class SettingsWindow : FormWindow
{
    private const string ClassName = "ScreenShotX.Settings";
    private const int IdDefaults = 100, IdTabs = 101, FirstRowId = 200;
    private const string AutostartKey = "@autostart", AutostartAdminKey = "@autostartAdmin";

    // Layout, in device-independent units. A page has two columns of rows.
    private const int Margin = 14, ColumnWidth = 372, RowHeight = 30, RowsPerColumn = 13, TabsHeight = 28;
    private const int PageTop = 10 + TabsHeight + 10;
    private const int ContentWidth = Margin * 3 + ColumnWidth * 2;
    private const int ContentHeight = PageTop + RowsPerColumn * RowHeight + 8 + 28 + 12;

    private const uint HkmSetHotkey = PInvoke.WM_USER + 1, HkmGetHotkey = PInvoke.WM_USER + 2;
    private const uint TcmInsertItem = 0x133E, TcmGetCurSel = 0x130B, TcmSetCurSel = 0x130C;
    private const uint TcnSelChange = unchecked((uint)-551);

    // ---- The table ----

    private enum Kind { Check, Number, Text, Folder, Choice, Hotkey, ReadOnly, Note, Button, NextColumn }

    /// <summary>One row of a page. <see cref="Key"/> is the setting's name in the file, or empty for rows without a value.</summary>
    private sealed record Row(Kind Kind, string Key, string Label)
    {
        public (string Value, string Label)[] Choices { get; init; } = [];
        /// <summary>An emptied field means the default value, not an empty one.</summary>
        public bool EmptyMeansDefault { get; init; }
        /// <summary>How many rows of the column a note takes.</summary>
        public int Rows { get; init; } = 1;
        public int LabelWidth { get; init; } = 150;
        public Action<SettingsWindow>? Click { get; init; }
        public Func<string>? Content { get; init; }
        /// <summary>The row is only there when this holds as the window opens.</summary>
        public Func<bool>? When { get; init; }
    }

    private sealed record Page(string Title, Row[] Rows);

    private static Row Check(string key, string label) => new(Kind.Check, key, label);
    private static Row Number(string key, string label) => new(Kind.Number, key, label);
    private static Row Text(string key, string label, bool emptyMeansDefault = false, int labelWidth = 150) =>
        new(Kind.Text, key, label) { EmptyMeansDefault = emptyMeansDefault, LabelWidth = labelWidth };
    private static Row Folder(string key, string label) => new(Kind.Folder, key, label) { EmptyMeansDefault = true };
    private static Row Choice(string key, string label, params (string Value, string Label)[] choices) => new(Kind.Choice, key, label) { Choices = choices };
    private static Row HotkeyField(string key, string label) => new(Kind.Hotkey, key, label);
    private static Row ReadOnly(string label, Func<string> content) => new(Kind.ReadOnly, "", label) { Content = content };
    private static Row Note(string text, int rows = 1, Func<bool>? when = null) => new(Kind.Note, "", text) { Rows = rows, When = when };
    private static Row Button(string label, Action<SettingsWindow> click) => new(Kind.Button, "", label) { Click = click };
    private static Row NextColumn() => new(Kind.NextColumn, "", "");

    private static (string, string)[] CaptureActions =>
    [
        ("copy", Strings.ActionCopy), ("pin", Strings.ActionPin), ("save", Strings.ActionSave),
        ("quickSave", Strings.ActionQuickSave), ("none", Strings.ActionNone),
    ];

    /// <summary>"System" names the language it resolves to; each language is named in its own language (spec 05 §5.7).</summary>
    private static (string, string)[] LanguageChoices =>
    [
        (InterfaceLanguages.SystemSetting, string.Format(Strings.LanguageSystem, InterfaceLanguages.NativeName(Lang.SystemLanguage))),
        ("en", InterfaceLanguages.NativeName(InterfaceLanguage.English)),
        ("zh-Hans", InterfaceLanguages.NativeName(InterfaceLanguage.SimplifiedChinese)),
    ];

    /// <summary>
    /// Every page and what is on it. Only settings the app honours are listed (spec 05 §5.6);
    /// the lines commented out are settings of the file format that nothing reads yet.
    /// </summary>
    private static Page[] Pages =>
    [
        new(Strings.PageGeneral,
        [
            Choice("language", Strings.SettingsLanguage, LanguageChoices),
            Check(AutostartKey, Strings.SettingsAutostart),
            Check(AutostartAdminKey, Strings.SettingsAutostartAdmin),
            Check("autoBackup", Strings.SettingsAutoBackup),
            NextColumn(),
            ReadOnly(Strings.SettingsConfigFile, () => AppSettings.FilePath),
            Button(Strings.SettingsOpenFile, _ => OpenFile()),
            Button(Strings.SettingsOpenFolder, _ => Dialogs.Open(Path.GetDirectoryName(AppSettings.FilePath)!)),
            Button(Strings.SettingsOpenLog, _ => { if (Log.FilePath is { } log) Dialogs.Open(log); }),
            Note(Strings.SettingsReadOnlyNow, rows: 2, when: () => !AppSettings.CanWrite()),
        ]),
        new(Strings.PageCapture,
        [
            Check("detectWindows", Strings.SettingsDetectWindows),
            Check("captureCursor", Strings.SettingsCaptureCursor),
            Check("cancelOnDeactivate", Strings.SettingsCancelOnDeactivate),
            Check("wheelChangesStrokeWidth", Strings.SettingsWheelWidth),
            Check("playSoundOnCopy", Strings.SettingsSoundOnCopy),
            Check("uppercaseHex", Strings.SettingsHexUpper),
            Check("omitHexHash", Strings.SettingsOmitHexHash),
            Check("confirmOnEscape", Strings.SettingsConfirmOnEscape),
            Check("showAnchors", Strings.SettingsShowAnchors),
            Check("blockWinKey", Strings.SettingsBlockWinKey),
            Check("showKeyTips", Strings.SettingsShowKeyTips),
            Check("detectElements", Strings.SettingsDetectElements),
            Check("crossLinesOnStart", Strings.SettingsCrossLinesOnStart),
            // The left column is full here (RowsPerColumn): what follows must stay in the right one.
            NextColumn(),
            Check("crossLinesDisabled", Strings.SettingsCrossLinesDisabled),
            Choice("enterAction", Strings.SettingsEnterAction, CaptureActions),
            Choice("doubleClickAction", Strings.SettingsDoubleClickAction, CaptureActions),
            Choice("middleClickAction", Strings.SettingsMiddleClickAction, CaptureActions),
            Number("maxHistoryRecords", Strings.SettingsMaxHistoryRecords),
            Number("maxHistoryAreas", Strings.SettingsMaxHistoryAreas),
            Number("selectionBorderWidth", Strings.SettingsBorderWidth),
            Text("colorFormats", Strings.SettingsColorFormats, emptyMeansDefault: true),
            Text("detectExcludeProcesses", Strings.SettingsExcludeProcesses),
            Text("detectConservativeProcesses", Strings.SettingsConservativeProcesses),
            Note(Strings.SettingsCaptureListsHint, rows: 2),
        ]),
        new(Strings.PageOutput,
        [
            Folder("quickSaveFolder", Strings.SettingsQuickDirectory),
            Check("quickSaveNotification", Strings.SettingsQuickNotification),
            Check("playSoundOnQuickSave", Strings.SettingsSoundOnQuickSave),
            Check("autoSave", Strings.SettingsAutoSave),
            Folder("autoSaveFolder", Strings.SettingsAutoDirectory),
            Number("imageQuality", Strings.SettingsImageQuality),
            Check("rememberLastExtension", Strings.SettingsRememberExtension),
            NextColumn(),
            Text("fileNameTemplate", Strings.SettingsTemplate, emptyMeansDefault: true),
            Note(Strings.SettingsTemplateHint, rows: 3),
            Text("soundFile", Strings.SettingsSoundFile),
            Note(Strings.SettingsSoundFileHint, rows: 2),
        ]),
        new(Strings.PagePins,
        [
            Number("maxRecoverableClosedPins", Strings.SettingsRestorableRange),
            Number("pinDefaultOpacity", Strings.SettingsOpacityRange),
            Check("pinActivateOnCreate", Strings.SettingsPinActivate),
            Check("pinShadow", Strings.SettingsPinShadow),
            Check("pinUseCapturePosition", Strings.SettingsPinCapturePosition),
            Check("pinZoomAtPointer", Strings.SettingsPinZoomAtPointer),
            Check("pinSmoothScaling", Strings.SettingsPinSmoothScaling),
            Number("thumbnailSize", Strings.SettingsThumbnailSize),
            Check("textToImage", Strings.SettingsTextToImage),
            Check("neverPinFilePaths", Strings.SettingsNeverPinFilePaths),
            Number("textPinMargin", Strings.SettingsTextPinMargin),
            Number("textPinMaxWidth", Strings.SettingsTextPinMaxWidth),
            Number("textPinFontSize", Strings.SettingsTextPinFontSize),
            NextColumn(),
            Choice("pinBackgroundMode", Strings.SettingsPinBackground, ("transparent", Strings.PinBackgroundTransparent), ("pseudoTransparent", Strings.PinBackgroundPseudo),
                ("darkCheckerboard", Strings.PinBackgroundDark), ("lightCheckerboard", Strings.PinBackgroundLight)),
            Number("pinSnapDistance", Strings.SettingsPinSnapDistance),
            Check("pinEdgeResize", Strings.SettingsPinEdgeResize),
            Check("pinDuplicateCheck", Strings.SettingsPinDuplicateCheck),
            Check("pinKeepOriginalOnDrop", Strings.SettingsPinKeepOnDrop),
            Check("pinFlashOnGroupSwitch", Strings.SettingsPinFlash),
            Check("pinIgnoreHtml", Strings.SettingsPinIgnoreHtml),
            Check("pinMultiSelectIncludesActive", Strings.SettingsPinSelectActive),
            Check("pinConfirmCloseMultiple", Strings.SettingsPinConfirmClose),
            Check("pinConfirmDestroyMultiple", Strings.SettingsPinConfirmDestroy),
            Check("pinOnAllSpaces", Strings.SettingsPinAllDesktops),
            HotkeyField("hotkeys.pasteAsImage", Strings.CommandPasteAsImage),
            HotkeyField("hotkeys.pasteAsText", Strings.CommandPasteAsText),
        ]),
        new(Strings.PageHotkeys,
        [
            HotkeyField("hotkeys.capture", Strings.MenuSnip),
            HotkeyField("hotkeys.captureAndCopy", Strings.CommandSnipAndCopy),
            HotkeyField("hotkeys.customCapture", Strings.MenuCustomCapture),
            HotkeyField("hotkeys.pin", Strings.MenuPaste),
            HotkeyField("hotkeys.togglePins", Strings.MenuTogglePins),
            HotkeyField("hotkeys.toggleClickThrough", Strings.CommandClickThrough),
            HotkeyField("hotkeys.switchGroup", Strings.CommandSwitchGroup),
            NextColumn(),
            Check("hotkeysEnabled", Strings.SettingsHotkeysEnabled),
            Check("allowSimpleHotkeys", Strings.SettingsAllowSimple),
            Note(Strings.SettingsHotkeyHint, rows: 3),
        ]),
        new(Strings.PageCorners,
        [
            Check("hotCornersEnabled", Strings.SettingsCornersEnabled),
            Text("hotCorners.topLeft", Strings.CornerTopLeft, labelWidth: 90),
            Text("hotCorners.topRight", Strings.CornerTopRight, labelWidth: 90),
            Text("hotCorners.bottomLeft", Strings.CornerBottomLeft, labelWidth: 90),
            Text("hotCorners.bottomRight", Strings.CornerBottomRight, labelWidth: 90),
            NextColumn(),
            Note(Strings.SettingsCornerHint, rows: 5),
        ]),
        new(Strings.PageUpdates,
        [
            Check("checkForUpdates", Strings.SettingsCheckUpdates),
            Note(string.Format(Strings.SettingsVersion, Updater.Version)),
            Button(Strings.SettingsCheckNow, window => window._checkUpdates?.Invoke()),
            Note(Strings.SettingsUpdatePrivacy, rows: 2),
        ]),
    ];

    // ---- The window ----

    /// <summary>A row as built: its controls, and what its value looked like when it was last shown.</summary>
    private sealed class Built(Row row, int page, int index)
    {
        /// <summary>Replaced by the same row in the new language when the language changes.</summary>
        public Row Row { get; set; } = row;
        public int Page { get; } = page;
        /// <summary>Where the row is in its page's list.</summary>
        public int Index { get; } = index;
        public HWND Main;
        public List<HWND> All { get; } = new();
        /// <summary>For hotkey fields: what the control was given, to tell an untouched field from a changed one.</summary>
        public ushort HotkeyShown;
        /// <summary>What the control showed when it was filled; null when its value must be written whatever it is.</summary>
        public string? ShownState;
    }

    // Where the window was and which page it showed, for as long as the app runs (spec 05 §5.1).
    private static PointI? _lastPosition;
    private static int _lastPage;

    private readonly Action _applied;
    private readonly Action? _checkUpdates;
    private readonly List<Built> _rows = new();
    private readonly AutostartMode _autostartWas;
    private HWND _tabs;
    private int _page;

    private SettingsWindow(Action applied, Action? checkUpdates)
    {
        _applied = applied;
        _checkUpdates = checkUpdates;

        // Back where it was, unless that is no longer on any screen.
        var at = _lastPosition is { } last && Monitors.Enumerate().Any(m => m.Bounds.Contains(new PointI(last.X + 40, last.Y + 10))) ? _lastPosition : null;
        CreateForm(ClassName, () => Strings.SettingsTitle, ContentWidth, ContentHeight, at);
        Build();
        Show(AppSettings.Current, _rows);
        _autostartWas = Autostart.Current;
        ShowAutostart(_autostartWas);
        SelectPage(Math.Clamp(_lastPage, 0, Pages.Length - 1));
        ShowForm();
    }

    public static SettingsWindow? Current { get; private set; }

    /// <summary>Opens the window, or brings it to the front if it is already open.</summary>
    /// <param name="applied">Called after OK, when the new settings are in effect and written.</param>
    /// <param name="checkUpdates">What the "check now" button does.</param>
    public static void Open(Action applied, Action? checkUpdates = null)
    {
        if (Current is { } existing)
        {
            PInvoke.SetForegroundWindow(existing.Handle);
            return;
        }
        Current = new SettingsWindow(applied, checkUpdates);
    }

    public static void CloseIfOpen() => Current?.Destroy();

    // ---- Layout ----

    private void Build()
    {
        var pages = Pages;
        _tabs = Control("SysTabControl32", "", 0, 0, Margin, 10, ContentWidth - Margin * 2, TabsHeight, IdTabs);
        for (int i = 0; i < pages.Length; i++)
        {
            fixed (char* title = pages[i].Title)
            {
                var item = new TCITEMW { mask = TCITEMHEADERA_MASK.TCIF_TEXT, pszText = title };
                PInvoke.SendMessage(_tabs, TcmInsertItem, (WPARAM)(nuint)i, (LPARAM)(nint)(&item));
            }
        }

        for (int page = 0; page < pages.Length; page++)
        {
            int column = 0, line = 0;
            for (int index = 0; index < pages[page].Rows.Length; index++)
            {
                var row = pages[page].Rows[index];
                if (row.Kind == Kind.NextColumn)
                {
                    column++;
                    line = 0;
                    continue;
                }
                if (row.When is { } when && !when()) continue;
                // A full column flows over into the next one.
                if (line + row.Rows > RowsPerColumn)
                {
                    column++;
                    line = 0;
                }
                var built = new Built(row, page, index);
                BuildRow(built, Margin + column * (ColumnWidth + Margin), PageTop + line * RowHeight, FirstRowId + _rows.Count);
                _rows.Add(built);
                line += row.Rows;
            }
        }

        int bottom = ContentHeight - 12 - 28;
        Button(() => Strings.SettingsDefaultsPage, Margin, bottom, 150, IdDefaults);
        Button(() => Strings.SettingsOk, ContentWidth - Margin - 96 * 2 - 8, bottom, 96, IdOk, isDefault: true);
        Button(() => Strings.SettingsCancel, ContentWidth - Margin - 96, bottom, 96, IdCancel);
    }

    /// <summary>The interface language changed: tabs, labels and lists show the new wording; values stay as they are.</summary>
    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        const uint tcmSetItem = 0x133D;
        var pages = Pages;
        for (int i = 0; i < pages.Length; i++)
            fixed (char* title = pages[i].Title)
            {
                var item = new TCITEMW { mask = TCITEMHEADERA_MASK.TCIF_TEXT, pszText = title };
                PInvoke.SendMessage(_tabs, tcmSetItem, (WPARAM)(nuint)i, (LPARAM)(nint)(&item));
            }
        foreach (var built in _rows)
        {
            var row = pages[built.Page].Rows[built.Index];
            built.Row = row;
            switch (row.Kind)
            {
                case Kind.Check or Kind.Note or Kind.Button:
                    SetText(built.Main, row.Label);
                    break;
                case Kind.Choice:
                    SetText(built.All[0], row.Label);
                    SetEntries(built.Main, row.Choices.Select(c => c.Label));
                    break;
                default:
                    SetText(built.All[0], row.Label);
                    break;
            }
        }
    }

    private void BuildRow(Built built, int x, int y, int id)
    {
        var row = built.Row;
        int fieldX = x + 4 + row.LabelWidth + 4, fieldWidth = ColumnWidth - 8 - row.LabelWidth - 4;
        HWND FieldLabel(int width) => Label(row.Label, x + 4, y + 6, width, 20, visible: false);

        switch (row.Kind)
        {
            case Kind.Check:
                built.Main = CheckBox(row.Label, x + 4, y + 3, ColumnWidth - 8, id, visible: false);
                break;
            case Kind.Number:
                built.All.Add(FieldLabel(ColumnWidth - 8 - 84));
                built.Main = Edit(x + ColumnWidth - 4 - 80, y + 3, 80, id, visible: false);
                break;
            case Kind.Text:
                built.All.Add(FieldLabel(row.LabelWidth));
                built.Main = Edit(fieldX, y + 3, fieldWidth, id, visible: false);
                break;
            case Kind.ReadOnly:
                built.All.Add(FieldLabel(row.LabelWidth));
                built.Main = Edit(fieldX, y + 3, fieldWidth, id, EsReadOnly, visible: false);
                SetText(built.Main, row.Content?.Invoke() ?? "");
                break;
            case Kind.Folder:
                built.All.Add(FieldLabel(row.LabelWidth));
                built.Main = Edit(fieldX, y + 3, fieldWidth - 40, 0, visible: false);
                // The browse button carries the row's id; the field itself needs none.
                built.All.Add(Control("BUTTON", "…", 0, 0, fieldX + fieldWidth - 34, y + 3, 34, 24, id, tabStop: true, visible: false));
                break;
            case Kind.Choice:
                built.All.Add(FieldLabel(row.LabelWidth));
                built.Main = Combo(row.Choices.Select(c => c.Label), fieldX, y + 3, fieldWidth, id, visible: false);
                break;
            case Kind.Hotkey:
                built.All.Add(FieldLabel(row.LabelWidth));
                built.Main = Control("msctls_hotkey32", "", 0, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, fieldX, y + 3, fieldWidth, 24, id, tabStop: true, visible: false);
                break;
            case Kind.Note:
                built.Main = Label(row.Label, x + 4, y + 6, ColumnWidth - 8, row.Rows * RowHeight - 10, visible: false);
                break;
            case Kind.Button:
                built.Main = Button(row.Label, x + 4, y + 1, 180, id, visible: false);
                break;
        }
        built.All.Add(built.Main);
    }

    public int PageCount => Pages.Length;

    public int CurrentPage => _page;

    public void SelectPage(int page)
    {
        _page = page;
        PInvoke.SendMessage(_tabs, TcmSetCurSel, (WPARAM)(nuint)page, default);
        foreach (var row in _rows)
            foreach (var control in row.All)
                PInvoke.ShowWindow(control, row.Page == page ? SHOW_WINDOW_CMD.SW_SHOW : SHOW_WINDOW_CMD.SW_HIDE);
    }

    // ---- Values ----

    private static bool IsSetting(Row row) => row.Key.Length > 0 && row.Key[0] != '@';

    /// <summary>Puts the values of the given settings into the given rows.</summary>
    private void Show(Settings s, IEnumerable<Built> rows)
    {
        foreach (var built in rows)
        {
            var row = built.Row;
            if (!IsSetting(row)) continue;
            var value = s.Value(row.Key);
            // A key the settings do not know: the row stays, greyed out, so the mistake is seen.
            SetEnabled(built.Main, value is not null);
            if (value is null) continue;

            switch (row.Kind)
            {
                case Kind.Check:
                    SetChecked(built.Main, value.GetValueKind() == JsonValueKind.True);
                    break;
                case Kind.Number:
                case Kind.Text:
                case Kind.Folder:
                    SetText(built.Main, Plain(value));
                    break;
                case Kind.Choice:
                    SelectIndex(built.Main, Array.FindIndex(row.Choices, c => c.Value == Plain(value)));
                    break;
                case Kind.Hotkey:
                    built.HotkeyShown = Hotkey.TryParse(Plain(value), out var hotkey) ? ToControl(hotkey) : (ushort)0;
                    PInvoke.SendMessage(built.Main, HkmSetHotkey, (WPARAM)built.HotkeyShown, default);
                    break;
            }
            built.ShownState = State(built);
        }
    }

    /// <summary>What a row's control holds right now, as text, to tell whether the user changed it.</summary>
    private static string State(Built built) => built.Row.Kind switch
    {
        Kind.Check => IsChecked(built.Main) ? "1" : "0",
        Kind.Choice => SelectedIndex(built.Main).ToString(),
        Kind.Hotkey => PInvoke.SendMessage(built.Main, HkmGetHotkey, default, default).Value.ToString(),
        _ => TextOf(built.Main),
    };

    /// <summary>A JSON value as the text a field shows: a string without its quotes, anything else as written.</summary>
    private static string Plain(JsonNode value) =>
        value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

    /// <summary>
    /// What the user changed in the controls, as changes to the settings. Rows that were not
    /// touched are left out, so a setting changed elsewhere while the window was open (in the
    /// file, by hand) is not put back; so are fields that cannot be read.
    /// </summary>
    private Dictionary<string, JsonNode?> Read()
    {
        var current = AppSettings.Current;
        var standard = new Settings();
        var changes = new Dictionary<string, JsonNode?>();
        foreach (var built in _rows)
        {
            var row = built.Row;
            if (!IsSetting(row) || current.Value(row.Key) is not { } was) continue;
            if (built.ShownState is { } shown && shown == State(built)) continue;

            switch (row.Kind)
            {
                case Kind.Check:
                    changes[row.Key] = IsChecked(built.Main);
                    break;
                case Kind.Number:
                    if (int.TryParse(TextOf(built.Main).Trim(), out int number)) changes[row.Key] = number;
                    break;
                case Kind.Text:
                case Kind.Folder:
                    string text = TextOf(built.Main).Trim();
                    changes[row.Key] = text.Length == 0 && row.EmptyMeansDefault ? standard.Value(row.Key) : text;
                    break;
                case Kind.Choice:
                    int index = SelectedIndex(built.Main);
                    if (index >= 0 && index < row.Choices.Length) changes[row.Key] = Typed(row.Choices[index].Value, was);
                    break;
                case Kind.Hotkey:
                    ushort value = (ushort)PInvoke.SendMessage(built.Main, HkmGetHotkey, default, default).Value;
                    // An untouched field keeps its text: the control cannot show every key the file can name.
                    // A key the field accepts but the file has no name for leaves the hotkey as it was.
                    if (value == built.HotkeyShown) break;
                    if ((value & 0xFF) == 0) changes[row.Key] = "";
                    else if (FromControl(value) is { } typed) changes[row.Key] = typed.ToString();
                    break;
            }
        }
        return changes;
    }

    /// <summary>A choice's value in the JSON type the setting has.</summary>
    private static JsonNode? Typed(string value, JsonNode like) => like.GetValueKind() switch
    {
        JsonValueKind.Number when int.TryParse(value, out int number) => number,
        JsonValueKind.True or JsonValueKind.False => value == "true",
        _ => value,
    };

    private Built? Find(string key) => _rows.FirstOrDefault(r => r.Row.Key == key);

    private void ShowAutostart(AutostartMode mode)
    {
        if (Find(AutostartKey) is not { } start || Find(AutostartAdminKey) is not { } admin) return;
        SetChecked(start.Main, mode != AutostartMode.Off);
        SetChecked(admin.Main, mode == AutostartMode.Elevated);
        SetEnabled(admin.Main, mode != AutostartMode.Off);
    }

    private AutostartMode AutostartWanted =>
        Find(AutostartKey) is not { } start || Find(AutostartAdminKey) is not { } admin ? _autostartWas
        : !IsChecked(start.Main) ? AutostartMode.Off
        : IsChecked(admin.Main) ? AutostartMode.Elevated
        : AutostartMode.Plain;

    // The hotkey control packs the virtual key in the low byte and modifier flags above it:
    // 1 Shift, 2 Ctrl, 4 Alt, 8 extended key.
    private static ushort ToControl(Hotkey hotkey)
    {
        if (hotkey.Modifiers.HasFlag(HotkeyModifiers.Meta)) return 0;
        if (!AppSettings.ToNative(hotkey, out _, out uint key) || key > 0xFF) return 0;
        int flags = (hotkey.Modifiers.HasFlag(HotkeyModifiers.Shift) ? 1 : 0) | (hotkey.Modifiers.HasFlag(HotkeyModifiers.Ctrl) ? 2 : 0) |
                    (hotkey.Modifiers.HasFlag(HotkeyModifiers.Alt) ? 4 : 0) | (IsExtended(key) ? 8 : 0);
        return (ushort)(key | (uint)(flags << 8));
    }

    private static Hotkey? FromControl(ushort value)
    {
        uint key = (uint)(value & 0xFF);
        int flags = value >> 8;
        if (key == 0) return null;
        var modifiers = ((flags & 1) != 0 ? HotkeyModifiers.Shift : 0) | ((flags & 2) != 0 ? HotkeyModifiers.Ctrl : 0) | ((flags & 4) != 0 ? HotkeyModifiers.Alt : 0);
        foreach (string name in Hotkey.KeyNames)
            if (AppSettings.ToNative(new Hotkey(HotkeyModifiers.None, name), out _, out uint code) && code == key) return new Hotkey(modifiers, name);
        return null;
    }

    private static bool IsExtended(uint key) => key is >= 0x21 and <= 0x28 or 0x2D or 0x2E;

    // ---- Messages ----

    protected override void OnNotify(NMHDR* header)
    {
        if (header->hwndFrom == _tabs && header->code == TcnSelChange)
            SelectPage((int)PInvoke.SendMessage(_tabs, TcmGetCurSel, default, default).Value);
    }

    protected override void OnCommand(int id, int code)
    {
        if (code != BnClicked) return;
        if (id == IdOk) Confirm();
        else if (id == IdDefaults) RestoreDefaults();
        else if (id >= FirstRowId && id < FirstRowId + _rows.Count)
        {
            var built = _rows[id - FirstRowId];
            if (built.Row.Kind == Kind.Button) built.Row.Click?.Invoke(this);
            else if (built.Row.Kind == Kind.Folder) Browse(built.Main);
            else if (built.Row.Key == AutostartKey && Find(AutostartAdminKey) is { } admin)
            {
                SetEnabled(admin.Main, IsChecked(built.Main));
                if (!IsChecked(built.Main)) SetChecked(admin.Main, false);
            }
        }
    }

    /// <summary>OK: checks what was typed, puts the settings into effect, writes them, and closes.</summary>
    private void Confirm()
    {
        var changes = Read();

        // A corner's command that cannot be understood is better fixed now than found dead later.
        foreach (var built in _rows)
        {
            if (!built.Row.Key.StartsWith("hotCorners.", StringComparison.Ordinal) || !changes.TryGetValue(built.Row.Key, out var text)) continue;
            HotCorner.ParseCommand(text?.GetValue<string>(), AppSettings.Home, out string? error);
            if (error is null) continue;
            SelectPage(built.Page);
            Dialogs.Warn(Handle, Strings.SettingsTitle, string.Format(Strings.SettingsCornerInvalid, built.Row.Label, error));
            PInvoke.SetFocus(built.Main);
            return;
        }

        AppSettings.Replace(AppSettings.Current.With(changes));
        // Never lose settings silently (spec 05 §5.2): say so here, where the user is looking.
        if (!AppSettings.Save())
        {
            Dialogs.Warn(Handle, Strings.SettingsNotWritableTitle, AppSettings.Unreadable
                ? Strings.SettingsUnreadable
                : string.Format(Strings.SettingsNotWritableDetail, AppSettings.FilePath));
            // The app may have been told to exit while the message was up.
            if (Handle.IsNull) return;
        }

        var wanted = AutostartWanted;
        if (wanted != _autostartWas)
        {
            string? problem = Autostart.Apply(wanted) switch
            {
                AutostartResult.Done => null,
                AutostartResult.Declined => Strings.AutostartDeclined,
                AutostartResult.NotAdministrator => Strings.AutostartNotAdministrator,
                _ => Strings.AutostartFailed,
            };
            if (problem is not null) Dialogs.Warn(Handle, Strings.SettingsTitle, problem);
            if (Handle.IsNull) return;
        }

        var applied = _applied;
        Destroy();
        applied();
    }

    /// <summary>Resets the controls of the page in view; like any other change it needs OK.</summary>
    private void RestoreDefaults()
    {
        var page = _rows.Where(r => r.Page == _page).ToList();
        Show(new Settings(), page);
        // Every row on the page now counts as changed, whatever it shows.
        foreach (var built in page)
        {
            built.ShownState = null;
            if (built.Row.Kind == Kind.Hotkey) built.HotkeyShown = 0xFFFF;
        }
        if (page.Any(r => r.Row.Key == AutostartKey)) ShowAutostart(AutostartMode.Off);
    }

    protected override void OnClosed()
    {
        if (ReferenceEquals(Current, this)) Current = null;
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (msg == PInvoke.WM_DESTROY)
        {
            // While the window still has a place: remember it for the next time.
            if (PInvoke.GetWindowRect(Handle, out var rect)) _lastPosition = new PointI(rect.left, rect.top);
            _lastPage = _page;
        }
        return base.OnMessage(msg, wParam, lParam);
    }

    private static void OpenFile()
    {
        if (!File.Exists(AppSettings.FilePath)) AppSettings.Save();
        if (Dialogs.Silent)
        {
            Dialogs.Open(AppSettings.FilePath);
            return;
        }
        try
        {
            // Always a text editor, whatever program the user has set for .json files.
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("notepad.exe", $"\"{AppSettings.FilePath}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not open the settings file: {ex.GetType().Name}");
        }
    }

    private void Browse(HWND target)
    {
        const uint returnOnlyFolders = 0x0001, newDialogStyle = 0x0040;
        char* display = stackalloc char[260];
        var info = new BROWSEINFOW
        {
            hwndOwner = Handle,
            pszDisplayName = display,
            ulFlags = returnOnlyFolders | newDialogStyle,
        };
        var item = PInvoke.SHBrowseForFolder(&info);
        if (item is null) return;
        char* path = stackalloc char[1024];
        if (PInvoke.SHGetPathFromIDListEx(item, path, 1024, 0)) SetText(target, new string(path));
        PInvoke.CoTaskMemFree(item);
    }

    // ---- For the self-test ----

    /// <summary>The setting keys with a control on a page, in order.</summary>
    public IReadOnlyList<string> KeysOn(int page) => [.. _rows.Where(r => r.Page == page && IsSetting(r.Row)).Select(r => r.Row.Key)];

    /// <summary>Every row of every page, as (page, kind, key or label).</summary>
    public int RowCount => _rows.Count;

    /// <summary>True when the key has a control that is bound to a setting this build knows.</summary>
    public bool IsBound(string key) => Find(key) is { } built && PInvoke.IsWindowEnabled(built.Main);

    public bool IsShown(string key) => Find(key) is { } built && PInvoke.IsWindowVisible(built.Main);

    /// <summary>What the key's control shows, in the form the settings file would hold it.</summary>
    public string? Shown(string key)
    {
        if (Find(key) is not { } built) return null;
        return built.Row.Kind switch
        {
            Kind.Check => IsChecked(built.Main) ? "true" : "false",
            Kind.Choice => SelectedIndex(built.Main) is var i && i >= 0 && i < built.Row.Choices.Length ? built.Row.Choices[i].Value : null,
            Kind.Hotkey => FromControl((ushort)PInvoke.SendMessage(built.Main, HkmGetHotkey, default, default).Value)?.ToString() ?? "",
            _ => TextOf(built.Main),
        };
    }

    /// <summary>Changes the key's control the way a person would, without touching the settings.</summary>
    public bool Enter(string key, string value)
    {
        if (Find(key) is not { } built) return false;
        switch (built.Row.Kind)
        {
            case Kind.Check:
                SetChecked(built.Main, value == "true");
                return true;
            case Kind.Choice:
                int index = Array.FindIndex(built.Row.Choices, c => c.Value == value);
                if (index < 0) return false;
                SelectIndex(built.Main, index);
                return true;
            case Kind.Hotkey:
                ushort packed = Hotkey.TryParse(value, out var hotkey) ? ToControl(hotkey) : (ushort)0;
                PInvoke.SendMessage(built.Main, HkmSetHotkey, (WPARAM)packed, default);
                return packed != 0 || value.Length == 0;
            default:
                SetText(built.Main, value);
                return true;
        }
    }

    public void PressOk() => OnCommand(IdOk, BnClicked);

    public void PressDefaults() => OnCommand(IdDefaults, BnClicked);
}
