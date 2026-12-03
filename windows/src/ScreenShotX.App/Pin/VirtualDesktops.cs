using Windows.Win32.System.Com;

namespace ScreenShotX.App.Pin;

/// <summary>
/// The system's virtual desktops, as far as a pin needs them (spec 03 §3.8): which desktop a
/// window is on, and putting it on another. This is the documented IVirtualDesktopManager; it
/// only knows ordinary windows, not tool windows, which the system shows on every desktop.
/// A window whose taskbar button is taken away (ITaskbarList::DeleteTab) is forgotten in the
/// same way, so a pin that is fixed to a desktop keeps its button.
/// The interfaces are called through their method tables, as NativeAOT here has no COM
/// marshalling.
/// </summary>
internal static unsafe class VirtualDesktops
{
    private static readonly Guid ManagerClass = new("aa509086-5ca9-4c25-8f95-589d3c07b48a");
    private static readonly Guid ManagerInterface = new("a5cd92ff-29be-454c-8d04-d82879fb3f1b");

    // Method table slots after IUnknown's three.
    private const int IsOnCurrentSlot = 3, GetDesktopSlot = 4, MoveSlot = 5;

    /// <summary>What the system last said about a window's desktop, for the log and the self-test.</summary>
    public static string LastAnswer { get; private set; } = "not asked";

    private static void* _manager;
    private static bool _managerTried;

    /// <summary>The desktop a window is on, or null when the system does not keep the window on one (a tool window, a hidden one).</summary>
    public static Guid? DesktopOf(HWND window)
    {
        if (Manager is null) return null;
        Guid id = default;
        int result = ((delegate* unmanaged[Stdcall]<void*, HWND, Guid*, int>)(*(void***)_manager)[GetDesktopSlot])(_manager, window, &id);
        LastAnswer = $"0x{result:X8} {id}";
        return result >= 0 && id != Guid.Empty ? id : null;
    }

    /// <summary>Whether a window is on the desktop in view; null when that cannot be asked.</summary>
    public static bool? IsOnCurrent(HWND window)
    {
        if (Manager is null) return null;
        int on = 0;
        int result = ((delegate* unmanaged[Stdcall]<void*, HWND, int*, int>)(*(void***)_manager)[IsOnCurrentSlot])(_manager, window, &on);
        return result >= 0 ? on != 0 : null;
    }

    /// <summary>Puts one of our windows on a desktop. False when that desktop does not exist (any more).</summary>
    public static bool MoveTo(HWND window, Guid desktop)
    {
        if (Manager is null) return false;
        int result = ((delegate* unmanaged[Stdcall]<void*, HWND, Guid*, int>)(*(void***)_manager)[MoveSlot])(_manager, window, &desktop);
        return result >= 0;
    }

    private static void* Manager
    {
        get
        {
            if (!_managerTried)
            {
                _managerTried = true;
                _manager = Create(ManagerClass, ManagerInterface);
                if (_manager is null) Log.Warn("Virtual desktops cannot be asked about on this system");
            }
            return _manager;
        }
    }

    private static void* Create(Guid classId, Guid interfaceId)
    {
        void* created = null;
        var result = PInvoke.CoCreateInstance(&classId, null, CLSCTX.CLSCTX_ALL, &interfaceId, &created);
        return result.Succeeded ? created : null;
    }
}
