using System.Diagnostics;
using Windows.Win32.UI.Controls;
using Windows.Win32.UI.Shell;

namespace ScreenShotX.App;

/// <summary>
/// The preferences window (spec 05 §5.1): the settings the app has so far, on one page built
/// from standard system controls. Nothing is applied until OK is pressed.
/// </summary>
internal sealed unsafe class SettingsWindow : Win32Window
{
    private const string ClassName = "ScreenShotX.Settings";
    private const int IdOk = 1, IdCancel = 2, IdDefaults = 100, IdOpenFile = 101, IdBrowseQuick = 102, IdBrowseAuto = 103;

    // Messages and styles of the standard controls.
    private const uint BmGetCheck = 0x00F0, BmSetCheck = 0x00F1;
    private const uint CbAddString = 0x0143, CbGetCurSel = 0x0147, CbSetCurSel = 0x014E;
    private const uint HkmSetHotkey = PInvoke.WM_USER + 1, HkmGetHotkey = PInvoke.WM_USER + 2;
    private const uint BsAutoCheckBox = 0x0003, BsGroupBox = 0x0007, BsDefPushButton = 0x0001;
    private const uint CbsDropDownList = 0x0003, EsAutoHScroll = 0x0080, EsNumber = 0x2000;

    private static readonly CaptureAction[] Actions =
        [CaptureAction.Copy, CaptureAction.Pin, CaptureAction.Save, CaptureAction.QuickSave, CaptureAction.None];

    private static SettingsWindow? _current;

    private readonly Action _applied;
    private readonly float _scale;
    private readonly HFONT _font;
    private readonly HWND[] _hotkeys = new HWND[5];
    private readonly ushort[] _hotkeysShown = new ushort[5];
    private HWND _hotkeysEnabled, _allowSimple;
    private HWND _detectWindows, _enterAction, _doubleClickAction, _middleClickAction, _wheelWidth;
    private HWND _restorable, _opacity, _autostart;
    private bool _autostartWas;
    private HWND _quickDirectory, _template, _autoSave, _autoDirectory, _hexUpper;
    private int _column, _y;

    private SettingsWindow(Action applied)
    {
        _applied = applied;

        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(new PointI(pt.X, pt.Y)), monitors[0]);
        _scale = monitor.Scale;

        var controls = new INITCOMMONCONTROLSEX
        {
            dwSize = (uint)sizeof(INITCOMMONCONTROLSEX),
            dwICC = INITCOMMONCONTROLSEX_ICC.ICC_HOTKEY_CLASS | INITCOMMONCONTROLSEX_ICC.ICC_STANDARD_CLASSES,
        };
        PInvoke.InitCommonControlsEx(&controls);

        // The size wanted is that of the content; the title bar and borders come on top.
        const WINDOW_STYLE style = WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_SYSMENU;
        const WINDOW_EX_STYLE exStyle = WINDOW_EX_STYLE.WS_EX_CONTROLPARENT | WINDOW_EX_STYLE.WS_EX_DLGMODALFRAME;
        var frame = new RECT { right = Px(880), bottom = Px(510) };
        PInvoke.AdjustWindowRectExForDpi(&frame, style, false, exStyle, (uint)MathF.Round(96 * _scale));
        int width = frame.right - frame.left, height = frame.bottom - frame.top;
        var bounds = new RectI(monitor.Bounds.X + (monitor.Bounds.Width - width) / 2, monitor.Bounds.Y + (monitor.Bounds.Height - height) / 2, width, height);
        Create(ClassName, Strings.SettingsTitle, style, exStyle, bounds);

        _font = PInvoke.CreateFont(-Px(12), 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, "Microsoft YaHei UI");

        Build();
        Show(AppSettings.Current);
        _autostartWas = Autostart.IsEnabled;
        Check(_autostart, _autostartWas);
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_SHOW);
        PInvoke.SetForegroundWindow(Handle);
    }

    /// <summary>The open preferences window, if any; the message loop gives it first go at keys.</summary>
    public static HWND CurrentHandle => _current?.Handle ?? default;

    /// <summary>Opens the window, or brings it to the front if it is already open.</summary>
    public static void Open(Action applied)
    {
        if (_current is { } existing)
        {
            PInvoke.SetForegroundWindow(existing.Handle);
            return;
        }
        _current = new SettingsWindow(applied);
    }

    public static void CloseIfOpen() => _current?.Destroy();

    // ---- Layout ----

    private void Build()
    {
        // Left column.
        Group(0, Strings.SettingsHotkeys, 7);
        string[] names = [Strings.MenuSnip, Strings.CommandSnipAndCopy, Strings.MenuPaste, Strings.MenuTogglePins, Strings.CommandClickThrough];
        for (int i = 0; i < names.Length; i++) _hotkeys[i] = Field(names[i], "msctls_hotkey32", 0, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE);
        _hotkeysEnabled = CheckBox(Strings.SettingsHotkeysEnabled);
        _allowSimple = CheckBox(Strings.SettingsAllowSimple);

        Group(0, Strings.SettingsPins, 2);
        _restorable = Field(Strings.SettingsRestorable, "EDIT", EsNumber | EsAutoHScroll, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, 60);
        _opacity = Field(Strings.SettingsOpacity, "EDIT", EsNumber | EsAutoHScroll, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, 60);

        Group(0, Strings.SettingsGeneral, 1);
        _autostart = CheckBox(Strings.SettingsAutostart);

        // Right column.
        _y = 0;
        Group(1, Strings.SettingsCapture, 5);
        _detectWindows = CheckBox(Strings.SettingsDetectWindows);
        _enterAction = ActionBox(Strings.SettingsEnterAction);
        _doubleClickAction = ActionBox(Strings.SettingsDoubleClickAction);
        _middleClickAction = ActionBox(Strings.SettingsMiddleClickAction);
        _wheelWidth = CheckBox(Strings.SettingsWheelWidth);

        Group(1, Strings.SettingsOutput, 5);
        _quickDirectory = Field(Strings.SettingsQuickDirectory, "EDIT", EsAutoHScroll, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, 190, IdBrowseQuick);
        _template = Field(Strings.SettingsTemplate, "EDIT", EsAutoHScroll, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE);
        _autoSave = CheckBox(Strings.SettingsAutoSave);
        _autoDirectory = Field(Strings.SettingsAutoDirectory, "EDIT", EsAutoHScroll, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, 190, IdBrowseAuto);
        _hexUpper = CheckBox(Strings.SettingsHexUpper);

        PInvoke.GetClientRect(Handle, out var client);
        int bottom = client.bottom - Px(40), w = Px(96), h = Px(28), gap = Px(8);
        Control("BUTTON", Strings.SettingsDefaults, 0, 0, Px(14), bottom, Px(110), h, IdDefaults);
        Control("BUTTON", Strings.SettingsOpenFile, 0, 0, Px(14) + Px(110) + gap, bottom, Px(130), h, IdOpenFile);
        Control("BUTTON", Strings.SettingsCancel, 0, 0, client.right - Px(14) - w, bottom, w, h, IdCancel);
        Control("BUTTON", Strings.SettingsOk, BsDefPushButton, 0, client.right - Px(14) - w * 2 - gap, bottom, w, h, IdOk);
    }

    private int ColumnX => Px(14) + _column * Px(432);

    private void Group(int column, string title, int rows)
    {
        _column = column;
        if (_y == 0) _y = Px(10);
        int height = Px(26) + rows * Px(30) + Px(6);
        Control("BUTTON", title, BsGroupBox, 0, ColumnX, _y, Px(420), height, 0, tabStop: false);
        _y += Px(26);
        _groupEnd = _y + rows * Px(30) + Px(16);
    }

    private int _groupEnd;

    private int NextRow()
    {
        int y = _y;
        _y += Px(30);
        // After a group's last row, leave room before the next group.
        if (_y + Px(16) >= _groupEnd) _y = _groupEnd;
        return y;
    }

    private HWND Field(string label, string cls, uint style, WINDOW_EX_STYLE ex, int widthDip = 230, int browseId = 0)
    {
        int y = NextRow();
        Control("STATIC", label, 0, 0, ColumnX + Px(12), y + Px(4), Px(160), Px(20), 0, tabStop: false);
        var field = Control(cls, "", style, ex, ColumnX + Px(176), y, Px(widthDip), Px(24), 0);
        if (browseId != 0) Control("BUTTON", "…", 0, 0, ColumnX + Px(176) + Px(widthDip) + Px(6), y, Px(34), Px(24), browseId);
        return field;
    }

    private HWND CheckBox(string label) =>
        Control("BUTTON", label, BsAutoCheckBox, 0, ColumnX + Px(12), NextRow(), Px(396), Px(24), 0);

    private HWND ActionBox(string label)
    {
        // The height of a drop-down list's window includes the open list.
        int y = NextRow();
        Control("STATIC", label, 0, 0, ColumnX + Px(12), y + Px(4), Px(160), Px(20), 0, tabStop: false);
        var box = Control("COMBOBOX", "", CbsDropDownList, 0, ColumnX + Px(176), y, Px(230), Px(200), 0);
        foreach (string name in (string[])[Strings.ActionCopy, Strings.ActionPin, Strings.ActionSave, Strings.ActionQuickSave, Strings.ActionNone])
            fixed (char* text = name) PInvoke.SendMessage(box, CbAddString, default, (LPARAM)(nint)text);
        return box;
    }

    private HWND Control(string cls, string text, uint style, WINDOW_EX_STYLE ex, int x, int y, int w, int h, int id, bool tabStop = true)
    {
        var all = WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE | (WINDOW_STYLE)style | (tabStop ? WINDOW_STYLE.WS_TABSTOP : 0);
        var hwnd = PInvoke.CreateWindowEx(ex, cls, text, all, x, y, w, h, Handle, (HMENU)(nint)id, Instance, null);
        PInvoke.SendMessage(hwnd, PInvoke.WM_SETFONT, (WPARAM)(nuint)_font.Value, (LPARAM)1);
        return hwnd;
    }

    private int Px(int dip) => (int)MathF.Round(dip * _scale);

    // ---- Values ----

    private static string[] HotkeyTexts(HotkeySettings h) => [.. HotkeySettings.Actions.Select(a => h[a])];

    private void Show(Settings s)
    {
        string[] keys = HotkeyTexts(s.Hotkeys);
        for (int i = 0; i < _hotkeys.Length; i++)
        {
            _hotkeysShown[i] = Hotkey.TryParse(keys[i], out var hotkey) ? ToControl(hotkey) : (ushort)0;
            PInvoke.SendMessage(_hotkeys[i], HkmSetHotkey, (WPARAM)_hotkeysShown[i], default);
        }
        Check(_hotkeysEnabled, s.HotkeysEnabled);
        Check(_allowSimple, s.AllowSimpleHotkeys);
        Check(_detectWindows, s.DetectWindows);
        Select(_enterAction, s.EnterAction);
        Select(_doubleClickAction, s.DoubleClickAction);
        Select(_middleClickAction, s.MiddleClickAction);
        Check(_wheelWidth, s.WheelChangesStrokeWidth);
        PInvoke.SetWindowText(_restorable, s.MaxRecoverableClosedPins.ToString());
        PInvoke.SetWindowText(_opacity, s.PinDefaultOpacity.ToString());
        PInvoke.SetWindowText(_quickDirectory, s.QuickSaveFolder);
        PInvoke.SetWindowText(_template, s.FileNameTemplate);
        Check(_autoSave, s.AutoSave);
        PInvoke.SetWindowText(_autoDirectory, s.AutoSaveFolder);
        Check(_hexUpper, s.UppercaseHex);
    }

    /// <summary>The settings as the controls show them, on top of whatever the window does not cover.</summary>
    private Settings Read()
    {
        // Start from a copy of the current settings so values without a control survive.
        var s = AppSettings.Current.Clone();

        string[] keys = HotkeyTexts(s.Hotkeys);
        for (int i = 0; i < _hotkeys.Length; i++)
        {
            ushort value = (ushort)PInvoke.SendMessage(_hotkeys[i], HkmGetHotkey, default, default).Value;
            // An untouched field keeps its text: the control cannot show every key the file can name.
            if (value != _hotkeysShown[i]) keys[i] = FromControl(value)?.ToString() ?? "";
        }
        for (int i = 0; i < keys.Length; i++) s.Hotkeys[HotkeySettings.Actions[i]] = keys[i];

        s.HotkeysEnabled = Checked(_hotkeysEnabled);
        s.AllowSimpleHotkeys = Checked(_allowSimple);
        s.DetectWindows = Checked(_detectWindows);
        s.EnterAction = Selected(_enterAction);
        s.DoubleClickAction = Selected(_doubleClickAction);
        s.MiddleClickAction = Selected(_middleClickAction);
        s.WheelChangesStrokeWidth = Checked(_wheelWidth);
        if (int.TryParse(Text(_restorable), out int restorable)) s.MaxRecoverableClosedPins = Math.Clamp(restorable, 0, 100);
        if (int.TryParse(Text(_opacity), out int opacity)) s.PinDefaultOpacity = Math.Clamp(opacity, 10, 100);
        // An emptied folder field means the default folder.
        var standard = new Settings();
        s.QuickSaveFolder = Text(_quickDirectory).Trim() is { Length: > 0 } quick ? quick : standard.QuickSaveFolder;
        s.FileNameTemplate = Text(_template).Trim() is { Length: > 0 } template ? template : FileNameTemplate.Default;
        s.AutoSave = Checked(_autoSave);
        s.AutoSaveFolder = Text(_autoDirectory).Trim() is { Length: > 0 } auto ? auto : standard.AutoSaveFolder;
        s.UppercaseHex = Checked(_hexUpper);
        return s;
    }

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

    private static void Check(HWND box, bool on) => PInvoke.SendMessage(box, BmSetCheck, (WPARAM)(nuint)(on ? 1 : 0), default);

    private static bool Checked(HWND box) => PInvoke.SendMessage(box, BmGetCheck, default, default).Value == 1;

    private static void Select(HWND box, CaptureAction action) =>
        PInvoke.SendMessage(box, CbSetCurSel, (WPARAM)(nuint)Math.Max(0, Array.IndexOf(Actions, action)), default);

    private static CaptureAction Selected(HWND box)
    {
        int index = (int)PInvoke.SendMessage(box, CbGetCurSel, default, default).Value;
        return index >= 0 && index < Actions.Length ? Actions[index] : CaptureAction.None;
    }

    private static string Text(HWND control)
    {
        int length = PInvoke.GetWindowTextLength(control);
        if (length <= 0) return "";
        var buffer = new char[length + 1];
        fixed (char* p = buffer) return new string(p, 0, PInvoke.GetWindowText(control, p, length + 1));
    }

    // ---- Messages ----

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_ERASEBKGND:
                PInvoke.GetClientRect(Handle, out var client);
                PInvoke.FillRect((HDC)(nint)wParam.Value, &client, PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_3DFACE));
                return (LRESULT)1;

            case PInvoke.WM_PRINTCLIENT:
                // Themed group boxes and check boxes ask the parent to draw what is behind them.
                PInvoke.GetClientRect(Handle, out var area);
                PInvoke.FillRect((HDC)(nint)wParam.Value, &area, PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_3DFACE));
                return default;

            case PInvoke.WM_CTLCOLORBTN:
            case PInvoke.WM_CTLCOLORSTATIC:
                // Labels, check boxes and group boxes sit on the window's own background.
                PInvoke.SetBkMode((HDC)(nint)wParam.Value, BACKGROUND_MODE.TRANSPARENT);
                return (LRESULT)(nint)PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_3DFACE).Value;

            case PInvoke.WM_COMMAND:
                // The high word is the notification; 0 is a click for buttons.
                if ((wParam.Value >> 16) == 0) OnCommand((int)(wParam.Value & 0xFFFF));
                return default;

            case PInvoke.WM_CLOSE:
                Destroy();
                return default;

            case PInvoke.WM_NCDESTROY:
                PInvoke.DeleteObject(_font);
                if (ReferenceEquals(_current, this)) _current = null;
                break;
        }
        return Default(msg, wParam, lParam);
    }

    private void OnCommand(int id)
    {
        switch (id)
        {
            case IdOk:
                AppSettings.Replace(Read());
                if (Checked(_autostart) != _autostartWas) Autostart.Set(!_autostartWas);
                var applied = _applied;
                Destroy();
                applied();
                break;
            case IdCancel:
                Destroy();
                break;
            case IdDefaults:
                Show(new Settings());
                Check(_autostart, false);
                // Every hotkey field now counts as changed.
                Array.Fill(_hotkeysShown, (ushort)0xFFFF);
                break;
            case IdOpenFile:
                OpenFile();
                break;
            case IdBrowseQuick:
                Browse(_quickDirectory);
                break;
            case IdBrowseAuto:
                Browse(_autoDirectory);
                break;
        }
    }

    private static void OpenFile()
    {
        if (!File.Exists(AppSettings.FilePath)) AppSettings.Save();
        try
        {
            Process.Start(new ProcessStartInfo("notepad.exe", $"\"{AppSettings.FilePath}\"") { UseShellExecute = false })?.Dispose();
        }
        catch (Exception ex)
        {
            Log.Error("Could not open the settings file", ex);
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
        if (PInvoke.SHGetPathFromIDListEx(item, path, 1024, 0)) PInvoke.SetWindowText(target, new string(path));
        PInvoke.CoTaskMemFree(item);
    }
}
