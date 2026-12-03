using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;

namespace ScreenShotX.App.Capture;

// The annotation side of the capture window: drawing annotations and the toolbar, and the
// little edit box used for typing text.
internal sealed unsafe partial class OverlayWindow
{
    private const string IconFont = "Segoe MDL2 Assets";
    private const int EditInsetX = 4, EditInsetY = 1;
    /// <summary>Sent by the edit box to its capture window when Esc is pressed in it.</summary>
    private const uint EndTextInputMessage = PInvoke.WM_APP + 20;

    // The edit control's own window procedure, which ours wraps. The same for every edit box.
    private static nint _editProc;

    private AnnotationRenderer? _annotations;
    private HWND _edit;
    private HFONT _editFont;
    private int _editFontPx;
    private uint _editColor;

    public bool HasTextInput => !_edit.IsNull;

    // ---- Drawing ----

    private void DrawAnnotations(Frame frame, RectI selection)
    {
        var editor = _session.Editor;
        if (editor is null || (!editor.HasContent && editor.Draft is null)) return;

        _annotations ??= new AnnotationRenderer((ID2D1RenderTarget*)_target) { Origin = new PointI(Bounds.Left, Bounds.Top) };
        foreach (var kind in AnnotationEditor.SourceKinds)
            if (editor.Needs(kind) && !_annotations.HasSource(kind))
                _annotations.SetSource(kind, editor.Source(kind, frame, _session.PrimaryScale), frame.Bounds, Bounds);
        _annotations.Draw(editor.Visible, selection);
    }

    private void DrawToolbar(RectI selection)
    {
        var editor = _session.Editor;
        if (editor is null || _session.ToolbarLayout is not { } layout) return;
        if (layout.Bar.Intersect(Bounds).IsEmpty) return;

        var rt = _target;
        var brush = (ID2D1Brush*)_brush;
        float scale = _session.MonitorAt(new PointI(layout.Bar.Left, layout.Bar.Top)).Scale;
        float line = OverlayStyle.Px(1.5f, scale);

        _brush->SetColor(Graphics.Color(0x202020, 0.95f));
        rt->FillRectangle(Local(layout.Bar), brush);

        for (int i = 0; i < layout.Buttons.Length; i++)
        {
            var button = AnnotationEditor.Buttons[i];
            var r = layout.Buttons[i];
            var box = Local(r);

            if (AnnotationEditor.ToolOf(button) is { } tool && tool == editor.Tool)
            {
                _brush->SetColor(Graphics.Color(OverlayStyle.AccentRgb));
                rt->FillRectangle(box, brush);
            }

            bool enabled = button switch
            {
                ToolbarButton.Undo => editor.Document.CanUndo,
                ToolbarButton.Redo => editor.Document.CanRedo,
                _ => true,
            };
            _brush->SetColor(Graphics.Color(0xFFFFFF, enabled ? 1f : 0.35f));
            DrawIcon(button, box, line, r.Width * 0.28f);
        }

        // Second row: colour swatches, then the current stroke width.
        for (int i = 0; i < layout.Swatches.Length; i++)
        {
            var box = Local(layout.Swatches[i]);
            float inset = layout.Swatches[i].Width * 0.2f;
            bool current = AnnotationEditor.Palette[i] == editor.Color;
            _brush->SetColor(Graphics.Color(0xFFFFFF, current ? 1f : 0.35f));
            rt->FillRectangle(Graphics.Rect(box.left + inset - line, box.top + inset - line, box.right - inset + line, box.bottom - inset + line), brush);
            _brush->SetColor(Graphics.Color(AnnotationEditor.Palette[i]));
            rt->FillRectangle(Graphics.Rect(box.left + inset, box.top + inset, box.right - inset, box.bottom - inset), brush);
        }
        if (layout.Swatches.Length > 0)
        {
            var last = Local(layout.Swatches[^1]);
            var text = Layout($"{editor.StrokeDip:0} px", OverlayStyle.UiFont, OverlayStyle.LabelFontDip * scale, out _, out float th);
            _brush->SetColor(Graphics.Color(0xFFFFFF));
            rt->DrawTextLayout(new D2D_POINT_2F { x = last.right + OverlayStyle.Px(8, scale), y = last.top + (last.bottom - last.top - th) / 2 }, text, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            text->Release();
        }
    }

    /// <summary>Tool icons are drawn from simple shapes; action icons come from the system icon font.</summary>
    private void DrawIcon(ToolbarButton button, D2D_RECT_F box, float line, float inset)
    {
        var rt = _target;
        var brush = (ID2D1Brush*)_brush;
        float l = box.left + inset, t = box.top + inset, r = box.right - inset, b = box.bottom - inset;
        float cx = (l + r) / 2, cy = (t + b) / 2;

        string? glyph = button switch
        {
            ToolbarButton.Text => "",
            ToolbarButton.Undo => "",
            ToolbarButton.Redo => "",
            ToolbarButton.Cancel => "",
            ToolbarButton.Pin => "",
            ToolbarButton.Save => "",
            ToolbarButton.Copy => "",
            _ => null,
        };
        if (glyph is not null)
        {
            var layout = Layout(glyph, IconFont, (box.bottom - box.top) * 0.5f, out float w, out float h);
            rt->DrawTextLayout(new D2D_POINT_2F { x = cx - w / 2, y = cy - h / 2 }, layout, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE);
            layout->Release();
            return;
        }

        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_PER_PRIMITIVE);
        switch (button)
        {
            case ToolbarButton.Rectangle:
                rt->DrawRectangle(Graphics.Rect(l, t + inset * 0.3f, r, b - inset * 0.3f), brush, line, null);
                break;
            case ToolbarButton.Ellipse:
                rt->DrawEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = (r - l) / 2, radiusY = (b - t) / 2 * 0.8f }, brush, line, null);
                break;
            case ToolbarButton.Line:
                rt->DrawLine(new D2D_POINT_2F { x = l, y = b }, new D2D_POINT_2F { x = r, y = t }, brush, line, null);
                break;
            case ToolbarButton.Arrow:
                rt->DrawLine(new D2D_POINT_2F { x = l, y = b }, new D2D_POINT_2F { x = r, y = t }, brush, line, null);
                rt->DrawLine(new D2D_POINT_2F { x = r, y = t }, new D2D_POINT_2F { x = r - (r - l) * 0.5f, y = t }, brush, line, null);
                rt->DrawLine(new D2D_POINT_2F { x = r, y = t }, new D2D_POINT_2F { x = r, y = t + (b - t) * 0.5f }, brush, line, null);
                break;
            case ToolbarButton.Pen:
                float w3 = (r - l) / 3;
                rt->DrawLine(new D2D_POINT_2F { x = l, y = b }, new D2D_POINT_2F { x = l + w3, y = t }, brush, line, null);
                rt->DrawLine(new D2D_POINT_2F { x = l + w3, y = t }, new D2D_POINT_2F { x = l + w3 * 2, y = b }, brush, line, null);
                rt->DrawLine(new D2D_POINT_2F { x = l + w3 * 2, y = b }, new D2D_POINT_2F { x = r, y = t }, brush, line, null);
                break;
            case ToolbarButton.Marker:
                // A short, fat stroke.
                rt->DrawLine(new D2D_POINT_2F { x = l + line, y = b - line }, new D2D_POINT_2F { x = r - line, y = t + line }, brush, line * 3.2f, null);
                break;
            case ToolbarButton.Blur:
                // A solid core with a faint halo.
                rt->FillEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = (r - l) * 0.22f, radiusY = (r - l) * 0.22f }, brush);
                rt->DrawEllipse(new D2D1_ELLIPSE { point = new D2D_POINT_2F { x = cx, y = cy }, radiusX = (r - l) * 0.48f, radiusY = (r - l) * 0.48f }, brush, line * 0.6f, null);
                break;
            case ToolbarButton.Mosaic:
                rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
                float half = MathF.Round((r - l) / 2);
                l = MathF.Round(l); t = MathF.Round(t);
                rt->FillRectangle(Graphics.Rect(l, t, l + half, t + half), brush);
                rt->FillRectangle(Graphics.Rect(l + half, t + half, l + half * 2, t + half * 2), brush);
                rt->DrawRectangle(Graphics.Rect(l + 0.5f, t + 0.5f, l + half * 2 - 0.5f, t + half * 2 - 0.5f), brush, 1f, null);
                break;
        }
        rt->SetAntialiasMode(D2D1_ANTIALIAS_MODE.D2D1_ANTIALIAS_MODE_ALIASED);
    }

    private D2D_RECT_F Local(RectI r) =>
        Graphics.Rect(r.Left - Bounds.Left, r.Top - Bounds.Top, r.Right - Bounds.Left, r.Bottom - Bounds.Top);

    private void ReleaseAnnotationResources()
    {
        _annotations?.Dispose();
        _annotations = null;
    }

    // ---- Text input ----

    /// <summary>
    /// Opens an edit box at p for typing a text annotation. A real system edit control is used
    /// so that input methods (Chinese, Japanese, Korean...) work, with the candidate window in
    /// the right place (spec 02 §2.4).
    /// </summary>
    public void StartTextInput(PointI p, int fontPx, uint rgb, RectI limit)
    {
        EndTextInput();
        _editFontPx = fontPx;
        _editColor = rgb;

        int x = p.X - Bounds.Left, y = p.Y - Bounds.Top;
        int width = Math.Max(fontPx * 4, Math.Min(fontPx * 16, limit.Right - p.X));
        int height = Math.Max(fontPx * 2, Math.Min(fontPx * 5, limit.Bottom - p.Y));

        const uint esMultiline = 0x0004, esAutoVScroll = 0x0040, esAutoHScroll = 0x0080, esWantReturn = 0x1000;
        _edit = PInvoke.CreateWindowEx(0, "EDIT", "",
            WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_BORDER |
            (WINDOW_STYLE)(esMultiline | esAutoVScroll | esAutoHScroll | esWantReturn),
            x, y, width, height, Handle, default, Instance, null);
        if (_edit.IsNull) return;

        _editFont = PInvoke.CreateFont(-fontPx, 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, AnnotationRenderer.TextFont);
        // A multi-line edit box does nothing useful with Esc, so we listen in on its messages.
        delegate* unmanaged[Stdcall]<HWND, uint, WPARAM, LPARAM, LRESULT> hook = &EditHook;
        _editProc = PInvoke.SetWindowLongPtr(_edit, WINDOW_LONG_PTR_INDEX.GWLP_WNDPROC, (nint)hook);
        PInvoke.SendMessage(_edit, PInvoke.WM_SETFONT, (WPARAM)(nuint)_editFont.Value, (LPARAM)1);
        PInvoke.SetFocus(_edit);
    }

    /// <summary>Esc while typing only ends the typing (spec 02 §2.4); everything else is the edit box's business.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT EditHook(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        const nuint escape = 0x1B;
        if (msg is PInvoke.WM_KEYDOWN or PInvoke.WM_CHAR && wParam.Value == escape)
        {
            if (msg == PInvoke.WM_KEYDOWN) PInvoke.PostMessage(PInvoke.GetParent(hwnd), EndTextInputMessage, default, default);
            return default;
        }
        return PInvoke.CallWindowProc((delegate* unmanaged[Stdcall]<HWND, uint, WPARAM, LPARAM, LRESULT>)_editProc, hwnd, msg, wParam, lParam);
    }

    /// <summary>Closes the edit box and returns what was typed and where its text started.</summary>
    public (string Text, PointI TopLeft, int FontPx)? EndTextInput()
    {
        if (_edit.IsNull) return null;
        var edit = _edit;
        _edit = default;

        int length = PInvoke.GetWindowTextLength(edit);
        string text = "";
        if (length > 0)
        {
            char* buffer = stackalloc char[length + 1];
            int read = PInvoke.GetWindowText(edit, buffer, length + 1);
            text = new string(buffer, 0, read);
        }
        PInvoke.GetWindowRect(edit, out var r);

        PInvoke.DestroyWindow(edit);
        if (!_editFont.IsNull) PInvoke.DeleteObject(_editFont);
        _editFont = default;
        PInvoke.SetFocus(Handle);
        // The control draws its text a few pixels in from its corner.
        return (text, new PointI(r.left + EditInsetX, r.top + EditInsetY), _editFontPx);
    }

    /// <summary>Lets the edit box show its text in the annotation colour.</summary>
    private LRESULT OnEditColor(WPARAM wParam)
    {
        var dc = (HDC)(nint)wParam.Value;
        PInvoke.SetTextColor(dc, new COLORREF(((_editColor & 0xFF) << 16) | (_editColor & 0xFF00) | ((_editColor >> 16) & 0xFF)));
        PInvoke.SetBkMode(dc, BACKGROUND_MODE.OPAQUE);
        return (LRESULT)(nint)PInvoke.GetStockObject(GET_STOCK_OBJECT_FLAGS.WHITE_BRUSH).Value;
    }
}
