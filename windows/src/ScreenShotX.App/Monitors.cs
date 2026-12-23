using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.UI.HiDpi;

namespace ScreenShotX.App;

/// <summary>A monitor: its position on the virtual screen (physical pixels) and its scale factor.</summary>
internal readonly record struct MonitorInfo(nint Handle, RectI Bounds, float Scale, bool IsPrimary);

internal static unsafe class Monitors
{
    private static readonly MonitorInfo Fallback = new(0, new RectI(0, 0, 1920, 1080), 1f, true);

    [ThreadStatic] private static List<MonitorInfo>? _collecting;

    /// <summary>Enumerates all current monitors. Fast (well under 1 ms), so every capture re-enumerates instead of caching.</summary>
    public static List<MonitorInfo> Enumerate()
    {
        var list = new List<MonitorInfo>(4);
        _collecting = list;
        try
        {
            PInvoke.EnumDisplayMonitors(default, (RECT*)null, &Callback, default);
        }
        finally
        {
            _collecting = null;
        }
        return list;
    }

    /// <summary>The monitor containing <paramref name="point"/> (or the pointer when null), falling back safely if no monitors are reported.</summary>
    public static MonitorInfo At(PointI? point = null)
    {
        var monitors = Enumerate();
        if (monitors.Count == 0) return Fallback;
        PointI target;
        if (point is { } p) target = p;
        else
        {
            PInvoke.GetCursorPos(out var pt);
            target = new PointI(pt.X, pt.Y);
        }
        return monitors.FirstOrDefault(m => m.Bounds.Contains(target), monitors[0]);
    }

    /// <summary>The part of a monitor the taskbar leaves free, as it is now. Not in <see cref="MonitorInfo"/>: a taskbar that moves does not make it another monitor.</summary>
    public static RectI WorkArea(MonitorInfo monitor)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo((HMONITOR)monitor.Handle, ref info)) return monitor.Bounds;
        return RectI.FromEdges(info.rcWork.left, info.rcWork.top, info.rcWork.right, info.rcWork.bottom);
    }

    /// <summary>The primary monitor from a list, falling back safely when empty.</summary>
    public static MonitorInfo Primary(IReadOnlyList<MonitorInfo> monitors) =>
        monitors.Count == 0 ? Fallback : monitors.FirstOrDefault(m => m.IsPrimary, monitors[0]);

    public static RectI VirtualBounds(IReadOnlyList<MonitorInfo> monitors)
    {
        RectI all = default;
        foreach (var m in monitors) all = RectI.Union(all, m.Bounds);
        return all;
    }

    /// <summary>Scale factor of the monitor containing the point; if the point is on no monitor, the nearest one is used.</summary>
    public static float ScaleAt(IReadOnlyList<MonitorInfo> monitors, PointI p)
    {
        foreach (var m in monitors)
            if (m.Bounds.Contains(p)) return m.Scale;

        float best = 1f;
        long bestDistance = long.MaxValue;
        foreach (var m in monitors)
        {
            long dx = Math.Max(Math.Max((long)m.Bounds.Left - p.X, 0), (long)p.X - (m.Bounds.Right - 1));
            long dy = Math.Max(Math.Max((long)m.Bounds.Top - p.Y, 0), (long)p.Y - (m.Bounds.Bottom - 1));
            long d = dx * dx + dy * dy;
            if (d < bestDistance) (bestDistance, best) = (d, m.Scale);
        }
        return best;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static BOOL Callback(HMONITOR monitor, HDC hdc, RECT* rect, LPARAM data)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(monitor, ref info)) return true;

        float scale = 1f;
        if (PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpiX, out _).Succeeded && dpiX > 0)
            scale = dpiX / 96f;

        var r = info.rcMonitor;
        _collecting?.Add(new MonitorInfo(
            (nint)monitor.Value,
            RectI.FromEdges(r.left, r.top, r.right, r.bottom),
            scale,
            (info.dwFlags & PInvoke.MONITORINFOF_PRIMARY) != 0));
        return true;
    }
}
