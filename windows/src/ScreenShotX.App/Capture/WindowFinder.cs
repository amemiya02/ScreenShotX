using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.Graphics.Dwm;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Snapshot of the top-level windows on screen, front to back, taken when a capture starts.
/// Used to highlight the window under the pointer (spec 01 §1.5). The capture UI covers the
/// real windows afterwards, so they cannot be asked again while it is up.
/// </summary>
internal sealed unsafe class WindowFinder
{
    [ThreadStatic] private static List<RectI>? _collecting;
    [ThreadStatic] private static List<HWND>? _collectingHandles;

    private readonly List<RectI> _windows;
    private readonly List<HWND> _handles;

    private WindowFinder(List<RectI> windows, List<HWND> handles)
    {
        _windows = windows;
        _handles = handles;
    }

    public int Count => _windows.Count;

    /// <summary>Visible bounds of every window found, front to back.</summary>
    public IReadOnlyList<RectI> Rects => _windows;

    public static WindowFinder Snapshot()
    {
        var list = new List<RectI>(64);
        var handles = new List<HWND>(64);
        _collecting = list;
        _collectingHandles = handles;
        try
        {
            PInvoke.EnumWindows(&Callback, default);
        }
        finally
        {
            _collecting = null;
            _collectingHandles = null;
        }
        return new WindowFinder(list, handles);
    }

    /// <summary>
    /// Takes the windows of the listed programs out (setting <c>detectExcludeProcesses</c>): they
    /// are not offered as a region, and what is behind them is. Returns how many were removed.
    /// </summary>
    public int Exclude(IReadOnlyCollection<string> programs)
    {
        if (programs.Count == 0) return 0;
        int removed = 0;
        // The same program usually owns several windows; ask once for each process.
        var known = new Dictionary<uint, bool>();
        for (int i = _windows.Count - 1; i >= 0; i--)
        {
            uint pid = 0;
            PInvoke.GetWindowThreadProcessId(_handles[i], &pid);
            if (pid == 0) continue;
            if (!known.TryGetValue(pid, out bool excluded))
                known[pid] = excluded = ProcessList.Contains(programs, ElementFinder.ProcessName(_handles[i]));
            if (!excluded) continue;
            _windows.RemoveAt(i);
            _handles.RemoveAt(i);
            removed++;
        }
        return removed;
    }

    /// <summary>
    /// The visible bounds of the frontmost window containing the point, limited to the monitor
    /// the point is on: a window spanning several screens is offered one screen at a time.
    /// </summary>
    public RectI? WindowAt(PointI p, RectI monitor)
    {
        foreach (var w in _windows)
        {
            if (!w.Contains(p)) continue;
            var clipped = w.Intersect(monitor);
            if (!clipped.IsEmpty) return clipped;
        }
        return null;
    }

    /// <summary>The frontmost window containing the point, for looking inside it (spec 01 §1.5).</summary>
    public HWND? HandleAt(PointI p)
    {
        for (int i = 0; i < _windows.Count; i++)
            if (_windows[i].Contains(p)) return _handles[i];
        return null;
    }

    /// <summary>The visible bounds of the window that currently has the keyboard focus, if any.</summary>
    public static RectI? ForegroundWindowBounds()
    {
        var hwnd = PInvoke.GetForegroundWindow();
        if (hwnd.IsNull || PInvoke.IsIconic(hwnd)) return null;
        RECT r;
        if (PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)).Failed &&
            !PInvoke.GetWindowRect(hwnd, out r)) return null;
        var rect = RectI.FromEdges(r.left, r.top, r.right, r.bottom);
        return rect.Width > 1 && rect.Height > 1 ? rect : null;
    }

    /// <summary>Title of the window that has the keyboard focus, or null; for %title% in file names.</summary>
    public static string? ForegroundTitle()
    {
        var hwnd = PInvoke.GetForegroundWindow();
        if (hwnd.IsNull) return null;
        int length = PInvoke.GetWindowTextLength(hwnd);
        if (length <= 0) return null;
        var buffer = new char[length + 1];
        fixed (char* p = buffer) return new string(p, 0, PInvoke.GetWindowText(hwnd, p, length + 1));
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static BOOL Callback(HWND hwnd, LPARAM data)
    {
        if (!PInvoke.IsWindowVisible(hwnd) || PInvoke.IsIconic(hwnd)) return true;

        // Windows on other virtual desktops and suspended store apps stay "visible" but are cloaked.
        int cloaked = 0;
        PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(int));
        if (cloaked != 0) return true;

        // Click-through transparent windows (screen overlays and the like) are not targets.
        var ex = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        if (ex.HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT) && ex.HasFlag(WINDOW_EX_STYLE.WS_EX_LAYERED)) return true;

        // The plain window rectangle includes invisible resize borders; the DWM frame bounds are
        // what the user actually sees.
        RECT r;
        if (PInvoke.DwmGetWindowAttribute(hwnd, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &r, (uint)sizeof(RECT)).Failed)
        {
            if (!PInvoke.GetWindowRect(hwnd, out r)) return true;
        }

        var rect = RectI.FromEdges(r.left, r.top, r.right, r.bottom);
        if (rect.Width > 1 && rect.Height > 1 && _collecting is { } list)
        {
            list.Add(rect);
            _collectingHandles?.Add(hwnd);
        }
        return true;
    }
}
