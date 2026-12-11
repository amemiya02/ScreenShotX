using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32.System.Com;
using Windows.Win32.System.Ole;

namespace ScreenShotX.App.Pin;

/// <summary>
/// Lets pictures and text be dropped onto a pin (spec 03 §3.3). Windows asks for a COM object that
/// implements IDropTarget; under NativeAOT without COM marshalling that object is built by
/// hand: a block of native memory that starts with a pointer to a table of seven functions.
/// </summary>
internal static unsafe class PinDrop
{
    private const uint MkShift = 0x0004;
    private const int SOk = 0, ENoInterface = unchecked((int)0x80004002), EPointer = unchecked((int)0x80004003);
    private static readonly Guid IidUnknown = new("00000000-0000-0000-C000-000000000046");
    private static readonly Guid IidDropTarget = new("00000122-0000-0000-C000-000000000046");

    [StructLayout(LayoutKind.Sequential)]
    private struct Target
    {
        public void** Vtable;
        public nint Pin;   // GCHandle of the PinWindow
        public int References;
        public byte Accepting;
    }

    private static readonly void** Vtable = CreateVtable();
    private static readonly Dictionary<nint, nint> Targets = new();   // window handle → Target*
    private static bool _oleReady;

    /// <summary>Makes the pin's window accept drops.</summary>
    public static void Register(PinWindow pin)
    {
        if (!_oleReady)
        {
            // Drag and drop needs OLE, not just COM, on this thread.
            var hr = PInvoke.OleInitialize();
            _oleReady = hr.Succeeded;
            if (!_oleReady)
            {
                Log.Warn($"OLE could not be initialised (0x{hr.Value:X8}); nothing can be dropped on pins");
                return;
            }
        }

        var target = (Target*)NativeMemory.AllocZeroed((nuint)sizeof(Target));
        target->Vtable = Vtable;
        target->Pin = GCHandle.ToIntPtr(GCHandle.Alloc(pin));
        target->References = 1;
        var registered = PInvoke.RegisterDragDrop(pin.Handle, (IDropTarget*)target);
        if (registered.Failed)
        {
            Log.Warn($"A pin could not be registered for drag and drop (0x{registered.Value:X8})");
            Free(target);
            return;
        }
        Targets[pin.Handle] = (nint)target;
    }

    /// <summary>Undoes <see cref="Register"/>; called while the window still exists.</summary>
    public static void Revoke(PinWindow pin)
    {
        if (!Targets.Remove(pin.Handle, out nint target)) return;
        PInvoke.RevokeDragDrop(pin.Handle);
        ReleaseOne((Target*)target);
    }

    /// <summary>The COM object registered for a pin, for the self-test to call the way OLE does.</summary>
    public static IDropTarget* TargetOf(PinWindow pin) => Targets.TryGetValue(pin.Handle, out nint target) ? (IDropTarget*)target : null;

    private static void** CreateVtable()
    {
        void** table = (void**)NativeMemory.Alloc((nuint)(7 * sizeof(void*)));
        table[0] = (delegate* unmanaged[Stdcall]<Target*, Guid*, void**, int>)&QueryInterface;
        table[1] = (delegate* unmanaged[Stdcall]<Target*, uint>)&AddRef;
        table[2] = (delegate* unmanaged[Stdcall]<Target*, uint>)&Release;
        table[3] = (delegate* unmanaged[Stdcall]<Target*, IDataObject*, uint, long, uint*, int>)&DragEnter;
        table[4] = (delegate* unmanaged[Stdcall]<Target*, uint, long, uint*, int>)&DragOver;
        table[5] = (delegate* unmanaged[Stdcall]<Target*, int>)&DragLeave;
        table[6] = (delegate* unmanaged[Stdcall]<Target*, IDataObject*, uint, long, uint*, int>)&Drop;
        return table;
    }

    private static void Free(Target* target)
    {
        GCHandle.FromIntPtr(target->Pin).Free();
        NativeMemory.Free(target);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(Target* self, Guid* iid, void** result)
    {
        if (result is null) return EPointer;
        if (*iid == IidUnknown || *iid == IidDropTarget)
        {
            *result = self;
            Interlocked.Increment(ref self->References);
            return SOk;
        }
        *result = null;
        return ENoInterface;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(Target* self) => (uint)Interlocked.Increment(ref self->References);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(Target* self) => ReleaseOne(self);

    private static uint ReleaseOne(Target* self)
    {
        int left = Interlocked.Decrement(ref self->References);
        if (left == 0) Free(self);
        return (uint)left;
    }

    // The point (a POINTL passed by value) is not needed: the whole pin is the target.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DragEnter(Target* self, IDataObject* data, uint keys, long point, uint* effect)
    {
        bool accepting = false;
        try
        {
            // Remembered per target for DragOver, which is not given the data again.
            accepting = data is not null && PinClipboard.HasImage(data);
        }
        catch (Exception ex)
        {
            Log.Error("Drag onto a pin failed", ex);
        }
        self->Accepting = accepting ? (byte)1 : (byte)0;
        if (effect is not null) *effect = accepting ? (uint)DROPEFFECT.DROPEFFECT_COPY : (uint)DROPEFFECT.DROPEFFECT_NONE;
        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DragOver(Target* self, uint keys, long point, uint* effect)
    {
        if (effect is not null) *effect = self->Accepting != 0 ? (uint)DROPEFFECT.DROPEFFECT_COPY : (uint)DROPEFFECT.DROPEFFECT_NONE;
        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DragLeave(Target* self)
    {
        self->Accepting = 0;
        return SOk;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int Drop(Target* self, IDataObject* data, uint keys, long point, uint* effect)
    {
        bool taken = false;
        // Exceptions must not cross into OLE.
        try
        {
            if (data is not null && GCHandle.FromIntPtr(self->Pin).Target is PinWindow pin && !pin.Handle.IsNull)
            {
                var images = PinClipboard.Contents(data, pin.Scale);
                if (images.Count > 0)
                {
                    // Shift reverses the setting for this one drop (spec 03 §3.3).
                    bool keep = AppSettings.Current.PinKeepOriginalOnDrop != ((keys & MkShift) != 0);
                    pin.Drop(images, keep);
                    taken = true;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Drop on a pin failed", ex);
        }
        self->Accepting = 0;
        if (effect is not null) *effect = taken ? (uint)DROPEFFECT.DROPEFFECT_COPY : (uint)DROPEFFECT.DROPEFFECT_NONE;
        return SOk;
    }
}
