using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ScreenShotX.App.Pin;
using Windows.Win32.UI.Controls.Dialogs;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

// Text and QR code recognition and printing (spec 01 §1.10, 04 §4.7), the toolbar's labels and slider, the
// wheel, the size and shape of the selection, and the Windows key (spec 01 §1.13, 02 §2.7).
internal sealed unsafe partial class CaptureSession
{
    /// <summary>Posted to the first capture window when a text recognition is over.</summary>
    public const uint OcrResultMessage = PInvoke.WM_APP + 22;

    private const nuint TooltipTimer = 8;
    private const uint TooltipDelayMilliseconds = 500;

    private static readonly object OcrGate = new();
    private static OcrResult? _ocrResult;

    // What the pointer rests on in the toolbar: a button (0 and up), an option cell (-2 and down), or nothing (-1).
    private int _hover = -1;
    private bool _tooltip;
    private bool _opacityDrag;
    private int _colorFormat;
    // The elements under the pointer from the window down, and whether the wheel chose one of them.
    private List<RectI> _elementChain = [];
    private bool _elementStepped;
    // What the box that takes one line of text is asking for.
    private bool _sizeInput;

    /// <summary>The outcome of the last text recognition, for the self-test.</summary>
    public OcrResult? LastOcr { get; private set; }

    /// <summary>True while a text recognition is on its way.</summary>
    public bool OcrPending { get; private set; }

    private void ResetTools()
    {
        _hover = -1;
        _tooltip = false;
        _opacityDrag = false;
        _colorFormat = 0;
        _elementChain = [];
        _elementStepped = false;
        _sizeInput = false;
        WinKeyHook.Remove();
    }

    // ---- Text recognition ----

    /// <summary>Recognizes the text in the selection, copies it, and ends the capture (spec 01 §1.10).</summary>
    public void RecognizeSelection()
    {
        if (!TakeSelection(out var pixels, out var sel)) return;
        Recognize(pixels, sel.Width, sel.Height);
    }

    /// <summary>
    /// Starts recognizing on a worker thread. The answer comes back as a message; meanwhile
    /// nothing is held up, and the clipboard is only touched when text was found.
    /// </summary>
    public void Recognize(byte[] pixels, int width, int height)
    {
        if (_windows.Count == 0) return;
        OcrPending = true;
        PinHint.Show(Strings.OcrWorking);
        var notify = _windows[0].Handle;
        TextRecognizer.RecognizeInBackground(pixels, width, height, result =>
        {
            lock (OcrGate) _ocrResult = result;
            PInvoke.PostMessage(notify, OcrResultMessage, default, default);
        });
    }

    public void OnOcrResult()
    {
        OcrResult? taken;
        lock (OcrGate)
        {
            taken = _ocrResult;
            _ocrResult = null;
        }
        if (taken is not { } result) return;
        OcrPending = false;
        LastOcr = result;
        switch (result.Outcome)
        {
            case OcrOutcome.Text:
                bool ok = ClipboardText.Set(_windows[0].Handle, result.Text);
                PinHint.Show(ok ? string.Format(result.CodesOnly ? Strings.OcrCodeCopied : Strings.OcrCopied, result.Text.Length) : Strings.OcrFailed);
                Log.Info(ok ? $"Capture succeeded: recognized text copied ({result.Text.Length} characters)" : "Recognized text could not be copied: the clipboard is in use by another program");
                break;
            case OcrOutcome.Nothing:
                PinHint.Show(Strings.OcrNothing);
                Log.Info("Text recognition: no text found, the clipboard is left alone");
                break;
            case OcrOutcome.NoLanguage:
                PinHint.Show(Strings.OcrNoLanguage);
                break;
            default:
                PinHint.Show(Strings.OcrFailed);
                break;
        }
    }

    // ---- Printing ----

    /// <summary>Asks for a printer and prints the selection. Cancelling the dialog returns to the capture, like the save dialog.</summary>
    public void PrintSelection()
    {
        if (Frame is null || Model?.Selection is not { } sel) return;
        var owner = WindowAt(new PointI(sel.Left, sel.Top));
        float scale = MonitorAt(new PointI(sel.Left, sel.Top)).Scale;
        HDC printer;
        _inDialog = true;
        try
        {
            printer = Printing.AskPrinter(owner.Handle);
        }
        finally
        {
            _inDialog = false;
        }
        if (printer.IsNull)
        {
            if (IsActive) PInvoke.SetForegroundWindow(owner.Handle);
            return;
        }
        if (!TakeSelection(out var pixels, out sel))
        {
            PInvoke.DeleteDC(printer);
            return;
        }
        Printing.PrintInBackground(printer, pixels, sel.Width, sel.Height, scale);
    }

    // ---- Toolbar: what the pointer rests on ----

    /// <summary>The toolbar button under the pointer, or -1.</summary>
    public int HoverButton => _hover >= 0 ? _hover : -1;

    /// <summary>The option cell under the pointer, or -1.</summary>
    public int HoverOption => _hover <= -2 ? -2 - _hover : -1;

    /// <summary>The name of what the pointer has rested on for a moment, with its shortcut; null while there is no label to show.</summary>
    public string? TooltipText
    {
        get
        {
            if (!_tooltip || Editor is not { } editor) return null;
            if (HoverButton is >= 0 and var b && b < AnnotationEditor.Buttons.Length) return Strings.ToolbarTip(AnnotationEditor.Buttons[b]);
            if (HoverOption is >= 0 and var o && o < editor.Options.Count)
                return editor.Options[o] switch
                {
                    ToolOption.SizeDown or ToolOption.SizeValue or ToolOption.SizeUp => string.Format(editor.SizeKind switch
                    {
                        SizeKind.FontSize => Strings.TipFontSize,
                        SizeKind.Strength => Strings.TipStrength,
                        _ => Strings.TipLineWidth,
                    }, $"{editor.StrokeDip:0}"),
                    ToolOption.Opacity => string.Format(Strings.TipOpacity, $"{editor.Style.Opacity * 100:0}"),
                    ToolOption.Mode => editor.ToolIsStroke ? Strings.TipModeBrush : Strings.TipModeBox,
                    var option => Strings.OptionTip(option),
                };
            return null;
        }
    }

    private void UpdateToolbarHover(PointI p)
    {
        int hover = -1;
        if (ToolbarLayout is { } layout && layout.Bar.Contains(p))
        {
            int button = layout.ButtonAt(p), option = layout.OptionAt(p);
            hover = button >= 0 ? button : option >= 0 ? -2 - option : -1;
        }
        if (hover == _hover) return;
        _hover = hover;
        _tooltip = false;
        if (_windows.Count > 0)
        {
            if (hover == -1) PInvoke.KillTimer(_windows[0].Handle, TooltipTimer);
            else PInvoke.SetTimer(_windows[0].Handle, TooltipTimer, TooltipDelayMilliseconds, null);
        }
        InvalidateAll();
    }

    /// <summary>The pointer has rested on a button: its label appears (spec 02 §2.7).</summary>
    public void ShowTooltipNow()
    {
        if (_hover == -1) return;
        _tooltip = true;
        InvalidateAll();
    }

    private void SetOpacityAt(PointI p)
    {
        if (Editor is not { } editor || ToolbarLayout is not { } layout) return;
        int index = -1;
        for (int i = 0; i < editor.Options.Count; i++)
            if (editor.Options[i] == ToolOption.Opacity) index = i;
        if (index < 0 || index >= layout.Options.Length) return;
        var cell = layout.Options[index];
        var (left, right) = OpacityTrack(cell);
        editor.SetOpacity(Math.Clamp((p.X - left) / (float)Math.Max(1, right - left), 0f, 1f));
        InvalidateAll();
    }

    /// <summary>Where the slider's track runs inside its cell, in screen coordinates.</summary>
    public static (int Left, int Right) OpacityTrack(RectI cell) => (cell.Left + cell.Height / 3, cell.Right - cell.Height / 3);

    /// <summary>The font dialog of the system, for the text tool (spec 02 §2.3).</summary>
    private void PickFont(OverlayWindow window)
    {
        if (Editor is not { } editor) return;
        if (Dialogs.Silent)
        {
            Dialogs.Shown.Add("font dialog");
            return;
        }
        var style = editor.Style;
        var font = new LOGFONTW { lfHeight = -(int)style.FontSize, lfWeight = style.Bold ? 700 : 400, lfItalic = (byte)(style.Italic ? 1 : 0), lfCharSet = FONT_CHARSET.DEFAULT_CHARSET };
        var face = (style.FontName ?? AnnotationRenderer.TextFont).AsSpan();
        face[..Math.Min(face.Length, 31)].CopyTo(font.lfFaceName.AsSpan());
        var dialog = new CHOOSEFONTW
        {
            lStructSize = (uint)sizeof(CHOOSEFONTW),
            hwndOwner = window.Handle,
            lpLogFont = &font,
            // The size and the colour have their own controls on the toolbar.
            Flags = CHOOSEFONT_FLAGS.CF_SCREENFONTS | CHOOSEFONT_FLAGS.CF_INITTOLOGFONTSTRUCT | CHOOSEFONT_FLAGS.CF_NOVERTFONTS | CHOOSEFONT_FLAGS.CF_NOSCRIPTSEL,
        };
        bool ok;
        _inDialog = true;
        try
        {
            ok = PInvoke.ChooseFont(&dialog);
        }
        finally
        {
            _inDialog = false;
        }
        if (!IsActive || !ReferenceEquals(Editor, editor)) return;
        if (ok) editor.SetFont(font.lfFaceName.ToString(), font.lfWeight >= 600, font.lfItalic != 0);
        PInvoke.SetForegroundWindow(window.Handle);
    }

    // ---- Wheel ----

    /// <summary>
    /// The wheel (spec 01 §1.5, 02 §2.2, §2.3): with Shift it resizes the annotation picked up;
    /// with a tool it changes the size; before a region is chosen it goes from the element under
    /// the pointer to its parent (up) and back to the child (down).
    /// </summary>
    public void OnWheel(double notches)
    {
        int steps = (int)Math.Round(notches);
        if (steps == 0 || Model is not { } model) return;
        if (Editor is { } editor && Down(VIRTUAL_KEY.VK_SHIFT) && editor.SelectedId is not null)
        {
            if (editor.ScaleSelected(steps)) InvalidateAll();
            return;
        }
        if (Editor is { Tool: not null } annotating)
        {
            if (!AppSettings.Current.WheelChangesStrokeWidth) return;
            annotating.StepSize(steps);
            InvalidateAll();
            return;
        }
        if (model.HasSelection || model.Drag != DragKind.None || FixedRegion) return;
        StepElement(steps);
    }

    /// <summary>Goes to the parent (positive) or the child (negative) of the element offered. Returns false when there is nowhere to go.</summary>
    public bool StepElement(int notches)
    {
        if (Model is not { HasSelection: false } model) return false;
        // The wheel asks for elements even when only windows are being offered.
        if (!_elementMode)
        {
            _elementMode = true;
            _elementRect = null;
            _elementAsked = null;
            UpdateHover();
            ShowMessage(Strings.NoticeElements);
            return true;
        }
        var monitor = MonitorAt(Cursor).Bounds;
        var chain = ElementSteps.Chain(_finder?.WindowAt(Cursor, monitor), _elementChain, Cursor, monitor.Intersect(model.Bounds));
        if (ElementSteps.Step(chain, model.Shown, notches) is not { } next || next == model.Shown) return false;
        _elementRect = next;
        _elementStepped = true;
        UpdateHover(ask: false);
        InvalidateAll();
        return true;
    }

    // ---- Alt + C ----

    /// <summary>
    /// Another key went down while Alt was held. Alt+C gives the selected tool the colour under
    /// the pointer (spec 02 §2.3). Returns true when the key was used.
    /// </summary>
    public bool OnAltCombination(int scanCode)
    {
        _altTap = false;
        if (scanCode != ScanC || Editor is not { Tool: { } tool } editor || !AnnotationGeometry.UsesColor(tool)) return false;
        editor.SetColor(ColorAt(Cursor));
        InvalidateAll();
        return true;
    }

    // ---- Size and shape of the selection ----

    /// <summary>The proportions the selection keeps, as the menu offers them (spec 01 §1.4).</summary>
    public static readonly (string Name, double Ratio)[] Ratios = [("1 : 1", 1), ("4 : 3", 4 / 3.0), ("3 : 2", 1.5), ("16 : 9", 16 / 9.0), ("3 : 4", 0.75), ("9 : 16", 9 / 16.0)];

    /// <summary>Keeps the selection to given proportions from now on, or frees it. A selection that exists is reshaped at once, from its top-left corner.</summary>
    public void SetRatio(double? ratio)
    {
        if (Model is not { } model || FixedRegion) return;
        model.Ratio = ratio;
        if (ratio is { } q && model.Selection is { } s)
        {
            int width = s.Width, height = Math.Max(1, (int)Math.Round(width / q));
            if (s.Top + height > model.Bounds.Bottom)
            {
                height = Math.Max(1, model.Bounds.Bottom - s.Top);
                width = Math.Max(1, (int)Math.Round(height * q));
            }
            if (s.Left + width > model.Bounds.Right)
            {
                width = Math.Max(1, model.Bounds.Right - s.Left);
                height = Math.Max(1, Math.Min(model.Bounds.Bottom - s.Top, (int)Math.Round(width / q)));
            }
            model.Select(new RectI(s.Left, s.Top, width, height));
        }
        InvalidateAll();
    }

    /// <summary>A size was typed: "W × H" (spec 01 §1.4). Anything else is turned down with a notice.</summary>
    public bool ApplyTypedSize(string text)
    {
        if (!RegionSize.TryParse(text, out int width, out int height))
        {
            ShowMessage(Strings.NoticeBadSize);
            return false;
        }
        ApplyPreset(new RegionPreset("", width, height));
        return true;
    }

    // ---- Leaving ----

    /// <summary>
    /// Esc: with <c>confirmOnEscape</c> on, a capture that has annotations is only left by a
    /// second Esc soon after the first (spec 05 §5.1). Returns true when it is time to leave.
    /// </summary>
    private bool EscapeLeaves()
    {
        if (_whiteboard) return ConfirmEscape(Strings.NoticeWhiteboardEscape);
        if (AppSettings.Current.ConfirmOnEscape && Editor is { HasContent: true }) return ConfirmEscape(Strings.NoticeConfirmEscape);
        return true;
    }

    /// <summary>How many times Shift has switched the colour format; the magnifier lays its text out again when it changes.</summary>
    public int ColorFormatStep => _colorFormat;

    /// <summary>The formats Shift goes through, and the one shown now (spec 01 §1.6).</summary>
    private string ColorFormatNow
    {
        get
        {
            var formats = ColorFormats.Usable(AppSettings.Current.ColorFormats);
            return formats[_colorFormat % formats.Count];
        }
    }
}

/// <summary>
/// Keeps a press of the Windows key on its own from opening the Start menu while a capture is
/// open (setting <c>blockWinKey</c>). Combinations with the key go on working: the hook lets
/// every key through and only slips a key without meaning in after the Windows key goes down,
/// which is what makes the system see a combination instead of a lone press.
/// </summary>
internal static unsafe class WinKeyHook
{
    // A key code that no keyboard has and no program reacts to.
    private const ushort MaskKey = 0xE8;

    private static HHOOK _hook;
    private static readonly WinKeyGuard Guard = new();

    public static bool Installed => !_hook.IsNull;

    /// <summary>How many times the mask key was sent, for the self-test.</summary>
    public static int Masked { get; private set; }
    private static int _reported;

    public static void Install()
    {
        if (Installed) return;
        Guard.Reset();
        _hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &Callback, PInvoke.GetModuleHandle((PCWSTR)null), 0);
        if (_hook.IsNull) Log.Warn("The Windows key could not be watched");
    }

    public static void Remove()
    {
        if (!Installed) return;
        PInvoke.UnhookWindowsHookEx(_hook);
        _hook = default;
        Guard.Reset();
        if (Masked > _reported) Log.Info($"Windows key held back {Masked - _reported} times");
        _reported = Masked;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT Callback(int code, WPARAM wParam, LPARAM lParam)
    {
        if (code >= 0)
        {
            var key = (KBDLLHOOKSTRUCT*)lParam.Value;
            bool windowsKey = key->vkCode is (uint)VIRTUAL_KEY.VK_LWIN or (uint)VIRTUAL_KEY.VK_RWIN;
            bool down = wParam.Value is PInvoke.WM_KEYDOWN or PInvoke.WM_SYSKEYDOWN;
            // The mask key itself comes through here too; it is not a Windows key, so nothing loops.
            // It must arrive after the Windows key has gone down for the system: sent from inside
            // this call it does not keep the Start menu shut (tried on Windows 11), so it is sent
            // a moment later from another thread, long before a finger can leave the key.
            if (Guard.OnKey(windowsKey, down))
            {
                Masked++;
                ThreadPool.UnsafeQueueUserWorkItem(static _ => SendMask(), null);
            }
        }
        return PInvoke.CallNextHookEx(default, code, wParam, lParam);
    }

    private static void SendMask()
    {
        var inputs = stackalloc INPUT[2];
        inputs[0] = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        inputs[0].Anonymous.ki.wVk = (VIRTUAL_KEY)MaskKey;
        inputs[1] = inputs[0];
        inputs[1].Anonymous.ki.dwFlags = KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP;
        PInvoke.SendInput(2, inputs, sizeof(INPUT));
    }
}
