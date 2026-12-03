using System.Diagnostics;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Accessibility;

namespace ScreenShotX.App.Capture;

/// <summary>
/// Finds the interface element under a point inside a window, through UI Automation
/// (spec 01 §1.5).
///
/// Asking means talking to the other program, which may be slow, stuck or even brought down by
/// it, so it never happens on the UI thread: questions go to a worker thread, only the newest
/// one is answered, and the answer comes back as a posted message. Every call into the other
/// program has a time limit, and a worker that still gets stuck is left alone and replaced.
///
/// The capture windows cover the screen, so the system cannot be asked "what is at this point":
/// it would answer with our own window. Instead the search starts at the window that was at
/// the point when the screen was frozen and walks down to the smallest element containing it.
/// </summary>
internal sealed class ElementFinder
{
    private const double StuckMilliseconds = 2000;

    private Worker _worker = new();

    /// <summary>Asks for the element at p inside window. The answer is announced by posting message to notify, with the query number as wParam.</summary>
    public void Ask(int query, HWND window, PointI p, HWND notify, uint message)
    {
        if (_worker.BusyMilliseconds > StuckMilliseconds)
        {
            Log.Warn("An interface element query did not come back; starting over with a new worker");
            _worker.Abandon();
            _worker = new Worker();
        }
        _worker.Ask(new Request(query, window, p, notify, message));
    }

    /// <summary>The newest answer, once; null when there is none.</summary>
    public (int Query, RectI? Rect)? Take() => _worker.Take();

    private readonly record struct Request(int Query, HWND Window, PointI Point, HWND Notify, uint Message);

    private sealed unsafe class Worker
    {
        // One step of the walk is one call into the other program; these bound a whole query.
        private const int MaxDepth = 48, MaxChildren = 400;
        private const double BudgetMilliseconds = 500;
        private const uint CallTimeoutMilliseconds = 400;

        private static readonly Guid AutomationClass = new("ff48dba4-60ef-4201-aa87-54103eef594e");
        private static readonly Guid Automation8Class = new("e22ad333-b25f-460c-83d0-0581107395c9");

        private readonly object _gate = new();
        private readonly AutoResetEvent _wake = new(false);
        private Request? _next;
        private (int Query, RectI? Rect)? _answer;
        private long _busySince;
        private volatile bool _abandoned;

        public Worker()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "Element detection" };
            thread.Start();
        }

        public double BusyMilliseconds
        {
            get
            {
                long since = Interlocked.Read(ref _busySince);
                return since == 0 ? 0 : Stopwatch.GetElapsedTime(since).TotalMilliseconds;
            }
        }

        public void Ask(Request request)
        {
            lock (_gate) _next = request;
            _wake.Set();
        }

        public (int Query, RectI? Rect)? Take()
        {
            lock (_gate)
            {
                var answer = _answer;
                _answer = null;
                return answer;
            }
        }

        public void Abandon()
        {
            _abandoned = true;
            _wake.Set();
        }

        private void Run()
        {
            IUIAutomation* automation = null;
            IUIAutomationTreeWalker* walker = null;
            try
            {
                PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
                automation = Create();
                if (automation is not null) ControlViewWalker(automation, &walker);
                if (automation is null || walker is null)
                {
                    Log.Warn("UI Automation is not available; interface elements cannot be detected");
                    return;
                }
                while (!_abandoned)
                {
                    _wake.WaitOne();
                    while (!_abandoned)
                    {
                        Request request;
                        lock (_gate)
                        {
                            if (_next is not { } next) break;
                            request = next;
                            _next = null;
                        }
                        Interlocked.Exchange(ref _busySince, Stopwatch.GetTimestamp());
                        RectI? rect = null;
                        try
                        {
                            rect = Find(automation, walker, request.Window, request.Point);
                        }
                        catch (Exception ex)
                        {
                            Log.Error("Interface element query failed", ex);
                        }
                        Interlocked.Exchange(ref _busySince, 0);
                        if (_abandoned) break;
                        lock (_gate) _answer = (request.Query, rect);
                        PInvoke.PostMessage(request.Notify, request.Message, (WPARAM)(nuint)request.Query, default);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Error("The interface element worker stopped", ex);
            }
            finally
            {
                if (walker is not null) walker->Release();
                if (automation is not null) automation->Release();
            }
        }

        /// <summary>The automation object, with time limits on its calls where the system offers them (Windows 8 and later).</summary>
        private static IUIAutomation* Create()
        {
            Guid clsid = Automation8Class, iid = IUIAutomation2.IID_Guid;
            IUIAutomation2* modern = null;
            if (PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&modern).Succeeded && modern is not null)
            {
                try
                {
                    modern->ConnectionTimeout = CallTimeoutMilliseconds;
                    modern->TransactionTimeout = CallTimeoutMilliseconds;
                }
                catch (Exception ex)
                {
                    Log.Error("The time limits for interface element queries could not be set", ex);
                }
                return (IUIAutomation*)modern;
            }
            clsid = AutomationClass;
            iid = IUIAutomation.IID_Guid;
            IUIAutomation* plain = null;
            return PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&plain).Succeeded ? plain : null;
        }

        // The calls below go through the interfaces' method tables directly: the generated wrappers
        // throw on every failure, and here failures (a time limit hit, an element gone) are ordinary.
        private const int ElementFromHandleSlot = 6, ControlViewWalkerSlot = 14, BoundingRectangleSlot = 43, FirstChildSlot = 4, NextSiblingSlot = 6;

        private static HRESULT ElementFromHandle(IUIAutomation* automation, HWND window, IUIAutomationElement** element) =>
            ((delegate* unmanaged[Stdcall]<IUIAutomation*, HWND, IUIAutomationElement**, HRESULT>)(*(void***)automation)[ElementFromHandleSlot])(automation, window, element);

        private static HRESULT ControlViewWalker(IUIAutomation* automation, IUIAutomationTreeWalker** walker) =>
            ((delegate* unmanaged[Stdcall]<IUIAutomation*, IUIAutomationTreeWalker**, HRESULT>)(*(void***)automation)[ControlViewWalkerSlot])(automation, walker);

        private static HRESULT BoundingRectangle(IUIAutomationElement* element, RECT* rect) =>
            ((delegate* unmanaged[Stdcall]<IUIAutomationElement*, RECT*, HRESULT>)(*(void***)element)[BoundingRectangleSlot])(element, rect);

        private static HRESULT Step(IUIAutomationTreeWalker* walker, int slot, IUIAutomationElement* from, IUIAutomationElement** to) =>
            ((delegate* unmanaged[Stdcall]<IUIAutomationTreeWalker*, IUIAutomationElement*, IUIAutomationElement**, HRESULT>)(*(void***)walker)[slot])(walker, from, to);

        /// <summary>The bounds of the smallest element under the window's own that contains p; null if there is none, or the window does not answer.</summary>
        private static RectI? Find(IUIAutomation* automation, IUIAutomationTreeWalker* walker, HWND window, PointI p)
        {
            // Asking a window that does not respond would only wait for the time limit (spec 01 §1.5).
            if (PInvoke.IsHungAppWindow(window)) return null;
            IUIAutomationElement* element = null;
            if (ElementFromHandle(automation, window, &element).Failed || element is null) return null;

            long start = Stopwatch.GetTimestamp();
            bool TimeUp() => Stopwatch.GetElapsedTime(start).TotalMilliseconds > BudgetMilliseconds;
            RectI? found = null;
            for (int depth = 0; depth < MaxDepth && element is not null && !TimeUp(); depth++)
            {
                IUIAutomationElement* best = null;
                RectI bestRect = default;
                long bestArea = long.MaxValue;

                IUIAutomationElement* child = null;
                if (Step(walker, FirstChildSlot, element, &child).Failed) child = null;
                for (int seen = 0; child is not null; seen++)
                {
                    RECT r;
                    bool inside = false;
                    if (BoundingRectangle(child, &r).Succeeded)
                    {
                        var rect = RectI.FromEdges(r.left, r.top, r.right, r.bottom);
                        long area = (long)rect.Width * rect.Height;
                        if (!rect.IsEmpty && rect.Contains(p) && area < bestArea)
                        {
                            inside = true;
                            bestRect = rect;
                            bestArea = area;
                        }
                    }

                    IUIAutomationElement* next = null;
                    if (seen + 1 >= MaxChildren || TimeUp() || Step(walker, NextSiblingSlot, child, &next).Failed) next = null;
                    if (inside)
                    {
                        if (best is not null) best->Release();
                        best = child;
                    }
                    else child->Release();
                    child = next;
                }

                element->Release();
                element = best;
                if (best is not null) found = bestRect;
            }
            if (element is not null) element->Release();
            return found;
        }
    }
}
