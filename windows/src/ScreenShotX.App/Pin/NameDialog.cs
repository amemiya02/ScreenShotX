namespace ScreenShotX.App.Pin;

/// <summary>
/// Asks for one line of text: the name of a new pin group, or a group's new name (spec 03
/// §3.5). A small modal <see cref="FormWindow"/> with an edit box, shown until it is answered.
/// </summary>
internal sealed unsafe class NameDialog : FormWindow
{
    private const string ClassName = "ScreenShotX.NameDialog";
    private const uint EmSetSel = 0x00B1, EmLimitText = 0x00C5;
    private const int MaxLength = 60;

    private readonly HWND _edit;
    private bool _done;
    private string? _answer;

    /// <summary>Called when the dialog is on screen, with the dialog and its edit box. The self-test types and confirms through it.</summary>
    public static Action<HWND, HWND>? Shown { get; set; }

    /// <summary>Returns what was typed, trimmed, or null when the dialog was cancelled or left empty.</summary>
    public static string? Ask(string title, string label, string initial = "") =>
        new NameDialog(title, label, initial).Run();

    private NameDialog(string title, string label, string initial)
    {
        CreateForm(ClassName, title, 320, 118, topMost: true);
        Label(label, 14, 12, 292, 20);
        _edit = Edit(14, 36, 292, 100);
        SetText(_edit, initial);
        Button(Strings.SettingsOk, 134, 76, 82, IdOk, isDefault: true);
        Button(Strings.SettingsCancel, 224, 76, 82, IdCancel);
        PInvoke.SendMessage(_edit, EmLimitText, (WPARAM)MaxLength, default);
        PInvoke.SendMessage(_edit, EmSetSel, default, (LPARAM)(-1));
    }

    private string? Run()
    {
        HWND dialog = Handle;
        ShowForm();
        PInvoke.SetFocus(_edit);
        Shown?.Invoke(dialog, _edit);

        // A message loop of its own, so the caller gets the answer back as a return value.
        int ret = 0;
        while (!_done && (ret = PInvoke.GetMessage(out var msg, default, 0, 0).Value) > 0)
        {
            if (PInvoke.IsDialogMessage(dialog, &msg)) continue;
            PInvoke.TranslateMessage(in msg);
            PInvoke.DispatchMessage(in msg);
        }
        // Only re-post WM_QUIT when GetMessage returned 0 (not -1 on error).
        if (!_done && ret == 0) PInvoke.PostQuitMessage(0);
        Destroy();
        return _answer;
    }

    protected override void OnCommand(int id, int code)
    {
        if (id != IdOk) return;
        string typed = TextOf(_edit).Trim();
        _answer = typed.Length > 0 ? typed : null;
        _done = true;
    }

    protected override void OnCancel() => _done = true;
}
