namespace ScreenShotX.App.Pin;

/// <summary>
/// The pin entries of the tray menu: the groups, and bringing back pins that are out of reach
/// (spec 03 §3.3, §3.5). The app's menu calls <see cref="Append"/> while it is built and
/// <see cref="Handle"/> with the entry that was chosen.
/// </summary>
internal static unsafe class PinTrayMenu
{
    // Kept clear of the app's own menu ids.
    public const int RestorePins = 5001, NewGroup = 5002, RenameGroup = 5003, CloseGroup = 5004, ClearGroup = 5005, EndSolo = 5006, ClickThroughOff = 5007, GroupFirst = 5100;
    private static string[] _shown = [];

    /// <summary>Adds the pin entries to the tray menu.</summary>
    /// <param name="nextGroupKey">The hotkey that switches groups, as shown to the user; null when there is none.</param>
    public static void Append(HMENU menu, string? nextGroupKey)
    {
        var groups = PInvoke.CreatePopupMenu();
        _shown = [.. PinWindow.GroupNames];
        for (int i = 0; i < _shown.Length; i++)
        {
            // The key that goes on to the next group is shown where it would lead.
            bool next = nextGroupKey is not null && _shown.Length > 1 && _shown[i] == PinStore.State.NextGroup;
            Add(groups, GroupFirst + i, PinWindow.GroupLabel(_shown[i]) + (next ? "\t" + nextGroupKey : ""), check: _shown[i] == PinWindow.CurrentGroup);
        }
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        Add(groups, NewGroup, Strings.MenuNewGroup);
        Add(groups, RenameGroup, Strings.MenuRenameGroup);
        Add(groups, ClearGroup, Strings.MenuClearGroup, enabled: PinWindow.CountToLose(PinWindow.CurrentGroup) > 0);
        Add(groups, CloseGroup, Strings.MenuCloseGroup, enabled: _shown.Length > 1);

        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)groups.Value, Strings.MenuGroups);
        // Ways back, offered only while there is something to come back from.
        if (PinWindow.AnyOffScreen) Add(menu, RestorePins, Strings.MenuRestorePins);
        if (PinWindow.SoloActive) Add(menu, EndSolo, Strings.MenuEndSolo);
        if (PinWindow.AnyClickThrough) Add(menu, ClickThroughOff, Strings.MenuClickThroughOff);
    }

    private static void Add(HMENU menu, int id, string text, bool check = false, bool enabled = true) =>
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | (check ? MENU_ITEM_FLAGS.MF_CHECKED : 0) | (enabled ? 0 : MENU_ITEM_FLAGS.MF_GRAYED), (nuint)id, text);

    /// <summary>Carries out a chosen entry. Returns false if the entry is not one of the pin entries.</summary>
    public static bool Handle(int chosen)
    {
        switch (chosen)
        {
            case RestorePins: RestoreOffScreen(); break;
            case NewGroup: AskNewGroup(name => PinWindow.CreateGroup(name)); break;
            case RenameGroup: AskRename(PinWindow.CurrentGroup); break;
            case CloseGroup: AskClose(PinWindow.CurrentGroup); break;
            case ClearGroup:
                int count = PinWindow.CountToLose(PinWindow.CurrentGroup);
                if (count > 0 && PinWindow.Ask(string.Format(Strings.ConfirmClearGroup, count))) PinWindow.ClearCurrentGroup();
                break;
            case EndSolo: PinWindow.EndSolo(); break;
            case ClickThroughOff: PinWindow.ClickThroughOffAll(); break;
            case >= GroupFirst when chosen - GroupFirst < _shown.Length:
                // The menu was built a moment ago; the group may be gone since.
                string group = _shown[chosen - GroupFirst];
                if (PinWindow.GroupNames.Contains(group)) PinWindow.SwitchGroup(group);
                break;
            default: return false;
        }
        return true;
    }

    /// <summary>"Restore off-screen pins", with a line saying what happened.</summary>
    public static void RestoreOffScreen()
    {
        int moved = PinWindow.RestoreOffScreen();
        PinHint.Show(moved > 0 ? string.Format(Strings.HintRestored, moved) : Strings.HintNothingOffScreen);
    }

    /// <summary>Asks for a name that no group has yet and hands it on.</summary>
    public static void AskNewGroup(Action<string> named) => NameDialog.Ask(Strings.GroupNewTitle, "", NameTaken, named);

    private static void AskRename(string group) => NameDialog.Ask(Strings.GroupRenameTitle, group,
        name => PinManifest.NormalizeGroupName(name) == group ? null : NameTaken(name), name => PinWindow.RenameGroup(group, name));

    private static string? NameTaken(string name) =>
        PinWindow.GroupNames.Contains(PinManifest.NormalizeGroupName(name)) ? string.Format(Strings.GroupExists, name) : null;

    private static void AskClose(string group)
    {
        int count = PinWindow.CountToLose(group);
        // An empty group has nothing to lose.
        if (count == 0 || PinWindow.Ask(string.Format(Strings.ConfirmCloseGroup, group, count))) PinWindow.CloseGroup(group);
    }
}
