namespace ScreenShotX.App.Pin;

// Pin groups (spec 03 §3.5), the selection of several pins (spec 03 §3.6), and the commands
// that work on more than one pin.
internal sealed unsafe partial class PinWindow
{
    // Smallest piece of a pin, in logical units, that must be on a screen for the pin to count as reachable.
    private const float ReachDip = 24f;

    private static readonly List<PinWindow> Selection = new();
    // The clipboard as it was right after a pin copied its own picture.
    private static uint _ownCopySequence;
    private static bool _arranging;
    // The group that was current before the last switch; in memory only.
    private static string? _previousGroup;
    // What was dropped on the pin and is not taken up yet.
    private readonly Queue<(OfferedContent Content, bool KeepOriginal)> _drops = new();

    /// <summary>Set by the self-test: answers what <see cref="Ask"/> would ask the user.</summary>
    public static Func<string, bool>? Confirm { get; set; }

    // ---- Groups ----

    public static string CurrentGroup => PinStore.State.CurrentGroup;

    public static IReadOnlyList<string> GroupNames => PinStore.State.Groups;

    /// <summary>How many pins a group holds, closed ones not counted.</summary>
    public static int CountInGroup(string name) => Open.Count(p => p.Group == name);

    /// <summary>How many pins are gone when a group is cleared or closed: closed ones that could come back and ones not shown count, too.</summary>
    public static int CountToLose(string name) => CountInGroup(name) + Closed.Count(p => p.Group == name) + PinStore.State.Pins.Count(p => p.Group == name);

    /// <summary>Runs a group command from the command line or a hotkey (spec 04 §4.7).</summary>
    public static bool Run(GroupCommand command) => command.Action switch
    {
        GroupAction.New => CreateGroup(command.Name),
        GroupAction.Switch => SwitchGroup(command.Name),
        GroupAction.Next => SwitchToNextGroup(),
        GroupAction.Close => CloseGroup(command.Name),
        GroupAction.Rename => RenameGroup(command.Name, command.NewName),
        GroupAction.Previous => SwitchToPreviousGroup(),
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
        else PinStore.Save();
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
        PinStore.Save();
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

    /// <summary>Closes a group and destroys its pins, closed ones included. The last group stays.</summary>
    public static bool CloseGroup(string name)
    {
        var error = PinStore.State.RemoveGroup(name);
        if (error != GroupError.None)
        {
            Log.Warn($"Pin group not closed: {error}");
            return false;
        }
        foreach (var pin in Open.Concat(Closed).Where(p => p.Group == name).ToArray()) pin.Destroy();
        // Closing the current group moved on to another one.
        if (_previousGroup == name || _previousGroup == CurrentGroup) _previousGroup = null;
        ApplyVisibility();
        PinStore.Save();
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
        PinStore.Save();
        return true;
    }

    /// <summary>Moves the pin to another group, on top of the pins already there. It leaves the screen unless that group is the current one.</summary>
    public void MoveToGroup(string name)
    {
        if (!GroupNames.Contains(name) || Group == name || !Open.Remove(this)) return;
        if (Selection.Remove(this)) Refresh();
        _solo?.Remove(this);
        if (_solo is { Count: 0 }) _solo = null;
        Group = name;
        _inPlace = false;
        Open.Add(this);
        ApplyVisibility();
        PinStore.Save();
    }

    /// <summary>
    /// Destroys every pin of the current group, closed ones that belong to it and ones that are
    /// not shown yet or could not be included (spec 04 §4.7 clear-group).
    /// </summary>
    public static void ClearCurrentGroup()
    {
        string group = CurrentGroup;
        ClearSelection();
        PinStore.State.Pins.RemoveAll(p => p.Group == group);
        foreach (var pin in Open.Concat(Closed).Where(p => p.Group == group).ToArray()) pin.Destroy();
        PinStore.Save();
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

    /// <summary>Whether "restore off-screen pins" would move any.</summary>
    public static bool AnyOffScreen => OffScreen(Monitors.Enumerate()).Any();

    /// <summary>The pins, of any group, that no screen shows enough of to grab.</summary>
    private static IEnumerable<PinWindow> OffScreen(IReadOnlyList<MonitorInfo> monitors)
    {
        var screens = monitors.Select(m => m.Bounds).ToList();
        return Open.Where(pin => !PinPlacement.IsReachable(pin.WindowBounds, screens,
            (int)MathF.Round(ReachDip * Monitors.ScaleAt(monitors, new PointI(pin.WindowBounds.X, pin.WindowBounds.Y)))));
    }

    /// <summary>
    /// "Restore off-screen pins" (spec 03 §3.3): they are moved to the middle of the primary
    /// screen. Returns how many moved.
    /// </summary>
    public static int RestoreOffScreen()
    {
        var monitors = Monitors.Enumerate();
        var primary = Monitors.Primary(monitors);
        var lost = OffScreen(monitors).ToList();
        foreach (var pin in lost)
        {
            var corner = PinPlacement.Centered(primary.Bounds, pin.WindowBounds.Width, pin.WindowBounds.Height);
            pin.MoveTo(corner.X, corner.Y);
        }
        if (lost.Count > 0) PinStore.Save();
        Log.Info($"{lost.Count} off-screen pins moved back");
        return lost.Count;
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
        Selection.Add(pin);
        pin.Refresh();
    }

    /// <summary>Mod+A: every visible pin (spec 03 §3.6).</summary>
    public static void SelectAll()
    {
        if (_allHidden) return;
        foreach (var pin in All)
        {
            if (!pin.ShouldShow || Selection.Contains(pin)) continue;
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
        PinStore.Save();
    }

    private void CloseTargets()
    {
        var targets = Targets();
        // Only so many closed pins can come back; the others would be gone. One pin on its own is
        // closed on purpose, also when none is kept.
        int kept = Math.Max(0, AppSettings.Current.MaxRecoverableClosedPins);
        if (targets.Count > Math.Max(1, kept) && !Ask(string.Format(Strings.ConfirmCloseSomeLost, targets.Count, kept))) return;
        foreach (var pin in targets) pin.Close();
    }

    private void DiscardTargets()
    {
        var targets = Targets();
        if (targets.Count > 1 && !Ask(string.Format(Strings.ConfirmDestroy, targets.Count))) return;
        foreach (var pin in targets) pin.Destroy();
    }

    /// <summary>A question before something is lost, or before one action does much more than expected.</summary>
    public static bool Ask(string question)
    {
        if (Confirm is { } answer) return answer(question);
        return PInvoke.MessageBox(default, question, Strings.AppName,
            MESSAGEBOX_STYLE.MB_OKCANCEL | MESSAGEBOX_STYLE.MB_ICONQUESTION | MESSAGEBOX_STYLE.MB_TOPMOST | MESSAGEBOX_STYLE.MB_SETFOREGROUND) == MESSAGEBOX_RESULT.IDOK;
    }

    // ---- The same content pinned again ----

    /// <summary>
    /// The pin on screen that already shows this clipboard content, if any (spec 03 §3.2). A
    /// picture one of our pins has just copied is never a duplicate: copying a pin and pasting
    /// is how a second one is made.
    /// </summary>
    private static PinWindow? DuplicateOf(PinContent content)
    {
        if (_allHidden) return null;
        if (_ownCopySequence != 0 && PInvoke.GetClipboardSequenceNumber() == _ownCopySequence) return null;
        ulong fingerprint = AlphaImage.Fingerprint(content.Pixels, content.Width, content.Height, content.SourceText);
        return All.LastOrDefault(p => p.ShouldShow && p._fingerprint == fingerprint && p._fingerprint != 0);
    }

    // ---- Dropping onto a pin ----

    /// <summary>
    /// Takes over what was dropped on the pin, and says whether there was anything to take. That
    /// is done before the drop ends: a file unpacked for it, by an archive program say, may be
    /// gone afterwards. Only for so many files that the user is asked first the drop ends at
    /// once, because until then the program they were dragged from stands still.
    /// </summary>
    internal bool Drop(OfferedContent content, bool keepOriginal)
    {
        if (content.Files.Count <= FilesWithoutAsking) return Take(content, keepOriginal);
        _drops.Enqueue((content, keepOriginal));
        PInvoke.PostMessage(Handle, DropMessage, default, default);
        return true;
    }

    private void TakeDrop()
    {
        if (_drops.TryDequeue(out var drop) && MayPin(drop.Content.Files.Count) && !Handle.IsNull) Take(drop.Content, drop.KeepOriginal);
    }

    // Images dropped on the pin (spec 03 §3.3): the first replaces the pin's content, or opens a
    // second pin beside it when the original is to be kept; any others become pins of their own next to it.
    private bool Take(OfferedContent offered, bool keepOriginal)
    {
        var corner = ImageOrigin;
        int step = (int)MathF.Round(24 * _scale), taken = 0;
        try
        {
            foreach (var content in PinContent.From(offered, _scale, dropped: true))
            {
                int offset = (keepOriginal ? taken + 1 : taken) * step;
                if (offset == 0) SetContent(content);
                else Create(content, new PointI(corner.X + offset, corner.Y + offset), _scale);
                taken++;
            }
            if (taken == 0) PinHint.Show(Strings.HintNotAnImage);
        }
        catch (OutOfMemoryException ex)
        {
            NoMemory(ex);
        }
        Log.Info($"{taken} items dropped on a pin ({(keepOriginal ? "original kept" : "replaced")})");
        return taken > 0;
    }
}
