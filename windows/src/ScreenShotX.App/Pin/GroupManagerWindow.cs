namespace ScreenShotX.App.Pin;

/// <summary>
/// The group manager (spec 03 §3.5): the pin groups in their order, with buttons to switch to
/// one, to add, rename and close groups, and to move a group up or down the list. The order is
/// the order of the manifest's group list, which is also the order the switch hotkey follows.
/// </summary>
internal sealed unsafe class GroupManagerWindow : FormWindow
{
    public const int IdList = 100, IdSwitch = 101, IdNew = 102, IdRename = 103, IdClose = 104, IdUp = 105, IdDown = 106;

    private const string ClassName = "ScreenShotX.GroupManager";
    private const uint LbAddString = 0x0180, LbResetContent = 0x0184, LbSetCurSel = 0x0186, LbGetCurSel = 0x0188;
    private const uint LbsNotify = 0x0001, LbsNoIntegralHeight = 0x0100;
    private const int LbnSelChange = 1, LbnDoubleClick = 2;

    private readonly HWND _list, _switch, _rename, _close, _up, _down;
    private string[] _names = [];

    /// <summary>The window while it is open.</summary>
    public static GroupManagerWindow? Current { get; private set; }

    /// <summary>Opens the window, or brings it to the front when it is open already.</summary>
    public static GroupManagerWindow Open()
    {
        Current ??= new GroupManagerWindow();
        Current.Reload(PinWindow.CurrentGroup);
        Current.ShowForm();
        return Current;
    }

    private GroupManagerWindow()
    {
        CreateForm(ClassName, () => Strings.GroupManagerTitle, 380, 268);
        _list = Control("LISTBOX", "", LbsNotify | LbsNoIntegralHeight | (uint)WINDOW_STYLE.WS_VSCROLL, WINDOW_EX_STYLE.WS_EX_CLIENTEDGE, 14, 14, 240, 240, IdList);
        _switch = Button(() => Strings.GroupManagerSwitch, 266, 14, 100, IdSwitch, isDefault: true);
        Button(() => Strings.GroupManagerNew, 266, 48, 100, IdNew);
        _rename = Button(() => Strings.GroupManagerRename, 266, 82, 100, IdRename);
        _close = Button(() => Strings.GroupManagerClose, 266, 116, 100, IdClose);
        _up = Button(() => Strings.GroupManagerUp, 266, 158, 100, IdUp);
        _down = Button(() => Strings.GroupManagerDown, 266, 192, 100, IdDown);
        Button(() => Strings.GroupManagerDone, 266, 226, 100, IdCancel);
    }

    /// <summary>The groups as the list shows them, top to bottom.</summary>
    public IReadOnlyList<string> Names => _names;

    /// <summary>The group the list has selected, or null.</summary>
    public string? Selected => (int)PInvoke.SendMessage(_list, LbGetCurSel, default, default).Value is var index && index >= 0 && index < _names.Length
        ? _names[index]
        : null;

    /// <summary>Selects a group in the list, as a click on its line does.</summary>
    public void Select(string name)
    {
        int index = Array.IndexOf(_names, name);
        PInvoke.SendMessage(_list, LbSetCurSel, (WPARAM)(nuint)(nint)index, default);
        UpdateButtons();
    }

    /// <summary>Presses one of the buttons. The self-test works the window through this.</summary>
    public void Press(int id) => OnCommand(id, BnClicked);

    // Fills the list from the groups as they are now and selects one of them.
    private void Reload(string? select)
    {
        _names = [.. PinWindow.GroupNames];
        PInvoke.SendMessage(_list, LbResetContent, default, default);
        foreach (string name in _names)
        {
            string line = (name == PinWindow.CurrentGroup ? Strings.GroupManagerCurrent : Strings.GroupManagerOther)
                + string.Format(Strings.GroupManagerEntry, name, PinWindow.CountInGroup(name));
            fixed (char* text = line) PInvoke.SendMessage(_list, LbAddString, default, (LPARAM)(nint)text);
        }
        Select(select is not null && _names.Contains(select) ? select : PinWindow.CurrentGroup);
    }

    private void UpdateButtons()
    {
        string? selected = Selected;
        int index = selected is null ? -1 : Array.IndexOf(_names, selected);
        SetEnabled(_switch, selected is not null && selected != PinWindow.CurrentGroup);
        SetEnabled(_rename, selected is not null);
        SetEnabled(_close, selected is not null && _names.Length > 1);
        SetEnabled(_up, index > 0);
        SetEnabled(_down, index >= 0 && index < _names.Length - 1);
    }

    protected override void OnCommand(int id, int code)
    {
        if (id == IdList)
        {
            if (code == LbnSelChange) UpdateButtons();
            else if (code == LbnDoubleClick && Selected is { } chosen) Switch(chosen);
            return;
        }
        if (code != BnClicked) return;

        string? group = Selected;
        switch (id)
        {
            case IdOk or IdSwitch when group is not null:
                Switch(group);
                break;
            case IdNew:
                // Made without leaving the current group; the new one is selected in the list.
                Reload(PinTrayMenu.AskNewGroup(switchTo: false) ?? group);
                break;
            case IdRename when group is not null:
                int at = Array.IndexOf(_names, group);
                PinTrayMenu.AskRename(group);
                Reload(at < PinWindow.GroupNames.Count ? PinWindow.GroupNames[at] : null);
                break;
            case IdClose when group is not null:
                PinTrayMenu.AskClose(group);
                Reload(group);
                break;
            case IdUp or IdDown when group is not null:
                PinWindow.MoveGroup(group, Array.IndexOf(_names, group) + (id == IdUp ? -1 : 1));
                Reload(group);
                break;
        }
    }

    private void Switch(string group)
    {
        if (group != PinWindow.CurrentGroup) PinWindow.SwitchGroup(group);
        Reload(group);
    }

    protected override LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam)
    {
        // Groups change in other places too (the tray menu, hotkeys, the command line): the list
        // is brought up to date whenever the window comes to the front.
        if (msg == PInvoke.WM_ACTIVATE && (wParam.Value & 0xFFFF) != 0 && !_list.IsNull) Reload(Selected);
        return base.OnMessage(msg, wParam, lParam);
    }

    protected override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        Reload(Selected);
    }

    protected override void OnClosed() => Current = null;
}
