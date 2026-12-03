using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace ScreenShotX.App;

/// <summary>
/// Base class for our own Win32 windows: registers the window class and dispatches window procedure
/// calls to the matching object. All windows are created and used on the same UI thread.
/// </summary>
internal abstract unsafe class Win32Window
{
    private static readonly Dictionary<nint, Win32Window> Windows = new();
    private static readonly HashSet<string> RegisteredClasses = new();

    public HWND Handle { get; private set; }

    protected static HINSTANCE Instance => (HINSTANCE)PInvoke.GetModuleHandle((PCWSTR)null).Value;

    protected void Create(string className, string title, WINDOW_STYLE style, WINDOW_EX_STYLE exStyle,
        RectI bounds, HWND parent = default, bool doubleClicks = false)
    {
        EnsureClass(className, doubleClicks);
        Handle = PInvoke.CreateWindowEx(exStyle, className, title, style,
            bounds.X, bounds.Y, bounds.Width, bounds.Height, parent, default, Instance, null);
        if (Handle.IsNull)
            throw new InvalidOperationException($"CreateWindowEx({className}) failed, error code {Marshal.GetLastPInvokeError()}");
        Windows[Handle] = this;
    }

    public void Destroy()
    {
        if (Handle.IsNull) return;
        var h = Handle;
        PInvoke.DestroyWindow(h);
        Windows.Remove(h);
        Handle = default;
    }

    protected abstract LRESULT OnMessage(uint msg, WPARAM wParam, LPARAM lParam);

    protected LRESULT Default(uint msg, WPARAM wParam, LPARAM lParam) =>
        PInvoke.DefWindowProc(Handle, msg, wParam, lParam);

    private static void EnsureClass(string className, bool doubleClicks)
    {
        if (!RegisteredClasses.Add(className)) return;

        fixed (char* name = className)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = doubleClicks ? WNDCLASS_STYLES.CS_DBLCLKS : 0,
                lpfnWndProc = &WndProc,
                hInstance = Instance,
                lpszClassName = name,
                // No background brush: the window paints all of its own content, which avoids the flicker
                // of being erased to white before each paint.
            };
            if (PInvoke.RegisterClassEx(in wc) == 0)
                throw new InvalidOperationException($"RegisterClassEx({className}) failed, error code {Marshal.GetLastPInvokeError()}");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        // Exceptions must not cross the unmanaged boundary, or the process is terminated outright.
        try
        {
            if (Windows.TryGetValue(hwnd, out var window))
            {
                var result = window.OnMessage(msg, wParam, lParam);
                if (msg == PInvoke.WM_NCDESTROY)
                {
                    Windows.Remove(hwnd);
                    window.Handle = default;
                }
                return result;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"Exception in window procedure, message 0x{msg:X4}", ex);
        }
        return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
    }

    // Coordinates in lParam are signed 16-bit values; they can be negative while the mouse is captured.
    protected static int LoInt16(LPARAM l) => (short)(l.Value & 0xFFFF);
    protected static int HiInt16(LPARAM l) => (short)((l.Value >> 16) & 0xFFFF);
    protected static int WheelDelta(WPARAM w) => (short)((w.Value >> 16) & 0xFFFF);

    /// <summary>Scan code of the key. Built-in keys respond by physical key position, independent of the keyboard layout (spec 04 §4.2).</summary>
    protected static int ScanCode(LPARAM l) => (int)((l.Value >> 16) & 0xFF);

    /// <summary>
    /// Scan code of a key message. Some programs inject keys without one (remote control,
    /// automation); then the position is worked out from the virtual key under the current layout.
    /// </summary>
    protected static int ScanCode(WPARAM virtualKey, LPARAM l)
    {
        int scan = ScanCode(l);
        return scan != 0 ? scan : (int)PInvoke.MapVirtualKey((uint)virtualKey.Value, global::Windows.Win32.UI.Input.KeyboardAndMouse.MAP_VIRTUAL_KEY_TYPE.MAPVK_VK_TO_VSC);
    }

    /// <summary>
    /// Turns the input method off for this window. Windows that take single keys as commands
    /// need this: otherwise a Chinese, Japanese or Korean input method swallows the letters and
    /// starts composing.
    /// </summary>
    protected void DisableInputMethod() => PInvoke.ImmAssociateContext(Handle, default);

    protected static bool IsKeyDown(Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY key) =>
        (PInvoke.GetKeyState((int)key) & 0x8000) != 0;
}
