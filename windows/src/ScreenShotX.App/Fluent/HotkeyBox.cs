using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ScreenShotX.App.Fluent;

/// <summary>
/// A shortcut field: the keys shown as key caps, and a button that asks for a new combination in a
/// dialog. Any key the settings file can name works, with Ctrl, Alt, Shift and the Windows key.
/// The value is the file's notation ("Mod+Alt+F1"), or empty for "not set".
/// </summary>
internal sealed class HotkeyBox
{
    private static Dictionary<int, string>? _names;

    private readonly string _title;
    private readonly StackPanel _keys = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _edit;
    private string _value = "";
    private bool _asking;

    /// <summary>Called with true while the dialog is open, so that the app's own hotkeys do not fire instead.</summary>
    public static Action<bool>? Suspend { get; set; }

    /// <summary>Raised when the user has chosen another shortcut, or none.</summary>
    public event Action? Changed;

    public FrameworkElement Root { get; }

    /// <param name="title">What the shortcut is for: the dialog's title and part of the edit button's name.</param>
    public HotkeyBox(string title)
    {
        _title = title;
        _edit = new Button
        {
            Content = FluentWindow.Glyph("", 14),
            Padding = new Thickness(9, 7, 9, 7),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _edit.Click += async (_, _) =>
        {
            try { await AskAsync(); }
            catch (Exception ex) { Log.Error("Hotkey dialog failed", ex); }
        };
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
        panel.Children.Add(_keys);
        panel.Children.Add(_edit);
        Root = panel;
        ToolTipService.SetToolTip(_edit, Strings.HotkeyChange);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_edit, $"{Strings.HotkeyChange}: {title}");
        ShowKeys();
    }

    /// <summary>The shortcut in the settings file's notation; empty when none is set.</summary>
    public string Value
    {
        get => _value;
        set
        {
            _value = value;
            ShowKeys();
        }
    }

    private void ShowKeys() => Fill(_keys, _value, "SsxKeycapStyle");

    /// <summary>Key caps for a shortcut, or a quiet "not set".</summary>
    private static void Fill(StackPanel panel, string value, string capStyle)
    {
        panel.Children.Clear();
        if (value.Length == 0)
        {
            panel.Children.Add(FluentWindow.Text(Strings.HotkeyNone, "SsxDescriptionStyle", wrap: false));
            return;
        }
        // Something the file holds that is not a shortcut this build knows: shown as written.
        string[] parts = Hotkey.TryParse(value, out var hotkey) ? hotkey.ToDisplayString().Split('+') : [value];
        foreach (string part in parts)
        {
            var text = FluentWindow.Text(part == "Meta" ? "Win" : part, "SsxKeycapTextStyle", wrap: false);
            panel.Children.Add(new Border { Style = FluentWindow.Style(capStyle), Child = text });
        }
    }

    private async Task AskAsync()
    {
        if (_asking || Root.XamlRoot is null) return;
        _asking = true;
        try
        {
            await AskCoreAsync();
        }
        finally
        {
            _asking = false;
        }
    }

    private async Task AskCoreAsync()
    {
        var preview = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Center, MinHeight = 44 };
        var content = new StackPanel { Spacing = 16, MinWidth = 380 };
        content.Children.Add(FluentWindow.Text(Strings.HotkeyDialogPrompt, "SsxHeaderStyle"));
        content.Children.Add(new Border { Child = preview, Padding = new Thickness(0, 8, 0, 8) });
        content.Children.Add(FluentWindow.Text(Strings.HotkeyDialogHint, "SsxDescriptionStyle"));

        string candidate = _value;
        Fill(preview, candidate, "SsxBigKeycapStyle");
        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Style = FluentWindow.Style("DefaultContentDialogStyle"),
            Title = _title,
            Content = content,
            PrimaryButtonText = Strings.HotkeySave,
            SecondaryButtonText = Strings.HotkeyClear,
            CloseButtonText = Strings.SettingsCancel,
            DefaultButton = ContentDialogButton.Primary,
        };

        void OnKey(object sender, KeyRoutedEventArgs e, bool down)
        {
            var modifiers = HeldModifiers();
            int key = (int)e.Key;
            if (IsModifier(e.Key))
            {
                // Modifiers alone are shown while they are held; let go, the last whole combination is back.
                Fill(preview, modifiers == HotkeyModifiers.None ? candidate : ModifiersOnly(modifiers), "SsxBigKeycapStyle");
                e.Handled = true;
                return;
            }
            // Of PrintScreen the system only reports that it was let go.
            if (!down && e.Key != VirtualKey.Snapshot) return;
            // Esc, Enter and Tab on their own keep their meaning in the dialog.
            if (modifiers == HotkeyModifiers.None && e.Key is VirtualKey.Escape or VirtualKey.Enter or VirtualKey.Tab) return;
            if (NameOf(key) is { } name)
            {
                candidate = new Hotkey(modifiers, name).ToString();
                Fill(preview, candidate, "SsxBigKeycapStyle");
            }
            e.Handled = true;
        }

        dialog.PreviewKeyDown += (s, e) => OnKey(s, e, down: true);
        dialog.PreviewKeyUp += (s, e) => OnKey(s, e, down: false);

        Suspend?.Invoke(true);
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            Suspend?.Invoke(false);
        }
        if (result == ContentDialogResult.None) return;
        Value = result == ContentDialogResult.Primary ? candidate : "";
        Changed?.Invoke();
    }

    private static string ModifiersOnly(HotkeyModifiers modifiers)
    {
        var parts = new List<string>(4);
        if (modifiers.HasFlag(HotkeyModifiers.Ctrl)) parts.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Meta)) parts.Add("Win");
        return string.Join('+', parts);
    }

    private static bool IsModifier(VirtualKey key) => key is VirtualKey.Control or VirtualKey.LeftControl or VirtualKey.RightControl
        or VirtualKey.Menu or VirtualKey.LeftMenu or VirtualKey.RightMenu or VirtualKey.Shift or VirtualKey.LeftShift or VirtualKey.RightShift
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static HotkeyModifiers HeldModifiers()
    {
        static bool Down(int key) => (PInvoke.GetKeyState(key) & 0x8000) != 0;
        return (Down(0x11) ? HotkeyModifiers.Ctrl : 0) | (Down(0x12) ? HotkeyModifiers.Alt : 0) | (Down(0x10) ? HotkeyModifiers.Shift : 0)
             | (Down(0x5B) || Down(0x5C) ? HotkeyModifiers.Meta : 0);
    }

    /// <summary>The settings file's name for a virtual key, or null for a key it cannot name.</summary>
    private static string? NameOf(int virtualKey)
    {
        if (_names is null)
        {
            _names = new Dictionary<int, string>();
            foreach (string name in Hotkey.KeyNames)
                if (AppSettings.ToNative(new Hotkey(HotkeyModifiers.None, name), out _, out uint code)) _names.TryAdd((int)code, name);
        }
        return _names.TryGetValue(virtualKey, out var found) ? found : null;
    }
}
