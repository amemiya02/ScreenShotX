namespace ScreenShotX.App.Pin;

// Pin groups (spec 03 §3.5), the selection of several pins (spec 03 §3.6), and the commands
// that work on more than one pin.
internal sealed unsafe partial class PinWindow
{
    // Smallest piece of a pin, in logical units, that must be on a screen for the pin to count as reachable.
    private const float ReachDip = 24f;

    private static readonly List<PinWindow> Selection = new();
    // The pin that lost the focus to the pin that has it now.
    private static PinWindow? _previousActive;
    // The clipboard as it was right after a pin copied its own picture.
    private static uint _ownCopySequence;
    private static bool _arranging;
    // The group that was current before the last switch; in memory only.
    private static string? _previousGroup;

    /// <summary>Asks before several pins are closed or destroyed at once. The self-test answers for the user.</summary>
    public static Func<string, bool>? Confirm { get; set; }

    // ---- Groups ----

    public static string CurrentGroup => PinStore.State.CurrentGroup;

    public static IReadOnlyList<string> GroupNames => PinStore.State.Groups;

    /// <summary>How many pins a group holds, closed ones not counted.</summary>
    public static int CountInGroup(string name) => Open.Count(p => p.Group == name);

    /// <summary>Runs a group command from the command line or a hotkey (spec 04 §4.7).</summary>
    public static bool Run(GroupCommand command) => command.Action switch
    {
        GroupAction.New => CreateGroup(command.Name),
        GroupAction.Switch => SwitchGroup(command.Name),
        GroupAction.Next => SwitchToNextGroup(),
        GroupAction.Close => CloseGroup(command.Name),
        GroupAction.Rename => RenameGroup(command.Name, command.NewName),
        GroupAction.Previous => SwitchToPreviousGroup(),
        GroupAction.Manager => GroupManagerWindow.Open() is not null,
        _ => false,
    };

    /// <summary>Creates a group and, unless told otherwise, switches to it.</summary>
    public static bool CreateGroup(string name, bool switchTo = true)
    {
        var error = PinStore.State.AddGroup(name);
        if (error != GroupError.None)
        {
            Log.Warn($"Pin group not created: {error}");
            return false;
        }
        Log.Info("Pin group created");
        if (switchTo) SwitchGroup(PinManifest.NormalizeGroupName(name), flash: false);
        else PinStore.SaveManifest();
        return true;
    }

    /// <summary>Shows the pins of another group instead of the current one's. Also ends "hide all".</summary>
    public static bool SwitchGroup(string name, bool flash = true)
    {
        if (!GroupNames.Contains(name))
        {
            Log.Warn("No pin group of that name");
            return false;
        }
        ClearSelection();
        if (name != CurrentGroup) _previousGroup = CurrentGroup;
        PinStore.State.CurrentGroup = name;
        // Switching is a request to see that group, all of it.
        _allHidden = false;
        _solo = null;
        ApplyVisibility();
        if (flash && AppSettings.Current.PinFlashOnGroupSwitch)
            foreach (var pin in All) pin.Flash();
        PinStore.SaveManifest();
        Log.Info($"Pin group switched ({CountInGroup(name)} pins)");
        return true;
    }

    /// <summary>The group switch hotkey: on to the next group, with a line saying which it is.</summary>
    public static bool SwitchToNextGroup()
    {
        if (GroupNames.Count < 2)
        {
            PinHint.Show(Strings.HintOnlyOneGroup);
            return false;
        }
        SwitchGroup(PinStore.State.NextGroup);
        PinHint.Show(string.Format(Strings.HintGroup, CurrentGroup, CountInGroup(CurrentGroup)));
        return true;
    }

    /// <summary>The group that was current before the last switch, if it still exists.</summary>
    public static string? PreviousGroup => _previousGroup is { } name && name != CurrentGroup && GroupNames.Contains(name) ? name : null;

    /// <summary>Back to the group that was current before the last switch (spec 03 §3.5), with a line saying which it is.</summary>
    public static bool SwitchToPreviousGroup()
    {
        if (PreviousGroup is not { } previous)
        {
            PinHint.Show(Strings.HintNoPreviousGroup);
            return false;
        }
        SwitchGroup(previous);
        PinHint.Show(string.Format(Strings.HintGroup, CurrentGroup, CountInGroup(CurrentGroup)));
        return true;
    }

    /// <summary>Puts a group at another place in the list of groups (spec 03 §3.5).</summary>
    public static bool MoveGroup(string name, int index)
    {
        if (PinStore.State.MoveGroup(name, index) != GroupError.None) return false;
        PinStore.SaveManifest();
        return true;
    }

    /// <summary>Closes a group and destroys its pins, closed ones included. The last group stays.</summary>
    public static bool CloseGroup(string name)
    {
        var error = PinStore.State.RemoveGroup(name);
        if (error != GroupError.None)
        {
            Log.Warn($"Pin group not closed: {error}");
            return false;
        }
        foreach (var pin in Open.Concat(Closed).Where(p => p.Group == name).ToArray()) pin.Discard();
        // Closing the current group moved on to another one.
        if (_previousGroup == name || _previousGroup == CurrentGroup) _previousGroup = null;
        ApplyVisibility();
        PinStore.SaveManifest();
        Log.Info("Pin group closed");
        return true;
    }

    public static bool RenameGroup(string old, string renamed)
    {
        var error = PinStore.State.RenameGroup(old, renamed);
        if (error != GroupError.None)
        {
            Log.Warn($"Pin group not renamed: {error}");
            return false;
        }
        renamed = PinManifest.NormalizeGroupName(renamed);
        if (_previousGroup == old) _previousGroup = renamed;
        foreach (var pin in Open.Concat(Closed))
            if (pin.Group == old) pin.Group = renamed;
        PinStore.SaveManifest();
        return true;
    }

    /// <summary>Moves the pin to another group, on top of the pins already there. It leaves the screen unless that group is the current one.</summary>
    public void MoveToGroup(string name)
    {
        if (!GroupNames.Contains(name) || Group == name || !Open.Remove(this)) return;
        Selection.Remove(this);
        _solo?.Remove(this);
        if (_solo is { Count: 0 }) _solo = null;
        Group = name;
        Open.Add(this);
        ApplyVisibility();
        PinStore.SaveManifest();
    }

    /// <summary>Destroys every pin of the current group, closed ones that belong to it included (spec 04 §4.7 clear-group).</summary>
    public static void ClearCurrentGroup()
    {
        string group = CurrentGroup;
        ClearSelection();
        foreach (var pin in Open.Concat(Closed).Where(p => p.Group == group).ToArray()) pin.Discard();
    }

    // Shows the current group's pins, back to front so their order is kept, and hides the rest.
    private static void ApplyVisibility()
    {
        // Hiding the pin that has the keyboard makes the system pick another window, perhaps
        // another pin: that is no reason to change the pins' order.
        _arranging = true;
        try
        {
            foreach (var pin in Open.ToArray())
            {
                if (pin.ShouldShow) pin.ShowOnTop();
                else PInvoke.ShowWindow(pin.Handle, SHOW_WINDOW_CMD.SW_HIDE);
            }
        }
        finally
        {
            _arranging = false;
        }
    }

    /// <summary>
    /// "Restore off-screen pins" (spec 03 §3.3): every pin, of any group, that no screen shows
    /// enough of to grab is moved to the middle of the primary screen. Returns how many moved.
    /// </summary>
    public static int RestoreOffScreen()
    {
        var monitors = Monitors.Enumerate();
        var screens = monitors.Select(m => m.Bounds).ToList();
        var primary = monitors.FirstOrDefault(m => m.IsPrimary, monitors[0]);
        int moved = 0;
        foreach (var pin in Open)
        {
            var bounds = pin.WindowBounds;
            int reach = (int)MathF.Round(ReachDip * Monitors.ScaleAt(monitors, new PointI(bounds.X, bounds.Y)));
            if (PinPlacement.IsReachable(bounds, screens, reach)) continue;
            var corner = PinPlacement.Centered(primary.Bounds, bounds.Width, bounds.Height);
            pin.MoveTo(corner.X, corner.Y);
            moved++;
        }
        if (moved > 0) PinStore.SaveManifest();
        Log.Info($"{moved} off-screen pins moved back");
        return moved;
    }

    // ---- Selection ----

    /// <summary>The pins selected together, in the order they were picked.</summary>
    public static IReadOnlyList<PinWindow> Selected => Selection;

    public bool IsSelected => Selection.Contains(this);

    /// <summary>Mod + click: the pin joins the selection or leaves it (spec 03 §3.6).</summary>
    public static void ToggleSelected(PinWindow pin)
    {
        if (Selection.Remove(pin))
        {
            pin.Refresh();
            return;
        }
        // Optionally the pin that was active when the selection began is part of it.
        if (Selection.Count == 0 && AppSettings.Current.PinMultiSelectIncludesActive &&
            _previousActive is { } before && !ReferenceEquals(before, pin) && Open.Contains(before) && before.ShouldShow)
        {
            Selection.Add(before);
            before.Refresh();
        }
        Selection.Add(pin);
        pin.Refresh();
    }

    /// <summary>Mod+A: every visible pin (spec 03 §3.6).</summary>
    public static void SelectAll()
    {
        if (_allHidden) return;
        foreach (var pin in All)
        {
            if (Selection.Contains(pin)) continue;
            Selection.Add(pin);
            pin.Refresh();
        }
    }

    public static void ClearSelection()
    {
        if (Selection.Count == 0) return;
        var was = Selection.ToArray();
        Selection.Clear();
        foreach (var pin in was) pin.Refresh();
    }

    /// <summary>What an operation on this pin applies to: the whole selection if the pin is in it, else the pin alone.</summary>
    private IReadOnlyList<PinWindow> Targets() => IsSelected ? Selection.ToArray() : [this];

    private void NudgeTargets(int dx, int dy)
    {
        foreach (var pin in Targets())
        {
            var bounds = pin.WindowBounds;
            pin.MoveTo(bounds.X + dx, bounds.Y + dy);
        }
        PinStore.SaveManifest();
    }

    private void CloseTargets()
    {
        var targets = Targets();
        if (targets.Count > 1 && AppSettings.Current.PinConfirmCloseMultiple)
        {
            // Only so many closed pins can come back; the others would be gone.
            int kept = Math.Max(0, AppSettings.Current.MaxRecoverableClosedPins);
            string question = targets.Count > kept
                ? string.Format(Strings.ConfirmCloseSomeLost, targets.Count, kept)
                : string.Format(Strings.ConfirmClose, targets.Count);
            if (!Ask(question)) return;
        }
        foreach (var pin in targets) pin.Close();
    }

    private void DiscardTargets()
    {
        var targets = Targets();
        if (targets.Count > 1 && AppSettings.Current.PinConfirmDestroyMultiple && !Ask(string.Format(Strings.ConfirmDestroy, targets.Count))) return;
        foreach (var pin in targets) pin.Discard();
    }

    private bool Ask(string question)
    {
        if (Confirm is { } answer) return answer(question);
        var result = PInvoke.MessageBox(Handle, question, Strings.AppName,
            MESSAGEBOX_STYLE.MB_OKCANCEL | MESSAGEBOX_STYLE.MB_ICONQUESTION | MESSAGEBOX_STYLE.MB_TOPMOST);
        return result == MESSAGEBOX_RESULT.IDOK;
    }

    // ---- The same content pinned again ----

    /// <summary>
    /// The pin on screen that already shows this clipboard content, if any (spec 03 §3.2). A
    /// picture one of our pins has just copied is never a duplicate: copying a pin and pasting
    /// is how a second one is made.
    /// </summary>
    private static PinWindow? DuplicateOf(PinContent content)
    {
        if (!AppSettings.Current.PinDuplicateCheck || _allHidden) return null;
        if (_ownCopySequence != 0 && PInvoke.GetClipboardSequenceNumber() == _ownCopySequence) return null;
        ulong fingerprint = AlphaImage.Fingerprint(content.Pixels, content.Width, content.Height, content.SourceText);
        return All.LastOrDefault(p => p._fingerprint == fingerprint && p._fingerprint != 0);
    }

    // ---- Dropping onto a pin ----

    /// <summary>
    /// Images dropped on the pin (spec 03 §3.3). The first replaces the pin's content, or opens
    /// a second pin beside it when the original is to be kept; any others become pins of their
    /// own next to it.
    /// </summary>
    internal void Drop(IReadOnlyList<PinContent> contents, bool keepOriginal)
    {
        if (contents.Count == 0) return;
        var corner = ImageOrigin;
        int step = (int)MathF.Round(24 * _scale);
        for (int i = 0; i < contents.Count; i++)
        {
            var c = contents[i];
            if (i == 0 && !keepOriginal)
            {
                ReplaceWith(c);
                continue;
            }
            int offset = (keepOriginal ? i + 1 : i) * step;
            Create(c.Pixels, c.Width, c.Height, new PointI(corner.X + offset, corner.Y + offset), _scale, c.SourceText, c.Kind, c.Animation);
        }
        Log.Info($"{contents.Count} items dropped on a pin ({(keepOriginal ? "original kept" : "replaced")})");
    }
}
