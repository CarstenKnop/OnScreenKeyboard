using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// A thread with a Win32 message loop that owns one hook: the hook is installed on this thread, its callbacks
/// run here (out-of-context WinEvent hooks and low-level hooks need a pumping thread), and it is removed when
/// the loop ends. Disposing ends the loop.
/// </summary>
internal sealed class HookThread : IDisposable
{
    private const int StartTimeoutMs = 5000;

    private readonly Thread thread;
    private readonly ManualResetEventSlim started = new(false);
    private uint threadId;
    private string? error;

    /// <summary>Starts the thread and installs the hook. Throws <see cref="RunAbortedException"/> when the hook cannot be installed.</summary>
    /// <param name="name">What the hook is, for messages.</param>
    /// <param name="install">Installs the hook on the calling thread; returns its handle (0 on failure) and the Win32 error.</param>
    /// <param name="uninstall">Removes the hook.</param>
    public HookThread(string name, Func<(nint Hook, int Error)> install, Action<nint> uninstall)
    {
        thread = new Thread(() => Run(name, install, uninstall)) { IsBackground = true, Name = "TouchTest " + name };
        thread.Start();
        if (!started.Wait(StartTimeoutMs))
        {
            throw new RunAbortedException($"{name}: the hook thread did not start");
        }

        if (error != null)
        {
            thread.Join(StartTimeoutMs);
            throw new RunAbortedException(error);
        }
    }

    private void Run(string name, Func<(nint Hook, int Error)> install, Action<nint> uninstall)
    {
        threadId = GetCurrentThreadId();
        _ = PeekMessage(out _, 0, 0, 0, PM_NOREMOVE); // creates the message queue before anyone posts to it
        (nint hook, int installError) = install();
        if (hook == 0)
        {
            error = string.Create(CultureInfo.InvariantCulture, $"{name}: the hook could not be installed (Win32 error {installError})");
            started.Set();
            return;
        }

        started.Set();
        try
        {
            while (GetMessage(out MSG message, 0, 0, 0) > 0)
            {
                _ = TranslateMessage(in message);
                _ = DispatchMessage(in message);
            }
        }
        finally
        {
            uninstall(hook);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (thread.IsAlive)
        {
            _ = PostThreadMessage(threadId, WM_QUIT, 0, 0);
            thread.Join(StartTimeoutMs);
        }

        started.Dispose();
    }
}

/// <summary>A foreground change seen by <see cref="ForegroundWatcher"/>.</summary>
/// <param name="Timestamp">When the event arrived (<see cref="Stopwatch.GetTimestamp"/>).</param>
/// <param name="Window">The new foreground window.</param>
/// <param name="Description">Class and process of the window, taken when the event arrived.</param>
internal sealed record ForegroundChange(long Timestamp, nint Window, string Description);

/// <summary>
/// Records every change of the foreground window (WinEvent EVENT_SYSTEM_FOREGROUND), so that even a short
/// activation of another window during a test is noticed, not only the state at the moments the harness looks.
/// </summary>
internal sealed unsafe class ForegroundWatcher : IDisposable
{
    private static ForegroundWatcher? current;

    private readonly nint target;
    private readonly Lock gate = new();
    private readonly List<ForegroundChange> changes = [];
    private readonly HookThread hookThread;

    /// <summary>Starts watching. <paramref name="target"/> is the window that is supposed to stay in the foreground.</summary>
    public ForegroundWatcher(nint target)
    {
        this.target = target;
        current = this;
        hookThread = new HookThread(
            "foreground watcher (WinEvent hook)",
            static () =>
            {
                var callback = (delegate* unmanaged[Stdcall]<nint, uint, nint, int, int, uint, uint, void>)&OnEvent;
                nint hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, 0, (nint)callback, 0, 0, WINEVENT_OUTOFCONTEXT);
                return (hook, hook == 0 ? Marshal.GetLastPInvokeError() : 0);
            },
            static hook => UnhookWinEvent(hook));
    }

    /// <summary>The foreground changes to windows other than the target since <paramref name="timestamp"/>.</summary>
    public IReadOnlyList<ForegroundChange> LostSince(long timestamp)
    {
        lock (gate)
        {
            return [.. changes.Where(change => change.Timestamp >= timestamp && change.Window != target)];
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        hookThread.Dispose();
        if (current == this)
        {
            current = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnEvent(nint hook, uint eventType, nint window, int objectId, int childId, uint eventThread, uint eventTime)
    {
        if (current is not { } watcher)
        {
            return;
        }

        // An exception must not leave a native callback: it would end the process.
        string description;
        try
        {
            description = Display.Window(window);
        }
        catch (Exception ex)
        {
            description = string.Create(CultureInfo.InvariantCulture, $"window 0x{window:X} (not described: {ex.Message})");
        }

        watcher.Record(window, description);
    }

    private void Record(nint window, string description)
    {
        var change = new ForegroundChange(Stopwatch.GetTimestamp(), window, description);
        lock (gate)
        {
            changes.Add(change);
        }
    }
}

/// <summary>Left-button events seen by <see cref="MouseClickCounter"/>.</summary>
/// <param name="InjectedDowns">Injected left-button downs that are not the harness's own and not promoted from touch or pen.</param>
/// <param name="InjectedUps">Injected left-button ups of the same kind.</param>
/// <param name="PromotedFromTouch">Left-button events promoted from touch or pen (dwExtraInfo signature 0xFF5157xx).</param>
/// <param name="Physical">Left-button events that were not injected (someone used a real mouse).</param>
/// <param name="Own">Left-button events of the harness itself.</param>
/// <param name="ExtraInfos">The distinct dwExtraInfo values of the counted injected events.</param>
internal sealed record ClickCounts(int InjectedDowns, int InjectedUps, int PromotedFromTouch, int Physical, int Own, IReadOnlyList<nuint> ExtraInfos)
{
    /// <inheritdoc />
    public override string ToString() => string.Create(
        CultureInfo.InvariantCulture,
        $"injected {InjectedDowns} down / {InjectedUps} up (dwExtraInfo {(ExtraInfos.Count == 0 ? "-" : string.Join(", ", ExtraInfos.Select(e => $"0x{e:X}")))}), promoted from touch {PromotedFromTouch}, physical {Physical}, harness {Own}");
}

/// <summary>
/// Counts left-button events with a low-level mouse hook (WH_MOUSE_LL) while it exists. Only injected events
/// count as clicks of the app; events promoted from touch and the harness's own events are reported separately.
/// Create it right before the action and dispose it right after: the hook sees every mouse event of the desktop.
/// </summary>
internal sealed unsafe class MouseClickCounter : IDisposable
{
    private const uint TouchSignatureMask = 0xFFFFFF00;
    private const uint TouchSignature = 0xFF515700;

    private static MouseClickCounter? current;

    private readonly Lock gate = new();
    private readonly List<nuint> extraInfos = [];
    private readonly HookThread hookThread;
    private int injectedDowns;
    private int injectedUps;
    private int promoted;
    private int physical;
    private int own;

    /// <summary>Installs the hook.</summary>
    public MouseClickCounter()
    {
        current = this;
        hookThread = new HookThread(
            "mouse click counter (WH_MOUSE_LL)",
            static () =>
            {
                var callback = (delegate* unmanaged[Stdcall]<int, nint, nint, nint>)&OnMouse;
                nint hook = SetWindowsHookEx(WH_MOUSE_LL, (nint)callback, GetModuleHandle(0), 0);
                return (hook, hook == 0 ? Marshal.GetLastPInvokeError() : 0);
            },
            static hook => UnhookWindowsHookEx(hook));
    }

    /// <summary>The counts so far.</summary>
    public ClickCounts Snapshot()
    {
        lock (gate)
        {
            return new ClickCounts(injectedDowns, injectedUps, promoted, physical, own, [.. extraInfos]);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        hookThread.Dispose();
        if (current == this)
        {
            current = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint OnMouse(int code, nint wParam, nint lParam)
    {
        if (code >= 0 && current is { } counter && wParam is WM_LBUTTONDOWN or WM_LBUTTONUP)
        {
            counter.Record(wParam == WM_LBUTTONDOWN, *(MSLLHOOKSTRUCT*)lParam);
        }

        return CallNextHookEx(0, code, wParam, lParam);
    }

    private void Record(bool down, MSLLHOOKSTRUCT info)
    {
        lock (gate)
        {
            if (((uint)info.dwExtraInfo & TouchSignatureMask) == TouchSignature)
            {
                promoted++;
            }
            else if (info.dwExtraInfo == MouseInjector.Signature)
            {
                own++;
            }
            else if ((info.flags & LLMHF_INJECTED) == 0)
            {
                physical++;
            }
            else
            {
                if (down)
                {
                    injectedDowns++;
                }
                else
                {
                    injectedUps++;
                }

                if (!extraInfos.Contains(info.dwExtraInfo))
                {
                    extraInfos.Add(info.dwExtraInfo);
                }
            }
        }
    }
}
