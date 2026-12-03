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
    }

    private void ShowMenu()
    {
        var zoom = PInvoke.CreatePopupMenu();
        Add(zoom, MenuItem.Zoom33, "33.3%");
        Add(zoom, MenuItem.Zoom50, "50%");
        Add(zoom, MenuItem.Zoom100, "100%", check: _zoom == 1.0);
        Add(zoom, MenuItem.Zoom200, "200%");

        var image = PInvoke.CreatePopupMenu();
        Add(image, MenuItem.RotateRight, Strings.PinRotateRight + "\t1");
        Add(image, MenuItem.RotateLeft, Strings.PinRotateLeft + "\t2");
        Add(image, MenuItem.FlipHorizontal, Strings.PinFlipHorizontal + "\t3");
        Add(image, MenuItem.FlipVertical, Strings.PinFlipVertical + "\t4");
        PInvoke.AppendMenu(image, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        Add(image, MenuItem.Grayscale, Strings.PinGrayscale + "\t5");
        Add(image, MenuItem.Invert, Strings.PinInvert + "\t6");

        var menu = PInvoke.CreatePopupMenu();
        Add(menu, MenuItem.Copy, Strings.PinCopy + "\tCtrl+C");
        if (SourceText is not null) Add(menu, MenuItem.CopyText, Strings.PinCopyText + "\tCtrl+Shift+C");
        Add(menu, MenuItem.Replace, Strings.PinReplace + "\tCtrl+V");
        Add(menu, MenuItem.Save, Strings.PinSave + "\tCtrl+S");
        Add(menu, MenuItem.QuickSave, Strings.PinQuickSave + "\tCtrl+Shift+S");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)zoom.Value, $"{Strings.PinZoom} ({_zoom * 100:0.#}%)");
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_POPUP, (nuint)image.Value, Strings.PinImage);
        Add(menu, MenuItem.Annotate, Strings.PinAnnotate + "\tSpace");
        Add(menu, MenuItem.Thumbnail, Strings.PinThumbnail, check: _thumbnail);
        Add(menu, MenuItem.ClickThrough, Strings.PinClickThrough, check: _clickThrough);
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_SEPARATOR, 0, (string?)null);
        Add(menu, MenuItem.Close, Strings.PinClose + "\tEsc");
        Add(menu, MenuItem.Destroy, Strings.PinDestroy + "\tShift+Esc");

        PInvoke.SetForegroundWindow(Handle);
        PInvoke.GetCursorPos(out var pt);
        uint flags = (uint)(TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY);
        var chosen = (MenuItem)PInvoke.TrackPopupMenuEx(menu, flags, pt.X, pt.Y, Handle, null).Value;
        // Destroying the menu destroys its submenus as well.
        PInvoke.DestroyMenu(menu);
        Run(chosen);
    }

    private static void Add(HMENU menu, MenuItem item, string text, bool check = false) =>
        PInvoke.AppendMenu(menu, MENU_ITEM_FLAGS.MF_STRING | (check ? MENU_ITEM_FLAGS.MF_CHECKED : 0), (nuint)item, text);

    private void Run(MenuItem item)
    {
        switch (item)
        {
            case MenuItem.Copy: CopyImage(); break;
            case MenuItem.CopyText: CopyText(); break;
            case MenuItem.Save: SaveAs(); break;
            case MenuItem.QuickSave: ImageOutput.QuickSave(_pixels, _width, _height, null); break;
            case MenuItem.Replace: ReplaceFromClipboard(); break;
            case MenuItem.Zoom33: SetZoom(1 / 3.0); break;
            case MenuItem.Zoom50: SetZoom(0.5); break;
            case MenuItem.Zoom100: SetZoom(1.0); break;
            case MenuItem.Zoom200: SetZoom(2.0); break;
            case MenuItem.RotateRight: Transform(ImageOps.RotateClockwise(_pixels, _width, _height), _height, _width); break;
            case MenuItem.RotateLeft: Transform(ImageOps.RotateCounterClockwise(_pixels, _width, _height), _height, _width); break;
            case MenuItem.FlipHorizontal: Transform(ImageOps.FlipHorizontal(_pixels, _width, _height), _width, _height); break;
            case MenuItem.FlipVertical: Transform(ImageOps.FlipVertical(_pixels, _width, _height), _width, _height); break;
            case MenuItem.Grayscale: Transform(ImageOps.Grayscale(_pixels), _width, _height); break;
            case MenuItem.Invert: Transform(ImageOps.Invert(_pixels), _width, _height); break;
            case MenuItem.Annotate: Annotate?.Invoke(this); break;
            case MenuItem.Thumbnail: SetThumbnail(!_thumbnail, null); break;
            case MenuItem.ClickThrough: SetClickThrough(!_clickThrough); break;
            case MenuItem.Close: Close(); break;
            case MenuItem.Destroy: Discard(); break;
        }
    }
}
