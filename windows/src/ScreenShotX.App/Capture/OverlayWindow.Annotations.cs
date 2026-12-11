using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;

namespace ScreenShotX.App.Capture;

// The annotation side of the capture window: drawing annotations and the toolbar, and the
// little edit box used for typing text.
internal sealed unsafe partial class OverlayWindow
{
    internal const int EditInsetX = 4, EditInsetY = 1;
    /// <summary>Sent by the edit box to its capture window when Esc is pressed in it.</summary>
    private const uint EndTextInputMessage = PInvoke.WM_APP + 20;

    // The edit control's own window procedure, which ours wraps. The same for every edit box.
    private static nint _editProc;
    // The edit box that asks for a preset's name, if one is open: there Enter confirms.
    private static HWND _nameEdit;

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
        var needed = editor.NeededSources();
        _annotations.KeepSources(needed);
        var visible = selection.Intersect(Bounds);
        if (!visible.IsEmpty)
        {
            foreach (var key in needed)
                if (!_annotations.HasSource(key, visible))
                {
                    var (pixels, area) = editor.Source(key, frame, selection);
                    if (!area.IsEmpty) _annotations.SetSource(key, pixels, area, visible);
                }
        }
        _annotations.Draw(editor.Visible, selection);
        if (editor.Selected is { } picked) DrawPickedUp(picked);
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
    /// <param name="initial">Text to start with: an existing annotation being typed again.</param>
    public void StartTextInput(PointI p, int fontPx, uint rgb, RectI limit, string? initial = null, string? fontName = null, bool bold = false, bool italic = false)
    {
        EndTextInput();
        _editFontPx = fontPx;
        _editColor = rgb;

        int x = p.X - Bounds.Left, y = p.Y - Bounds.Top;
        int width = Math.Max(fontPx * 4, Math.Min(fontPx * 16, limit.Right - p.X));
        int height = Math.Max(fontPx * 2, Math.Min(fontPx * 5, limit.Bottom - p.Y));

        const uint esMultiline = 0x0004, esAutoVScroll = 0x0040, esAutoHScroll = 0x0080, esWantReturn = 0x1000;
        _edit = PInvoke.CreateWindowEx(0, "EDIT", (initial ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"),
            WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_BORDER |
            (WINDOW_STYLE)(esMultiline | esAutoVScroll | esAutoHScroll | esWantReturn),
            x, y, width, height, Handle, default, Instance, null);
        if (_edit.IsNull) return;

        // The box shows the text in the font it will have (spec 02 §2.3).
        _editFont = PInvoke.CreateFont(-fontPx, 0, 0, 0, bold ? 700 : 400, italic ? 1u : 0u, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, string.IsNullOrWhiteSpace(fontName) ? AnnotationRenderer.TextFont : fontName);
        // A multi-line edit box does nothing useful with Esc, so we listen in on its messages.
        delegate* unmanaged[Stdcall]<HWND, uint, WPARAM, LPARAM, LRESULT> hook = &EditHook;
        _editProc = PInvoke.SetWindowLongPtr(_edit, WINDOW_LONG_PTR_INDEX.GWLP_WNDPROC, (nint)hook);
        PInvoke.SendMessage(_edit, PInvoke.WM_SETFONT, (WPARAM)(nuint)_editFont.Value, (LPARAM)1);
        // The caret goes after what is there already.
        const uint emSetSel = 0x00B1;
        if (!string.IsNullOrEmpty(initial)) PInvoke.SendMessage(_edit, emSetSel, (WPARAM)(nuint)(initial.Length * 2), (LPARAM)(initial.Length * 2));
        PInvoke.SetFocus(_edit);
    }

    /// <summary>What is in the edit box right now; null while there is none.</summary>
    public string? TypedText
    {
        get
        {
            if (_edit.IsNull) return null;
            int length = PInvoke.GetWindowTextLength(_edit);
            var buffer = new char[length + 1];
            fixed (char* p = buffer) return new string(p, 0, PInvoke.GetWindowText(_edit, p, length + 1));
        }
    }

    /// <summary>True while the edit box asks for the name of a region preset instead of an annotation's text.</summary>
    public bool IsNameInput { get; private set; }

    /// <summary>Opens a one-line box at p for naming a region preset. Enter confirms, Esc gives up.</summary>
    public void StartNameInput(PointI p, string initial)
    {
        EndTextInput();
        float scale = Monitor.Scale;
        _editFontPx = OverlayStyle.Px(13f, scale);
        _editColor = 0x000000;
        int width = OverlayStyle.Px(220f, scale), height = _editFontPx + OverlayStyle.Px(10f, scale);
        int x = Math.Clamp(p.X - Bounds.Left, 0, Math.Max(0, Bounds.Width - width)), y = Math.Clamp(p.Y - Bounds.Top, 0, Math.Max(0, Bounds.Height - height));

        const uint esAutoHScroll = 0x0080;
        _edit = PInvoke.CreateWindowEx(0, "EDIT", initial,
            WINDOW_STYLE.WS_CHILD | WINDOW_STYLE.WS_VISIBLE | WINDOW_STYLE.WS_BORDER | (WINDOW_STYLE)esAutoHScroll,
            x, y, width, height, Handle, default, Instance, null);
        if (_edit.IsNull) return;
        IsNameInput = true;
        _nameEdit = _edit;

        _editFont = PInvoke.CreateFont(-_editFontPx, 0, 0, 0, 400, 0, 0, 0,
            FONT_CHARSET.DEFAULT_CHARSET, FONT_OUTPUT_PRECISION.OUT_DEFAULT_PRECIS, FONT_CLIP_PRECISION.CLIP_DEFAULT_PRECIS,
            FONT_QUALITY.CLEARTYPE_QUALITY, 0, AnnotationRenderer.TextFont);
        delegate* unmanaged[Stdcall]<HWND, uint, WPARAM, LPARAM, LRESULT> hook = &EditHook;
        _editProc = PInvoke.SetWindowLongPtr(_edit, WINDOW_LONG_PTR_INDEX.GWLP_WNDPROC, (nint)hook);
        PInvoke.SendMessage(_edit, PInvoke.WM_SETFONT, (WPARAM)(nuint)_editFont.Value, (LPARAM)1);
        // Everything selected, so typing replaces the suggestion.
        const uint emSetSel = 0x00B1;
        PInvoke.SendMessage(_edit, emSetSel, 0, (LPARAM)(-1));
        PInvoke.SetFocus(_edit);
    }

    /// <summary>Esc while typing only ends the typing (spec 02 §2.4); everything else is the edit box's business.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT EditHook(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        const nuint escape = 0x1B, enter = 0x0D;
        if (msg is PInvoke.WM_KEYDOWN or PInvoke.WM_CHAR && wParam.Value == escape)
        {
            if (msg == PInvoke.WM_KEYDOWN) PInvoke.PostMessage(PInvoke.GetParent(hwnd), EndTextInputMessage, 1, default);
            return default;
        }
        // Ctrl+A selects everything; older systems leave that out of multi-line boxes. Copy, cut,
        // paste and undo are the edit box's own (spec 02 §2.4).
        if (msg == PInvoke.WM_CHAR && wParam.Value == 0x01)
        {
            const uint emSetSel = 0x00B1;
            PInvoke.SendMessage(hwnd, emSetSel, 0, (LPARAM)(-1));
            return default;
        }
        // In the one-line box for a preset's name, Enter confirms.
        if (hwnd == _nameEdit && msg is PInvoke.WM_KEYDOWN or PInvoke.WM_CHAR && wParam.Value == enter)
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
        IsNameInput = false;
        _nameEdit = default;

        int length = PInvoke.GetWindowTextLength(edit);
        string text = "";
        if (length > 0)
        {
            var buffer = new char[length + 1];
            fixed (char* p = buffer)
            {
                int read = PInvoke.GetWindowText(edit, p, length + 1);
                text = new string(p, 0, read);
            }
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
