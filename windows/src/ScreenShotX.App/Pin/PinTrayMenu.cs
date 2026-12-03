namespace ScreenShotX.App.Pin;

/// <summary>
/// The pin entries of the tray menu: the groups, switching between them, and bringing back
/// pins that are off every screen (spec 03 §3.3, §3.5). The app's menu calls <see cref="Append"/>
/// while it is built and <see cref="Handle"/> with the entry that was chosen.
/// </summary>
internal static unsafe class PinTrayMenu
{
    // Kept clear of the app's own menu ids.
    private const int NextGroup = 5000, RestorePins = 5001, NewGroup = 5002, RenameGroup = 5003, CloseGroup = 5004, ClearGroup = 5005,
        PreviousGroup = 5006, ManageGroups = 5007, EndSolo = 5008, ClickThroughOff = 5009;
    // Each group has a submenu of its own: switch to it, rename it, close it.
    public const int GroupFirst = 5100, GroupLast = 5999, GroupSwitch = 0, GroupRename = 1, GroupClose = 2, PerGroup = 3;
    private static string[] _shown = [];

    /// <summary>Adds the pin entries to the tray menu.</summary>
    /// <param name="nextGroupKey">The hotkey that switches groups, as shown to the user; null when there is none.</param>
    public static void Append(HMENU menu, string? nextGroupKey)
    {
        var groups = PInvoke.CreatePopupMenu();
        _shown = [.. PinWindow.GroupNames];
        for (int i = 0; i < _shown.Length && GroupFirst + (i + 1) * PerGroup - 1 <= GroupLast; i++)
        {
            bool current = _shown[i] == PinWindow.CurrentGroup;
            int first = GroupFirst + i * PerGroup;
            var one = PInvoke.CreatePopupMenu();
            PInvoke.AppendMenu(one, MENU_ITEM_FLAGS.MF_STRING | (current ? MENU_ITEM_FLAGS.MF_GRAYED : 0), (nuint)(first + GroupSwitch), Strings.MenuGroupSwitch);
            PInvoke.AppendMenu(one, MENU_ITEM_FLAGS.MF_STRING, (nuint)(first + GroupRename), Strings.MenuGroupRename);
            PInvoke.AppendMenu(one, MENU_ITEM_FLAGS.MF_STRING | (_shown.Length > 1 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), (nuint)(first + GroupClose), Strings.MenuGroupClose);
            PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_POPUP | (current ? MENU_ITEM_FLAGS.MF_CHECKED : 0), (nuint)one.Value, PinWindow.GroupLabel(_shown[i]));
        }
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (_shown.Length > 1 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), NextGroup,
            nextGroupKey is null ? Strings.MenuNextGroup : Strings.MenuNextGroup + (char)9 + nextGroupKey);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (PinWindow.PreviousGroup is null ? MENU_ITEM_FLAGS.MF_GRAYED : 0), PreviousGroup, Strings.MenuPreviousGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING, ManageGroups, Strings.MenuManageGroups);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING, NewGroup, Strings.MenuNewGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING, RenameGroup, Strings.MenuRenameGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (_shown.Length > 1 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), CloseGroup, Strings.MenuCloseGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (PinWindow.All.Count > 0 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), ClearGroup, Strings.MenuClearGroup);

        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)groups.Value, Strings.MenuGroups);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, RestorePins, Strings.MenuRestorePins);
        // Two ways back that are only offered while there is something to come back from.
        if (PinWindow.SoloActive) PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, EndSolo, Strings.MenuEndSolo);
        if (PinWindow.AnyClickThrough) PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, ClickThroughOff, Strings.MenuClickThroughOff);
    }

    /// <summary>The menu entry of one group's submenu: <see cref="GroupSwitch"/>, <see cref="GroupRename"/> or <see cref="GroupClose"/>.</summary>
    public static int GroupEntry(int groupIndex, int action) => GroupFirst + groupIndex * PerGroup + action;

    /// <summary>Carries out a chosen entry. Returns false if the entry is not one of the pin entries.</summary>
    public static bool Handle(int chosen)
    {
        switch (chosen)
        {
            case NextGroup:
                PinWindow.SwitchToNextGroup();
                return true;
            case RestorePins:
                RestoreOffScreen();
                return true;
            case NewGroup:
                AskNewGroup(switchTo: true);
                return true;
            case RenameGroup:
                AskRename(PinWindow.CurrentGroup);
                return true;
            case CloseGroup:
                AskClose(PinWindow.CurrentGroup);
                return true;
            case ClearGroup:
                int count = PinWindow.All.Count;
                if (count > 0 && Confirm(string.Format(Strings.ConfirmClearGroup, count))) PinWindow.ClearCurrentGroup();
                return true;
            case PreviousGroup:
                PinWindow.SwitchToPreviousGroup();
                return true;
            case ManageGroups:
                GroupManagerWindow.Open();
                return true;
            case EndSolo:
                PinWindow.EndSolo();
                return true;
            case ClickThroughOff:
                PinWindow.ClickThroughOffAll();
                return true;
            case >= GroupFirst and <= GroupLast when (chosen - GroupFirst) / PerGroup < _shown.Length:
                string group = _shown[(chosen - GroupFirst) / PerGroup];
                // The menu was built a moment ago; the group may be gone since.
                if (!PinWindow.GroupNames.Contains(group)) return true;
                switch ((chosen - GroupFirst) % PerGroup)
                {
                    case GroupSwitch: PinWindow.SwitchGroup(group); break;
                    case GroupRename: AskRename(group); break;
                    case GroupClose: AskClose(group); break;
                }
                return true;
        }
        return false;
    }

    /// <summary>"Restore off-screen pins", with a line saying what happened.</summary>
    public static void RestoreOffScreen()
    {
        int moved = PinWindow.RestoreOffScreen();
        PinHint.Show(moved > 0 ? string.Format(Strings.HintRestored, moved) : Strings.HintNothingOffScreen);
    }

    /// <summary>Asks for a name and creates the group. Returns the group's name, or null if none was created.</summary>
    public static string? AskNewGroup(bool switchTo)
    {
        if (NameDialog.Ask(Strings.GroupNewTitle, Strings.GroupNameLabel) is not { } name) return null;
        name = PinManifest.NormalizeGroupName(name);
        if (PinWindow.GroupNames.Contains(name))
        {
            Tell(string.Format(Strings.GroupExists, name));
            return null;
        }
        return PinWindow.CreateGroup(name, switchTo) ? name : null;
    }

    public static void AskRename(string group)
    {
        if (NameDialog.Ask(Strings.GroupRenameTitle, Strings.GroupNameLabel, group) is not { } name) return;
        name = PinManifest.NormalizeGroupName(name);
        if (name == group) return;
        if (PinWindow.GroupNames.Contains(name)) Tell(string.Format(Strings.GroupExists, name));
        else PinWindow.RenameGroup(group, name);
    }

    public static void AskClose(string group)
    {
        if (PinWindow.GroupNames.Count < 2)
        {
            Tell(Strings.LastGroup);
            return;
        }
        int count = PinWindow.CountInGroup(group);
        // An empty group has nothing to lose.
        if (count > 0 && !Confirm(string.Format(Strings.ConfirmCloseGroup, group, count))) return;
        PinWindow.CloseGroup(group);
    }

    private static bool Confirm(string question)
    {
        if (PinWindow.Confirm is { } answer) return answer(question);
        return PInvoke.MessageBox(default, question, Strings.AppName,
            MESSAGEBOX_STYLE.MB_OKCANCEL | MESSAGEBOX_STYLE.MB_ICONWARNING | MESSAGEBOX_STYLE.MB_TOPMOST | MESSAGEBOX_STYLE.MB_SETFOREGROUND) == MESSAGEBOX_RESULT.IDOK;
    }

    private static void Tell(string message)
    {
        if (PinWindow.Confirm is not null)
        {
            Log.Info("Pin group message not shown while answers are automatic");
            return;
        }
        PInvoke.MessageBox(default, message, Strings.AppName,
            MESSAGEBOX_STYLE.MB_OK | MESSAGEBOX_STYLE.MB_ICONINFORMATION | MESSAGEBOX_STYLE.MB_TOPMOST | MESSAGEBOX_STYLE.MB_SETFOREGROUND);
    }
}
