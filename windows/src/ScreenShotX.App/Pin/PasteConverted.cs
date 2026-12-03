using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Pasting the clipboard into the program in front in another form (spec 03 §3.8): its text
/// as a picture of the text, or its formatted text as plain text. The converted content is put
/// on the clipboard and Ctrl+V is sent to the window that has the keyboard.
/// </summary>
internal static unsafe class PasteConverted
{
    private const int ModifierWaitMilliseconds = 1000;

    private static readonly VIRTUAL_KEY[] Modifiers =
        [VIRTUAL_KEY.VK_SHIFT, VIRTUAL_KEY.VK_CONTROL, VIRTUAL_KEY.VK_MENU, VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_RWIN];

    /// <summary>Returns true when the clipboard was converted and the paste keys were sent.</summary>
    /// <param name="clipboardOwner">One of our windows, to open the clipboard with.</param>
    /// <param name="onlyInto">Set by the self-test: the keys are sent only while this window is in front.</param>
    public static bool Run(bool asImage, HWND clipboardOwner, HWND onlyInto = default)
    {
        if (PInvoke.GetForegroundWindow().IsNull)
        {
            Log.Info("Paste converted: no window in front to paste into");
            return false;
        }
        if (!(asImage ? TextToImage(clipboardOwner) : ToPlainText(clipboardOwner))) return false;

        // The keys of the hotkey that started this are still down; with them Ctrl+V would be
        // another shortcut. Nothing is sent before they are released.
        long start = Environment.TickCount64;
        while (Modifiers.Any(key => (PInvoke.GetAsyncKeyState((int)key) & 0x8000) != 0))
        {
            if (Environment.TickCount64 - start > ModifierWaitMilliseconds)
            {
                Log.Info("Paste converted: the modifier keys were not released; the content is on the clipboard, nothing was pasted");
                PinHint.Show(Strings.HintPasteKeysHeld);
                return false;
            }
            Thread.Sleep(10);
        }

        if (!onlyInto.IsNull && PInvoke.GetForegroundWindow() != onlyInto) return false;
        var keys = stackalloc INPUT[4];
        keys[0] = Key(VIRTUAL_KEY.VK_CONTROL, up: false);
        keys[1] = Key(VIRTUAL_KEY.VK_V, up: false);
        keys[2] = Key(VIRTUAL_KEY.VK_V, up: true);
        keys[3] = Key(VIRTUAL_KEY.VK_CONTROL, up: true);
        uint sent = PInvoke.SendInput(4, keys, sizeof(INPUT));
        Log.Info(sent == 4
            ? $"Paste converted: clipboard {(asImage ? "text as a picture" : "as plain text")}, paste keys sent"
            : "Paste converted: the paste keys could not be sent");
        return sent == 4;
    }

    /// <summary>
    /// Replaces text on the clipboard with a picture of it, laid out as a text pin would be:
    /// formatted when it was copied with formatting (unless that is ignored), plain otherwise.
    /// A picture that is there already stays.
    /// </summary>
    public static bool TextToImage(HWND owner)
    {
        if (PinClipboard.TryGetImage(owner, out _, out _, out _)) return true;
        float scale = Monitors.ScaleAt(Monitors.Enumerate(), CursorPosition());
        string? text = ClipboardText.TryGet(owner);
        PinContent? content = null;
        if (!AppSettings.Current.PinIgnoreHtml && PinClipboard.TryGetHtml(owner) is { } html) content = PinContent.FromHtml(html, text, scale);
        if (content is null && text is not null) content = PinContent.FromText(text, scale, detectColor: false);
        if (content is null)
        {
            PinHint.Show(Strings.HintNoTextToPaste);
            return false;
        }
        return PinClipboard.SetImage(owner, content.Pixels, content.Width, content.Height, AlphaImage.HasTransparency(content.Pixels));
    }

    /// <summary>Leaves only plain text on the clipboard: the text copied along with the formatting, or the formatted text's own.</summary>
    public static bool ToPlainText(HWND owner)
    {
        string? text = ClipboardText.TryGet(owner);
        if (text is null && PinClipboard.TryGetHtml(owner) is { } html) text = HtmlSubset.Parse(html, AppSettings.Current.TextPinFontSize).Text;
        if (string.IsNullOrEmpty(text))
        {
            PinHint.Show(Strings.HintNoTextToPaste);
            return false;
        }
        return ClipboardText.Set(owner, text);
    }

    private static PointI CursorPosition()
    {
        PInvoke.GetCursorPos(out var pt);
        return new PointI(pt.X, pt.Y);
    }

    private static INPUT Key(VIRTUAL_KEY key, bool up) => new()
    {
        type = INPUT_TYPE.INPUT_KEYBOARD,
        Anonymous =
        {
            ki = new KEYBDINPUT
            {
                wVk = key,
                wScan = (ushort)PInvoke.MapVirtualKey((uint)key, MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_VSC),
                dwFlags = up ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0,
            },
        },
    };
}
