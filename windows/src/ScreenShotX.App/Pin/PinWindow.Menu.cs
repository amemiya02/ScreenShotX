namespace ScreenShotX.App.Pin;

// The pin's right-click menu (spec 03 §3.3).
internal sealed unsafe partial class PinWindow
{
    private enum MenuItem
    {
        None,
        Copy,
        CopyText,
        Save,
        QuickSave,
        Replace,
        Zoom33,
        Zoom50,
        Zoom100,
        Zoom200,
        RotateRight,
        RotateLeft,
        FlipHorizontal,
        FlipVertical,
        Grayscale,
        Invert,
        Thumbnail,
        ClickThrough,
        Annotate,
        Close,
        Destroy,
        SmoothScaling,
        SelectAll,
        NewGroup,
        Shadow,
        Solo,
        EndSolo,
        OneDesktop,
        Print,
        ReplaceByFile,
        ViewInFolder,
        // Ranges: one entry per background mode, one per group.
        BackgroundFirst = 100,
        GroupFirst = 1000,
    }

    private void ShowMenu()
    {
        var targets = Targets();
        var zoom = PInvoke.CreatePopupMenu();
        Add(zoom, MenuItem.Zoom33, "33.3%");
        Add(zoom, MenuItem.Zoom50, "50%");
        Add(zoom, MenuItem.Zoom100, "100%", check: _zoom == 1.0);
        Add(zoom, MenuItem.Zoom200, "200%");
        PInvoke.AppendMenu(zoom, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        Add(zoom, MenuItem.SmoothScaling, Strings.PinSmoothScaling, check: _smoothScaling);

        var image = PInvoke.CreatePopupMenu();
        Add(image, MenuItem.RotateRight, Strings.PinRotateRight + "\t1");
        Add(image, MenuItem.RotateLeft, Strings.PinRotateLeft + "\t2");
        Add(image, MenuItem.FlipHorizontal, Strings.PinFlipHorizontal + "\t3");
        Add(image, MenuItem.FlipVertical, Strings.PinFlipVertical + "\t4");
        PInvoke.AppendMenu(image, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        Add(image, MenuItem.Grayscale, Strings.PinGrayscale + "\t5");
        Add(image, MenuItem.Invert, Strings.PinInvert + "\t6");

        var groups = PInvoke.CreatePopupMenu();
        var names = GroupNames;
        for (int i = 0; i < names.Count; i++)
            Add(groups, MenuItem.GroupFirst + i, GroupLabel(names[i]), check: names[i] == Group);
        PInvoke.AppendMenu(groups, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        Add(groups, MenuItem.NewGroup, Strings.MenuNewGroup);

        var menu = PInvoke.CreatePopupMenu();
        Add(menu, MenuItem.Copy, Strings.PinCopy + "\tCtrl+C");
        if (SourceText is not null) Add(menu, MenuItem.CopyText, Strings.PinCopyText + "\tCtrl+Shift+C");
        Add(menu, MenuItem.Replace, Strings.PinReplace + "\tCtrl+V");
        Add(menu, MenuItem.ReplaceByFile, Strings.PinReplaceByFile);
        Add(menu, MenuItem.Save, Strings.PinSave + "\tCtrl+S");
        Add(menu, MenuItem.QuickSave, Strings.PinQuickSave + "\tCtrl+Shift+S");
        Add(menu, MenuItem.Print, Strings.PinPrint + "\tCtrl+P");
        if (PinStore.Directory is not null) Add(menu, MenuItem.ViewInFolder, Strings.PinViewInFolder);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)zoom.Value, $"{Strings.PinZoom} ({_zoom * 100:0.#}%)");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)image.Value, Strings.PinImage);
        if (_alpha)
        {
            // Only a picture with transparency has anything to show behind it.
            var background = PInvoke.CreatePopupMenu();
            Add(background, MenuItem.BackgroundFirst + (int)PinBackground.Transparent, Strings.PinBackgroundTransparent, _background == PinBackground.Transparent);
            Add(background, MenuItem.BackgroundFirst + (int)PinBackground.PseudoTransparent, Strings.PinBackgroundPseudo, _background == PinBackground.PseudoTransparent);
            Add(background, MenuItem.BackgroundFirst + (int)PinBackground.DarkCheckerboard, Strings.PinBackgroundDark, _background == PinBackground.DarkCheckerboard);
            Add(background, MenuItem.BackgroundFirst + (int)PinBackground.LightCheckerboard, Strings.PinBackgroundLight, _background == PinBackground.LightCheckerboard);
            PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)background.Value, Strings.PinBackground);
        }
        Add(menu, MenuItem.Annotate, Strings.PinAnnotate + "\tSpace");
        Add(menu, MenuItem.Thumbnail, Strings.PinThumbnail, check: _thumbnail);
        Add(menu, MenuItem.ClickThrough, Strings.PinClickThrough, check: _clickThrough);
        Add(menu, MenuItem.Shadow, Strings.PinShadow, check: _shadow);
        Add(menu, MenuItem.OneDesktop, Strings.PinOneDesktop, check: _oneDesktop);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        // Showing only some pins: this one or the selected ones; while that lasts, the way back.
        if (SoloActive) Add(menu, MenuItem.EndSolo, Strings.PinEndSolo);
        else if (All.Count > targets.Count)
            Add(menu, MenuItem.Solo, targets.Count > 1 ? string.Format(Strings.PinSoloSelected, targets.Count) : Strings.PinSolo);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)groups.Value, Strings.PinMoveToGroup);
        Add(menu, MenuItem.SelectAll, Strings.PinSelectAll + "\tCtrl+A");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        // With several pins selected the last two say how many they act on.
        Add(menu, MenuItem.Close, (targets.Count > 1 ? string.Format(Strings.PinCloseSelected, targets.Count) : Strings.PinClose) + "\tEsc");
        Add(menu, MenuItem.Destroy, (targets.Count > 1 ? string.Format(Strings.PinDestroySelected, targets.Count) : Strings.PinDestroy) + "\tShift+Esc");

        PInvoke.SetForegroundWindow(Handle);
        PInvoke.GetCursorPos(out var pt);
        uint flags = (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY);
        var chosen = (MenuItem)PInvoke.TrackPopupMenuEx(menu, flags, pt.X, pt.Y, Handle, null).Value;
        // Destroying the menu destroys its submenus as well.
        PInvoke.DestroyMenu(menu);
        Run(chosen, names);
    }

    /// <summary>A group as menus name it: its name and how many pins it holds.</summary>
    public static string GroupLabel(string name) =>
        // An ampersand in a name would otherwise underline the next letter.
        string.Format(Strings.MenuGroupEntry, name.Replace("&", "&&"), CountInGroup(name));

    private static void Add(HMENU menu, MenuItem item, string text, bool check = false) =>
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | (check ? MENU_ITEM_FLAGS.MF_CHECKED : 0), (nuint)item, text);

    private void Run(MenuItem item, IReadOnlyList<string> groups)
    {
        if (item >= MenuItem.GroupFirst)
        {
            int index = item - MenuItem.GroupFirst;
            if (index < groups.Count)
                foreach (var pin in Targets()) pin.MoveToGroup(groups[index]);
            return;
        }
        if (item >= MenuItem.BackgroundFirst)
        {
            foreach (var pin in Targets()) pin.SetBackground((PinBackground)(item - MenuItem.BackgroundFirst));
            return;
        }

        switch (item)
        {
            case MenuItem.Copy: CopyImage(); break;
            case MenuItem.CopyText: CopyText(); break;
            case MenuItem.Save: SaveAs(); break;
            case MenuItem.QuickSave: QuickSave(); break;
            case MenuItem.Replace: ReplaceFromClipboard(); break;
            case MenuItem.Zoom33: foreach (var pin in Targets()) pin.SetZoom(1 / 3.0); break;
            case MenuItem.Zoom50: foreach (var pin in Targets()) pin.SetZoom(0.5); break;
            case MenuItem.Zoom100: foreach (var pin in Targets()) pin.SetZoom(1.0); break;
            case MenuItem.Zoom200: foreach (var pin in Targets()) pin.SetZoom(2.0); break;
            case MenuItem.SmoothScaling:
                bool smooth = !_smoothScaling;
                foreach (var pin in Targets()) pin.SetSmoothScaling(smooth);
                break;
            case MenuItem.RotateRight: HandleKey(default, Scan1, false, false); break;
            case MenuItem.RotateLeft: HandleKey(default, Scan2, false, false); break;
            case MenuItem.FlipHorizontal: HandleKey(default, Scan3, false, false); break;
            case MenuItem.FlipVertical: HandleKey(default, Scan4, false, false); break;
            case MenuItem.Grayscale: HandleKey(default, Scan5, false, false); break;
            case MenuItem.Invert: HandleKey(default, Scan6, false, false); break;
            case MenuItem.Annotate: OpenAnnotation(); break;
            case MenuItem.Thumbnail: SetThumbnail(!_thumbnail, null); break;
            case MenuItem.ClickThrough:
                bool through = !_clickThrough;
                foreach (var pin in Targets()) pin.SetClickThrough(through);
                break;
            case MenuItem.Shadow:
                bool shadow = !_shadow;
                foreach (var pin in Targets()) pin.SetShadow(shadow);
                break;
            case MenuItem.OneDesktop:
                bool one = !_oneDesktop;
                foreach (var pin in Targets()) pin.SetOneDesktop(one);
                break;
            case MenuItem.Solo: Solo(Targets()); break;
            case MenuItem.EndSolo: EndSolo(); break;
            case MenuItem.Print: Print(); break;
            case MenuItem.ReplaceByFile: ReplaceByFile(); break;
            case MenuItem.ViewInFolder: ViewInFolder(); break;
            case MenuItem.SelectAll: SelectAll(); break;
            case MenuItem.NewGroup:
                // A new group for these pins: it is created without switching to it.
                var moving = Targets();
                PinTrayMenu.AskNewGroup(name =>
                {
                    if (!CreateGroup(name, switchTo: false)) return;
                    // Some may have been closed while the name was typed.
                    foreach (var pin in moving.Where(Open.Contains)) pin.MoveToGroup(PinManifest.NormalizeGroupName(name));
                });
                break;
            case MenuItem.Close: CloseTargets(); break;
            case MenuItem.Destroy: DiscardTargets(); break;
        }
    }
}
