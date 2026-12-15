using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OnScreenKeyboard.FocusTracking.Internal;

namespace FocusProbe;

/// <summary>
/// Listens to EVENT_OBJECT_FOCUS WinEvents (out of context, passive) so that the probe can measure how
/// much later the UI Automation focus event for the same focus change reaches the watcher. That delay
/// shows applications that build their UI Automation tree lazily (Chromium, Electron) on first use.
/// </summary>
internal sealed unsafe class WinEventFocusMonitor : IDisposable
{
    private const int Capacity = 256;
    private static readonly TimeSpan MaxPairing = TimeSpan.FromSeconds(2);

    private static WinEventFocusMonitor? s_current;

    private readonly object _gate = new();
    private readonly Queue<(TimeSpan Time, uint ProcessId)> _events = new();
    private readonly ManualResetEventSlim _ready = new();
    private readonly Thread _thread;
    private uint _threadId;
    private bool _hooked;

    public WinEventFocusMonitor() => _thread = new Thread(Run) { IsBackground = true, Name = "FocusProbe WinEvent monitor" };

    /// <summary>True when SetWinEventHook succeeded.</summary>
    public bool IsHooked => _hooked;

    /// <summary>Installs the hook on a thread with a message loop.</summary>
    public void Start()
    {
        s_current = this;
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>
    /// How long after the latest focus WinEvent of <paramref name="processId"/> (at most two seconds
    /// before <paramref name="arrived"/>) the UI Automation event arrived; null when there was none.
    /// </summary>
    public TimeSpan? DelayBefore(uint processId, TimeSpan arrived)
    {
        lock (_gate)
        {
            TimeSpan? best = null;
            foreach ((TimeSpan time, uint process) in _events)
            {
                if (process == processId && time <= arrived && arrived - time <= MaxPairing)
                {
                    best = time;
                }
            }

            return arrived - best;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_threadId != 0)
        {
            NativeMethods.PostThreadMessageW(_threadId, NativeMethods.WM_QUIT, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(1));
        }

        s_current = null;
        _ready.Dispose();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnWinEvent(nint hook, uint eventType, nint hwnd, int objectId, int childId, uint thread, uint time)
    {
        WinEventFocusMonitor? monitor = s_current;
        if (monitor is null || hwnd == 0)
        {
            return;
        }

        NativeMethods.GetWindowThreadProcessId(hwnd, out uint processId);
        lock (monitor._gate)
        {
            monitor._events.Enqueue((Clock.Now, processId));
            if (monitor._events.Count > Capacity)
            {
                monitor._events.Dequeue();
            }
        }
    }

    private void Run()
    {
        _threadId = NativeMethods.GetCurrentThreadId();
        nint hook = NativeMethods.SetWinEventHook(
            NativeMethods.EVENT_OBJECT_FOCUS,
            NativeMethods.EVENT_OBJECT_FOCUS,
            0,
            &OnWinEvent,
            0,
            0,
            NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        _hooked = hook != 0;
        _ready.Set();
        if (!_hooked)
        {
            return;
        }

        while (NativeMethods.GetMessageW(out NativeMethods.MSG message, 0, 0, 0) > 0)
        {
            NativeMethods.DispatchMessageW(in message);
        }

        NativeMethods.UnhookWinEvent(hook);
    }
}
