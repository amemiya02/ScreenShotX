using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using ScreenShotX.App.Pin;
using Windows.Win32.UI.Controls.Dialogs;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace ScreenShotX.App.Capture;

// Text and QR code recognition and printing (spec 01 §1.10, 04 §4.7), the toolbar's labels and slider, the
// wheel, and the size and shape of the selection (spec 01 §1.13, 02 §2.7).
internal sealed unsafe partial class CaptureSession
{
    private const nuint TooltipTimer = 8;
    private const uint TooltipDelayMilliseconds = 500;

    // What the pointer rests on in the toolbar: a button (0 and up), an option cell (-2 and down), or nothing (-1).
    private int _hover = -1;
    private bool _tooltip;
    private int _colorFormat;
    // The elements under the pointer from the window down, and whether the wheel chose one of them.
    private List<RectI> _elementChain = [];
    private bool _elementStepped;
    // What the box that takes one line of text is asking for.
    private bool _sizeInput;

    private void ResetTools()
    {
        _hover = -1;
        _tooltip = false;
        _colorFormat = 0;
        _elementChain = [];
        _elementStepped = false;
        _sizeInput = false;
    }

    // ---- Text recognition ----

    /// <summary>Recognizes the text in the selection, copies it, and ends the capture (spec 01 §1.10).</summary>
    public void RecognizeSelection()
    {
        Deliver((pixels, s) =>
        {
            TextCopier.Start(pixels, s.Width, s.Height);
            return true;
        });
    }

    // ---- Printing ----

    /// <summary>Asks for a printer and prints the selection. Cancelling the dialog returns to the capture, like the save dialog.</summary>
    public void PrintSelection()
    {
        if (Model?.Selection is not { } sel) return;
        var corner = new PointI(sel.Left, sel.Top);
        var printer = Ask(corner, Printing.AskPrinter);
        if (printer.IsNull) return;
        bool printing = Deliver((pixels, s) =>
        {
            Printing.PrintInBackground(printer, pixels, s.Width, s.Height, MonitorAt(new PointI(s.Left, s.Top)).Scale);
            return true;
        });
        if (!printing) PInvoke.DeleteDC(printer);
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
            if (HoverButton is >= 0 and var b && b < AnnotationEditor.Buttons.Length) return ButtonTip(AnnotationEditor.Buttons[b]);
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

    /// <summary>The button that does what Enter does; null when none does.</summary>
    public ToolbarButton? MainButton =>
        IsPinEditing ? ToolbarButton.Pin
        : _scrollPending ? ToolbarButton.Scroll
        : AppSettings.Current.EnterAction switch
        {
            CaptureAction.Copy => ToolbarButton.Copy,
            CaptureAction.Pin => ToolbarButton.Pin,
            CaptureAction.Save => ToolbarButton.Save,
            _ => null,
        };

    private string ButtonTip(ToolbarButton button)
    {
        if (button == ToolbarButton.Pin && IsPinEditing) return Strings.TipIntoPin;
        string tip = Strings.ToolbarTip(button);
        // Enter goes before the button's own shortcut.
        int keys = button == MainButton ? tip.IndexOfAny(['(', '（']) + 1 : 0;
        return keys > 0 ? tip.Insert(keys, "Enter / ") : tip;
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

    /// <summary>The font dialog of the system, for the text tool (spec 02 §2.3).</summary>
    private void PickFont()
    {
        if (Editor is not { } editor) return;
        if (Dialogs.Skipped("font dialog")) return;
        var style = editor.Style;
        var font = new LOGFONTW { lfHeight = -(int)style.FontSize, lfWeight = style.Bold ? 700 : 400, lfItalic = (byte)(style.Italic ? 1 : 0), lfCharSet = FONT_CHARSET.DEFAULT_CHARSET };
        var face = (style.FontName ?? AnnotationRenderer.TextFont).AsSpan();
        face[..Math.Min(face.Length, 31)].CopyTo(font.lfFaceName.AsSpan());
        var chosen = Ask<LOGFONTW?>(Cursor, owner =>
        {
            var picked = font;
            var dialog = new CHOOSEFONTW
            {
                lStructSize = (uint)sizeof(CHOOSEFONTW),
                hwndOwner = owner,
                lpLogFont = &picked,
                // The size and the colour have their own controls on the toolbar.
                Flags = CHOOSEFONT_FLAGS.CF_SCREENFONTS | CHOOSEFONT_FLAGS.CF_INITTOLOGFONTSTRUCT | CHOOSEFONT_FLAGS.CF_NOVERTFONTS | CHOOSEFONT_FLAGS.CF_NOSCRIPTSEL,
            };
            return PInvoke.ChooseFont(&dialog) ? picked : null;
        });
        if (chosen is not { } f) return;
        string name = f.lfFaceName.ToString();
        editor.SetFont(name == AnnotationRenderer.TextFont ? null : name, f.lfWeight >= 600, f.lfItalic != 0);
    }

    // ---- Wheel ----

    /// <summary>
    /// The wheel (spec 01 §1.5, 02 §2.2, §2.3): with Shift it resizes the annotation picked up;
    /// with a tool it changes the size; before a region is chosen it goes from the element under
    /// the pointer to its parent (up) and back to the child (down).
    /// </summary>
    public void OnWheel(double notches)
    {
        int steps = _wheel.Add(notches);
        if (steps == 0 || Model is not { } model) return;
        if (Editor is { SelectedId: not null } picked && Down(VIRTUAL_KEY.VK_SHIFT)) picked.ScaleSelected(steps);
        else if (Editor is { Tool: not null } annotating) annotating.StepSize(steps);
        else
        {
            if (!model.HasSelection && model.Drag == DragKind.None && !FixedRegion) StepElement(steps);
            return;
        }
        InvalidateAll();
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
        if (IsWhiteboard) return ConfirmEscape(Strings.NoticeWhiteboardEscape);
        bool drawn = Editor is { HasContent: true } or { InPolyline: true } || _views.Values.Any(v => v.Editor.HasContent);
        if (AppSettings.Current.ConfirmOnEscape && drawn) return ConfirmEscape(Strings.NoticeConfirmEscape);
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
