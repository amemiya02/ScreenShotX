namespace ScreenShotX.App.Pin;

/// <summary>
/// The pin entries of the tray menu: the groups, switching between them, and bringing back
/// pins that are off every screen (spec 03 §3.3, §3.5). The app's menu calls <see cref="Append"/>
/// while it is built and <see cref="Handle"/> with the entry that was chosen.
/// </summary>
internal static unsafe class PinTrayMenu
{
    // Kept clear of the app's own menu ids.
    private const int NextGroup = 5000, RestorePins = 5001, NewGroup = 5002, RenameGroup = 5003, CloseGroup = 5004, ClearGroup = 5005;
    private const int GroupFirst = 5100, GroupLast = 5999;
    private static string[] _shown = [];

    /// <summary>Adds the pin entries to the tray menu.</summary>
    /// <param name="nextGroupKey">The hotkey that switches groups, as shown to the user; null when there is none.</param>
    public static void Append(HMENU menu, string? nextGroupKey)
    {
        var groups = PInvoke.CreatePopupMenu();
        _shown = [.. PinWindow.GroupNames];
        for (int i = 0; i < _shown.Length && GroupFirst + i <= GroupLast; i++)
        {
            bool current = _shown[i] == PinWindow.CurrentGroup;
            PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (current ? MENU_ITEM_FLAGS.MF_CHECKED : 0), (nuint)(GroupFirst + i), PinWindow.GroupLabel(_shown[i]));
        }
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (_shown.Length > 1 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), NextGroup,
            nextGroupKey is null ? Strings.MenuNextGroup : Strings.MenuNextGroup + (char)9 + nextGroupKey);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING, NewGroup, Strings.MenuNewGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING, RenameGroup, Strings.MenuRenameGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (_shown.Length > 1 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), CloseGroup, Strings.MenuCloseGroup);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_STRING | (PinWindow.All.Count > 0 ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), ClearGroup, Strings.MenuClearGroup);

        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)groups.Value, Strings.MenuGroups);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING, RestorePins, Strings.MenuRestorePins);
    }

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
            case >= GroupFirst and <= GroupLast when chosen - GroupFirst < _shown.Length:
                PinWindow.SwitchGroup(_shown[chosen - GroupFirst]);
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

    private static void AskRename(string group)
    {
        if (NameDialog.Ask(Strings.GroupRenameTitle, Strings.GroupNameLabel, group) is not { } name) return;
        name = PinManifest.NormalizeGroupName(name);
        if (name == group) return;
        if (PinWindow.GroupNames.Contains(name)) Tell(string.Format(Strings.GroupExists, name));
        else PinWindow.RenameGroup(group, name);
    }

    private static void AskClose(string group)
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
