using Windows.Win32.UI.Controls;

namespace ScreenShotX.App;

/// <summary>
/// Base of the windows built from standard system controls (preferences, custom capture):
/// creation at the right scale, the dialog look, and small helpers for the controls. Tab, Enter
/// and Esc work as in any dialog because the message loop passes its messages through
/// <see cref="HandleDialogMessage"/> first.
/// </summary>
internal abstract unsafe class FormWindow : Win32Window
{
    protected const int IdOk = 1, IdCancel = 2;

    // Messages and styles of the standard controls.
    protected const uint BmGetCheck = 0x00F0, BmSetCheck = 0x00F1;
    protected const uint CbAddString = 0x0143, CbGetCurSel = 0x0147, CbSetCurSel = 0x014E;
    protected const uint BsAutoCheckBox = 0x0003, BsDefPushButton = 0x0001;
    protected const uint CbsDropDownList = 0x0003, EsAutoHScroll = 0x0080, EsReadOnly = 0x0800;
    protected const int BnClicked = 0, CbnSelChange = 1;

    private static readonly List<FormWindow> OpenForms = new();

    private float _scale = 1f;
    private HFONT _font;
    // Controls whose text follows the interface language, with where the text comes from (spec 05 §5.7).
    private readonly List<(HWND Control, Func<string> Text)> _texts = new();

    /// <summary>Gives the open forms first go at a message. True when one of them has dealt with it.</summary>
    public static bool HandleDialogMessage(MSG* message)
    {
        for (int i = 0; i < OpenForms.Count; i++)
            if (PInvoke.IsDialogMessage(OpenForms[i].Handle, message)) return true;
        return false;
    }

    /// <summary>Creates the window with a client area of the given size, centred on the pointer's screen unless a position is given.</summary>
    protected void CreateForm(string className, string title, int widthDip, int heightDip, PointI? topLeft = null)
    {
        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        var monitor = monitors.FirstOrDefault(m => m.Bounds.Contains(topLeft ?? new PointI(pt.X, pt.Y)), monitors[0]);
        _scale = monitor.Scale;

        var controls = new INITCOMMONCONTROLSEX
        {
            dwSize = (uint)sizeof(INITCOMMONCONTROLSEX),
            dwICC = INITCOMMONCONTROLSEX_ICC.ICC_HOTKEY_CLASS | INITCOMMONCONTROLSEX_ICC.ICC_STANDARD_CLASSES | INITCOMMONCONTROLSEX_ICC.ICC_TAB_CLASSES,
        };
        PInvoke.InitCommonControlsEx(&controls);

        // The size wanted is that of the content; the title bar and borders come on top.
        const WINDOW_STYLE style = WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_SYSMENU;
        const WINDOW_EX_STYLE exStyle = WINDOW_EX_STYLE.WS_EX_CONTROLPARENT | WINDOW_EX_STYLE.WS_EX_DLGMODALFRAME;
        var frame = new RECT { right = Px(widthDip), bottom = Px(heightDip) };
        PInvoke.AdjustWindowRectExForDpi(&frame, style, false, exStyle, (uint)MathF.Round(96 * _scale));
        int width = frame.right - frame.left, height = frame.bottom - frame.top;
        var bounds = topLeft is { } at
            ? new RectI(at.X, at.Y, width, height)
            : new RectI(monitor.Bounds.X + (monitor.Bounds.Width - width) / 2, monitor.Bounds.Y + (monitor.Bounds.Height - height) / 2, width, height);
        Create(className, title, style, exStyle, bounds);
        OpenForms.Add(this);
        Lang.Changed += OnLanguageChanged;

        _font = PInvoke.CreateFont(-Px(12), 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, "Microsoft YaHei UI");
    }

    /// <summary>As <see cref="CreateForm(string, string, int, int, PointI?)"/>, with a title that follows the interface language.</summary>
    protected void CreateForm(string className, Func<string> title, int widthDip, int heightDip, PointI? topLeft = null)
    {
        CreateForm(className, title(), widthDip, heightDip, topLeft);
        _texts.Add((Handle, title));
    }

    /// <summary>Makes a control's text follow the interface language; returns the control.</summary>
    protected HWND Localized(HWND control, Func<string> text)
    {
        _texts.Add((control, text));
        return control;
    }

    /// <summary>The interface language changed: every text registered with <see cref="Localized"/> is set again.</summary>
    protected virtual void OnLanguageChanged()
    {
        foreach (var (control, text) in _texts) PInvoke.SetWindowText(control, text());
    }

    /// <summary>Replaces the entries of a drop-down list, keeping the selection.</summary>
    protected static void SetEntries(HWND combo, IEnumerable<string> entries)
    {
        const uint cbResetContent = 0x014B;
        int selected = SelectedIndex(combo);
        PInvoke.SendMessage(combo, cbResetContent, default, default);
        foreach (string entry in entries)
            fixed (char* text = entry) PInvoke.SendMessage(combo, CbAddString, default, (LPARAM)(nint)text);
        if (selected >= 0) SelectIndex(combo, selected);
    }

    protected void ShowForm()
    {
        PInvoke.ShowWindow(Handle, SHOW_WINDOW_CMD.SW_SHOW);
        PInvoke.SetForegroundWindow(Handle);
    }

    protected int Px(int dip) => (int)MathF.Round(dip * _scale);

    /// <summary>Adds a control. Positions and sizes are in device-independent units.</summary>
    protected HWND Control(string cls, string text, uint style, WINDOW_EX_STYLE ex, int x, int y, int w, int h, int id, bool tabStop = true, bool visible = true)
    {
        var all = WINDOW_STYLE.WS_CHILD | (WINDOW_STYLE)style | (visible ? WINDOW_STYLE.WS_VISIBLE : 0) | (tabStop ? WINDOW_STYLE.WS_TABSTOP : 0);
        var hwnd = PInvoke.CreateWindowEx(ex, cls, text, all, Px(x), Px(y), Px(w), Px(h), Handle, (HMENU)(nint)id, Instance, null);
        PInvoke.SendMessage(hwnd, PInvoke.WM_SETFONT, (WPARAM)(nuint)_font.Value, (LPARAM)1);
        return hwnd;
    }

    protected HWND Label(string text, int x, int y, int w, int h, bool visible = true) =>
        Control("STATIC", text, 0, 0, x, y, w, h, 0, tabStop: false, visible);

    protected HWND Edit(int x, int y, int w, int id, uint style = 0, bool visible = true) =>
        Control("EDIT", "", EsAutoHScroll | style, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, x, y, w, 24, id, tabStop: true, visible);

    protected HWND Button(string text, int x, int y, int w, int id, bool isDefault = false, bool visible = true) =>
        Control("BUTTON", text, isDefault ? BsDefPushButton : 0, 0, x, y, w, 28, id, tabStop: true, visible);

    // The same controls with a text that follows the interface language.
    protected HWND Label(Func<string> text, int x, int y, int w, int h, bool visible = true) => Localized(Label(text(), x, y, w, h, visible), text);

    protected HWND Button(Func<string> text, int x, int y, int w, int id, bool isDefault = false, bool visible = true) =>
        Localized(Button(text(), x, y, w, id, isDefault, visible), text);

    protected HWND CheckBox(Func<string> text, int x, int y, int w, int id, bool visible = true) => Localized(CheckBox(text(), x, y, w, id, visible), text);

    protected HWND CheckBox(string text, int x, int y, int w, int id, bool visible = true) =>
        Control("BUTTON", text, BsAutoCheckBox, 0, x, y, w, 24, id, tabStop: true, visible);

    /// <summary>A drop-down list with the given entries.</summary>
    protected HWND Combo(IEnumerable<string> entries, int x, int y, int w, int id, bool visible = true)
    {
        // The height of a drop-down list's window includes the open list.
        var box = Control("COMBOBOX", "", CbsDropDownList | (uint)WINDOW_STYLE.WS_VSCROLL, 0, x, y, w, 240, id, tabStop: true, visible);
        foreach (string entry in entries)
            fixed (char* text = entry) PInvoke.SendMessage(box, CbAddString, default, (LPARAM)(nint)text);
        return box;
    }

    protected static void SetChecked(HWND box, bool on) => PInvoke.SendMessage(box, BmSetCheck, (WPARAM)(nuint)(on ? 1 : 0), default);

    protected static bool IsChecked(HWND box) => PInvoke.SendMessage(box, BmGetCheck, default, default).Value == 1;

    protected static void SelectIndex(HWND combo, int index) => PInvoke.SendMessage(combo, CbSetCurSel, (WPARAM)(nuint)Math.Max(0, index), default);

    protected static int SelectedIndex(HWND combo) => (int)PInvoke.SendMessage(combo, CbGetCurSel, default, default).Value;

    protected static void SetText(HWND control, string text) => PInvoke.SetWindowText(control, text);

    protected static string TextOf(HWND control)
    {
        int length = PInvoke.GetWindowTextLength(control);
        if (length <= 0) return "";
        var buffer = new char[length + 1];
        fixed (char* p = buffer) return new string(p, 0, PInvoke.GetWindowText(control, p, length + 1));
    }

    protected static void SetEnabled(HWND control, bool enabled) => PInvoke.EnableWindow(control, enabled);

    /// <summary>For the self-test: the title and the text of every control, in the window's order.</summary>
    public List<string> Texts()
    {
        var texts = new List<string> { TextOf(Handle) };
        for (var child = PInvoke.GetWindow(Handle, GET_WINDOW_CMD.GW_CHILD); !child.IsNull; child = PInvoke.GetWindow(child, GET_WINDOW_CMD.GW_HWNDNEXT))
            texts.Add(TextOf(child));
        return texts;
    }

    // ---- Messages ----

    /// <summary>A control was used: a button clicked (code 0), a list's selection changed, and so on.</summary>
    protected abstract void OnCommand(int id, int code);

    protected virtual void OnNotify(NMHDR* header) { }

    /// <summary>Esc, Cancel or the close box.</summary>
    protected virtual void OnCancel() => Destroy();

    /// <summary>The window is gone.</summary>
    protected virtual void OnClosed() { }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_ERASEBKGND:
                PInvoke.GetClientRect(Handle, out var client);
                PInvoke.FillRect((HDC)(nint)wParam.Value, &client, PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_3DFACE));
                return (LRESULT)1;

            case PInvoke.WM_PRINTCLIENT:
                // Themed check boxes and tabs ask the parent to draw what is behind them.
                PInvoke.GetClientRect(Handle, out var area);
                PInvoke.FillRect((HDC)(nint)wParam.Value, &area, PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_3DFACE));
                return default;

            case PInvoke.WM_CTLCOLORBTN:
            case PInvoke.WM_CTLCOLORSTATIC:
                // Labels, check boxes and read-only fields sit on the window's own background.
                PInvoke.SetBkMode((HDC)(nint)wParam.Value, BACKGROUND_MODE.TRANSPARENT);
                return (LRESULT)(nint)PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_3DFACE).Value;

            case PInvoke.WM_COMMAND:
                int id = (int)(wParam.Value & 0xFFFF), code = (int)(wParam.Value >> 16);
                if (id == IdCancel && code == BnClicked) OnCancel();
                else OnCommand(id, code);
                return default;

            case PInvoke.WM_NOTIFY:
                OnNotify((NMHDR*)lParam.Value);
                break;

            case PInvoke.WM_CLOSE:
                OnCancel();
                return default;

            case PInvoke.WM_NCDESTROY:
                OpenForms.Remove(this);
                Lang.Changed -= OnLanguageChanged;
                PInvoke.DeleteObject(_font);
                OnClosed();
                break;
        }
        return Default(msg, wParam, lParam);
    }
}
