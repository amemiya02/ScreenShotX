namespace ScreenShotX.App.Pin;

/// <summary>
/// Asks for one line of text: the name of a new pin group, or a group's new name (spec 03
/// §3.5). A small window with an edit box, shown until it is answered.
/// </summary>
internal sealed unsafe class NameDialog : Win32Window
{
    private const string ClassName = "ScreenShotX.NameDialog";
    private const int IdOk = 1, IdCancel = 2;
    private const int EsAutoHScroll = 0x0080, BsDefPushButton = 0x0001;
    private const uint EmSetSel = 0x00B1, EmLimitText = 0x00C5;
    private const int MaxLength = 60;

    private readonly HWND _edit;
    private readonly HFONT _font;
    private bool _done;
    private string? _answer;

    /// <summary>Called when the dialog is on screen, with the dialog and its edit box. The self-test types and confirms through it.</summary>
    public static Action<HWND, HWND>? Shown { get; set; }

    /// <summary>Returns what was typed, trimmed, or null when the dialog was cancelled or left empty.</summary>
    public static string? Ask(string title, string label, string initial = "")
    {
        var dialog = new NameDialog(title, label, initial);
        return dialog.Run();
    }

    private NameDialog(string title, string label, string initial)
    {
        PInvoke.GetCursorPos(out var pt);
        var monitors = Monitors.Enumerate();
        var screen = monitors.FirstOrDefault(m => m.Bounds.Contains(new PointI(pt.X, pt.Y)), monitors[0]);
        float scale = screen.Scale;
        int Px(int dip) => (int)MathF.Round(dip * scale);

        var style = WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_SYSMENU;
        var exStyle = WINDOW_EX_STYLE.WS_EX_DLGMODALFRAME | WINDOW_EX_STYLE.WS_EX_TOPMOST;
        var frame = new RECT { right = Px(320), bottom = Px(118) };
        PInvoke.AdjustWindowRectExForDpi(&frame, style, false, exStyle, (uint)MathF.Round(96 * scale));
        int width = frame.right - frame.left, height = frame.bottom - frame.top;
        var corner = PinPlacement.Centered(screen.Bounds, width, height);
        Create(ClassName, title, style, exStyle, new RectI(corner.X, corner.Y, width, height));

        _font = PInvoke.CreateFont(-Px(12), 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, HtmlImage.Font);

        var child = WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE;
        Control("STATIC", label, child, 0, Px(14), Px(12), Px(292), Px(20), 0);
        _edit = Control("EDIT", initial, child | WINDOW_STYLE.WS_TABSTOP | (WINDOW_STYLE)EsAutoHScroll, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE,
            Px(14), Px(36), Px(292), Px(24), 100);
        Control("BUTTON", Strings.SettingsOk, child | WINDOW_STYLE.WS_TABSTOP | (WINDOW_STYLE)BsDefPushButton, 0, Px(134), Px(76), Px(82), Px(28), IdOk);
        Control("BUTTON", Strings.SettingsCancel, child | WINDOW_STYLE.WS_TABSTOP, 0, Px(224), Px(76), Px(82), Px(28), IdCancel);
        PInvoke.SendMessage(_edit, EmLimitText, (WPARAM)MaxLength, default);
        PInvoke.SendMessage(_edit, EmSetSel, default, (LPARAM)(-1));
    }

    private HWND Control(string className, string text, WINDOW_STYLE style, WINDOW_EX_STYLE exStyle, int x, int y, int w, int h, int id)
    {
        var hwnd = PInvoke.CreateWindowEx(exStyle, className, text, style, x, y, w, h, Handle, (HMENU)(nint)id, Instance, null);
        PInvoke.SendMessage(hwnd, PInvoke.WM_SETFONT, (WPARAM)(nuint)_font.Value, (LPARAM)1);
        return hwnd;
    }

    private string? Run()
    {
        HWND dialog = Handle;
        PInvoke.ShowWindow(dialog, SHOW_WINDOW_CMD.SW_SHOW);
        PInvoke.SetForegroundWindow(dialog);
        PInvoke.SetFocus(_edit);
        Shown?.Invoke(dialog, _edit);

        // A message loop of its own, so the caller gets the answer back as a return value.
        while (!_done && PInvoke.GetMessage(out var msg, default, 0, 0).Value > 0)
        {
            if (PInvoke.IsDialogMessage(dialog, &msg)) continue;
            PInvoke.TranslateMessage(in msg);
            PInvoke.DispatchMessage(in msg);
        }
        // A quit request that arrived meanwhile belongs to the app's own loop.
        if (!_done) PInvoke.PostQuitMessage(0);
        Destroy();
        return _answer;
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        switch (msg)
        {
            case PInvoke.WM_COMMAND:
                switch ((int)(wParam.Value & 0xFFFF))
                {
                    case IdOk:
                        int length = PInvoke.GetWindowTextLength(_edit);
                        char* buffer = stackalloc char[length + 1];
                        int read = PInvoke.GetWindowText(_edit, buffer, length + 1);
                        string typed = new string(buffer, 0, Math.Max(0, read)).Trim();
                        _answer = typed.Length > 0 ? typed : null;
                        _done = true;
                        return default;
                    case IdCancel:
                        _done = true;
                        return default;
                }
                break;

            case PInvoke.WM_CLOSE:
                _done = true;
                return default;

            case PInvoke.WM_CTLCOLORSTATIC:
                // The label on the window's own background instead of a white box.
                PInvoke.SetBkMode((HDC)(nint)wParam.Value, BACKGROUND_MODE.TRANSPARENT);
                return (LRESULT)(nint)PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_BTNFACE).Value;

            case PInvoke.WM_ERASEBKGND:
                PInvoke.GetClientRect(Handle, out var area);
                PInvoke.FillRect((HDC)(nint)wParam.Value, &area, PInvoke.GetSysColorBrush(SYS_COLOR_INDEX.COLOR_BTNFACE));
                return (LRESULT)1;

            case PInvoke.WM_NCDESTROY:
                PInvoke.DeleteObject(_font);
                break;
        }
        return Default(msg, wParam, lParam);
    }
}
