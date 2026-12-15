using System.Diagnostics;
using static OnScreenKeyboard.Docking.Interop.NativeMethods;

namespace OnScreenKeyboard.Docking;

/// <summary>
/// Docks a window to the bottom edge of its monitor as a Win32 appbar ("push" mode): the shell
/// reserves the strip the way it does for the taskbar, so the work area shrinks and maximised
/// windows end above the docked window.
/// </summary>
/// <remarks>
/// <para>
/// The class negotiates the reserved rectangle with the shell and reports it; it never moves, shows,
/// activates or re-orders the window. The owner moves the window to the rectangle returned by
/// <see cref="Dock"/> and to every rectangle delivered through <see cref="BoundsChanged"/>, without
/// activating it (<c>SetWindowPos</c> with <c>SWP_NOACTIVATE</c>). The owner may also let the window reach
/// further down than the strip, over the taskbar right below it (see <see cref="ReachBeyondStrip"/> and
/// <see cref="TaskbarCover"/>): only the strip is reserved.
/// </para>
/// <para>
/// All rectangles are physical screen pixels, provided the window is per-monitor DPI aware. Shell and
/// monitor calls are made in the DPI awareness context of the window, so the values match the
/// coordinates that <c>SetWindowPos</c> expects for that window.
/// </para>
/// <para>
/// Threading: create the instance and call <see cref="Dock"/> and <see cref="HandleMessage"/> on the
/// thread that owns the window. <see cref="Undock"/> and <see cref="Dispose"/> are meant for that
/// thread as well, but only send <c>ABM_REMOVE</c> and are safe from any thread, which makes them usable
/// from a process-exit handler. Every shell call is a synchronous message to Explorer that waits while
/// Explorer is busy, so the calls that need no answer (<c>ABM_REMOVE</c>, <c>ABM_WINDOWPOSCHANGED</c>,
/// <c>ABM_ACTIVATE</c>) go out from a thread of their own, in order: hiding, moving or closing the window
/// never waits for Explorer. The calls that need an answer (docking and re-negotiating) are made only
/// while Explorer answers: when its taskbar does not answer an empty message within 200 ms, or the
/// queued calls do not get through within a second, <see cref="Dock"/> fails and a re-negotiation is
/// skipped (<see cref="ShellLooksReady"/> tells when trying again makes sense). Windows 11 applies the
/// new work area a moment after the call has returned (some tens to a few hundred milliseconds), not
/// during it.
/// </para>
/// <para>
/// Lifetime: the space stays reserved for as long as the window is docked, also while the window is
/// hidden, so undock when the window is hidden. Call <see cref="Undock"/> or <see cref="Dispose"/>
/// before the window is destroyed;
/// <see cref="HandleMessage"/> also undocks when it sees <c>WM_DESTROY</c>. If the process dies without
/// <c>ABM_REMOVE</c>, Windows removes the appbar when the HWND is destroyed, so a crash does not leave
/// the screen space reserved for good.
/// </para>
/// <para>
/// Elevated and uiAccess processes: the shell posts the appbar callback from Explorer, which runs at a
/// lower integrity level, so <see cref="Dock"/> allows the callback message, the shell's
/// <c>TaskbarCreated</c> broadcast, and <c>WM_SETTINGCHANGE</c> and <c>WM_DISPLAYCHANGE</c> (which the
/// docked window follows, see <see cref="HandleMessage"/>) through the window's UIPI message filter
/// (<c>ChangeWindowMessageFilterEx</c>). <see cref="Undock"/> resets the filter for the callback
/// message and leaves the other three allowed, because the owner may rely on them for other purposes
/// (a notification icon, or following the work area while not docked, for example); they only make a
/// window look at the screen again.
/// </para>
/// <para>
/// Use one instance per window. After <see cref="Undock"/> no <see cref="FullScreenAppChanged"/>
/// notification arrives any more: an owner that dropped topmost for a full-screen app restores it itself.
/// The window can be undocked by the class itself too: by a failed <see cref="Dock"/>, and when the
/// taskbar of a restarted Explorer does not answer in time (the owner then docks again).
/// </para>
/// </remarks>
public sealed class AppBarDock : IDisposable
{
    /// <summary>
    /// Upper bound for the negotiation passes of one request. A second pass only runs when a window
    /// message asked for a re-negotiation while the first one was talking to the shell.
    /// </summary>
    private const int MaxNegotiationPasses = 4;

    private static readonly uint s_callbackMessage = RegisterWindowMessageW("OnScreenKeyboard.Docking.AppBarCallback");
    private static readonly uint s_taskbarCreatedMessage = RegisterWindowMessageW("TaskbarCreated");

    /// <summary>How long a call that needs an answer waits for the queued calls to get through first.</summary>
    private static readonly TimeSpan s_queueWait = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long the taskbar may take to answer an empty message before a call that needs an answer is
    /// skipped (milliseconds). Explorer normally answers within a millisecond; Windows only calls a
    /// window hung after five seconds, far too long to keep a keyboard waiting.
    /// </summary>
    private const uint ProbeTimeoutMs = 200;

    private readonly nint _hwnd;
    private readonly AppBarEdge _edge;
    private readonly ShellQueue _queue = new();

    private bool _registered;
    private int _heightPx;

    /// <summary>The rectangle last passed to <c>ABM_SETPOS</c>, before the shell adjusted it.</summary>
    private RECT _requested;

    /// <summary>The rectangle the shell granted in answer to <see cref="_requested"/>.</summary>
    private PixelRect _bounds;

    /// <summary>How far the window reaches beyond <see cref="_bounds"/> (see <see cref="Reach"/>).</summary>
    private int _reach;

    private bool _negotiating;
    private bool _renegotiationPending;
    private bool _commitPending;

    /// <summary>What <see cref="FullScreenAppChanged"/> reported last; null when nothing since the registration.</summary>
    private bool? _fullScreenAppOpen;
    private bool _disposed;

    /// <summary>
    /// Creates the dock for a window. Nothing is registered with the shell until <see cref="Dock"/> is called.
    /// </summary>
    /// <param name="hwnd">
    /// The top-level window to dock. Create and use the instance on the thread that owns this window.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="hwnd"/> is zero.</exception>
    public AppBarDock(nint hwnd)
        : this(hwnd, AppBarEdge.Bottom)
    {
    }

    private AppBarDock(nint hwnd, AppBarEdge edge)
    {
        if (hwnd == 0)
        {
            throw new ArgumentException("A window handle is required.", nameof(hwnd));
        }

        _hwnd = hwnd;
        _edge = edge;
    }

    /// <summary>
    /// Raised when the reserved rectangle changed without a call to <see cref="Dock"/>: the taskbar moved,
    /// was resized or switched auto-hide, another appbar on the same edge changed, or the resolution or
    /// DPI changed. The owner must move the window to the rectangle. Raised from
    /// <see cref="HandleMessage"/>, on the window's thread, and only when the rectangle really differs,
    /// so moving the window in the handler cannot start a negotiation loop.
    /// </summary>
    public event Action<PixelRect>? BoundsChanged;

    /// <summary>
    /// Raised when a full-screen application opened (<see langword="true"/>) or closed
    /// (<see langword="false"/>) on the monitor of the docked window. The owner may drop topmost while one
    /// is open and restore it afterwards. Raised from <see cref="HandleMessage"/>, on transitions, and for
    /// the first notification after every registration: what was open before it is not known (a
    /// full-screen application may have closed while the window was not docked).
    /// </summary>
    public event Action<bool>? FullScreenAppChanged;

    /// <summary><see langword="true"/> while the window is registered as an appbar and reserves screen space.</summary>
    public bool IsDocked => Volatile.Read(ref _registered);

    /// <summary>
    /// <see langword="true"/> when <see cref="Dock"/> would most likely get its answer at once: the shell's
    /// taskbar exists, Windows does not consider it hung, and no message of this instance is still waiting
    /// to get through. Sends nothing, so it is cheap enough for a timer that waits for Explorer to recover.
    /// </summary>
    public bool ShellLooksReady
    {
        get
        {
            nint taskbar = FindWindowW("Shell_TrayWnd", null);
            return taskbar != 0 && !IsHungAppWindow(taskbar) && _queue.IsIdle;
        }
    }

    /// <summary>
    /// The reserved rectangle in physical screen pixels while docked; an empty rectangle otherwise.
    /// </summary>
    public PixelRect Bounds => IsDocked ? _bounds : default;

    /// <summary>
    /// Optional: how far the window reaches beyond its strip, over a bar right outside it (the taskbar the window
    /// covers). Called in every negotiation, after <c>ABM_QUERYPOS</c>, with the coordinate of the outer side of the
    /// place the shell offered (the bottom of the strip for the bottom edge). Returns the pixels of the window that
    /// lie beyond that side, or 0. The strip then reserves only the rest of the height given to <see cref="Dock"/>
    /// (see <see cref="StripThickness"/>), in the same negotiation: when the bar changes (it now hides by itself,
    /// say), the strip gets its new size at once, and the work area changes only once.
    /// </summary>
    /// <remarks>
    /// Called on the window's thread, in the window's DPI awareness context, while the shell is being asked. It
    /// must only read (it must not call the dock, and should not send messages to other programs), and must not
    /// throw. <see langword="null"/> (the default): the window never reaches beyond its strip.
    /// </remarks>
    public Func<int, int>? ReachBeyondStrip { get; set; }

    /// <summary>
    /// How far the window reaches beyond <see cref="Bounds"/>, as <see cref="ReachBeyondStrip"/> told the last
    /// negotiation: the window then spans the strip and this many pixels past its outer side, and is as high as
    /// the height given to <see cref="Dock"/>. 0 when it does not reach beyond, and when not docked.
    /// </summary>
    public int Reach => IsDocked ? _reach : 0;

    /// <summary>
    /// The thickness of the strip for a window of <paramref name="heightPx"/> pixels of which
    /// <paramref name="reachPx"/> lie beyond the strip (see <see cref="ReachBeyondStrip"/>): the rest of the
    /// height. The whole height when the reach is not between 0 and the height: no strip would be left.
    /// </summary>
    /// <param name="heightPx">The window's height at the edge.</param>
    /// <param name="reachPx">The part of it that lies beyond the strip.</param>
    public static int StripThickness(int heightPx, int reachPx) =>
        reachPx > 0 && reachPx < heightPx ? heightPx - reachPx : heightPx;

    /// <summary>
    /// Reserves a strip at the bottom edge of the monitor the window is on, over the full width of that monitor,
    /// for a window of <paramref name="heightPx"/> pixels, and returns the strip. The strip is that high, less the
    /// part of the window that lies beyond it (see <see cref="ReachBeyondStrip"/> and <see cref="Reach"/>): the
    /// owner moves the window to the strip, reaching that far past it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The first call registers the window as an appbar. Every call negotiates the position with the shell:
    /// a taskbar or an earlier appbar on the same edge keeps its place and the strip is put directly above
    /// it; an auto-hide taskbar reserves no space, so the strip then starts at the monitor edge. Calling the
    /// method again, with the same or another height, re-negotiates in place; to dock on another monitor,
    /// move the window there first.
    /// </para>
    /// <para>
    /// A height larger than the monitor is limited to the space the monitor has, so check the returned
    /// <see cref="PixelRect.Height"/>.
    /// </para>
    /// <para>
    /// If the method is called from a message handler that runs while another negotiation of this instance
    /// is still talking to the shell, the new height is taken over by that running negotiation and the
    /// current <see cref="Bounds"/> are returned (empty during the very first negotiation); the final
    /// rectangle then arrives as the return value of the outer call or through <see cref="BoundsChanged"/>.
    /// </para>
    /// </remarks>
    /// <param name="heightPx">
    /// The height of the window at the edge in physical pixels; greater than zero. Without
    /// <see cref="ReachBeyondStrip"/> this is the height of the strip.
    /// </param>
    /// <returns>The reserved rectangle in physical screen pixels.</returns>
    /// <exception cref="ObjectDisposedException">The instance was disposed.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="heightPx"/> is zero or negative.</exception>
    /// <exception cref="InvalidOperationException">
    /// The window no longer exists, the call was made on a thread that does not own the window, the shell
    /// does not answer (its taskbar is hung), the shell did not accept the appbar (Explorer is not
    /// running, or the window is already registered as an appbar by other code), or the window was
    /// undocked while the shell was being asked (by a message handled meanwhile). The window is not
    /// docked afterwards.
    /// </exception>
    public PixelRect Dock(int heightPx)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(heightPx);
        EnsureCalledOnWindowThread();

        if (_negotiating)
        {
            _heightPx = heightPx;
            _renegotiationPending = true;
            _commitPending = true;
            return Bounds;
        }

        bool wasDocked = IsDocked;
        if (!ShellAnswers())
        {
            Undock();
            throw new InvalidOperationException("The shell does not answer: Explorer is busy or hung.");
        }

        if (wasDocked && !IsDocked)
        {
            // While waiting for the shell, a message handler undocked the window (it hid it, say): that
            // wins. Registering again here would reserve the space for a window that is gone.
            throw new InvalidOperationException("The window was undocked while the shell was being asked.");
        }

        _negotiating = true;
        try
        {
            if (!IsDocked)
            {
                Register();
            }

            _heightPx = heightPx;
            Negotiate(commitAlways: true);
        }
        finally
        {
            _negotiating = false;
        }

        PixelRect bounds = Bounds;
        if (bounds.IsEmpty)
        {
            Undock();
            throw new InvalidOperationException("The shell did not assign a screen rectangle to the appbar.");
        }

        return bounds;
    }

    /// <summary>
    /// Removes the appbar (<c>ABM_REMOVE</c>): the shell gives the screen space back to the work area.
    /// The window itself is left where it is. Safe when not docked, safe to call more than once, and safe
    /// during process exit, also when the window was already destroyed. Returns at once: the message goes
    /// out from the queue's thread, so a busy Explorer does not hold up the caller.
    /// </summary>
    public void Undock()
    {
        if (!Interlocked.Exchange(ref _registered, false))
        {
            return;
        }

        APPBARDATA data = CreateData();
        _queue.Post(() => SHAppBarMessage(ABM_REMOVE, ref data));
        ChangeWindowMessageFilterEx(_hwnd, s_callbackMessage, MSGFLT_RESET, 0);

        _bounds = default;
        _reach = 0;
        _requested = default;
        _heightPx = 0;
        _fullScreenAppOpen = null;
    }

    /// <summary>
    /// Processes a window message of the docked window. The owner forwards every message of the window,
    /// from its window procedure, before its own handling.
    /// </summary>
    /// <remarks>
    /// While docked the method reacts to the appbar callback (<c>ABN_POSCHANGED</c>: re-negotiate;
    /// <c>ABN_STATECHANGE</c>: check the position; <c>ABN_FULLSCREENAPP</c>: raise
    /// <see cref="FullScreenAppChanged"/>), to <c>WM_WINDOWPOSCHANGED</c> (<c>ABM_WINDOWPOSCHANGED</c>) and
    /// <c>WM_ACTIVATE</c> (<c>ABM_ACTIVATE</c>) as the AppBar documentation requires, to
    /// <c>WM_DISPLAYCHANGE</c>, <c>WM_DPICHANGED</c> and <c>WM_SETTINGCHANGE</c> with <c>SPI_SETWORKAREA</c>
    /// (re-negotiate), to the shell's <c>TaskbarCreated</c> broadcast (register again after an Explorer
    /// restart) and to <c>WM_DESTROY</c> (undock). <c>WM_WINDOWPOSCHANGED</c> never starts a negotiation, and
    /// <see cref="BoundsChanged"/> is only raised for a rectangle that differs from the current one.
    /// </remarks>
    /// <param name="msg">The message identifier.</param>
    /// <param name="wParam">The message's <c>wParam</c>.</param>
    /// <param name="lParam">The message's <c>lParam</c>.</param>
    /// <returns>
    /// <see langword="true"/> when the message was the appbar callback: it is private to this class and the
    /// owner should not process it further. <see langword="false"/> for every other message, including the
    /// ones the method reacted to: the owner handles those as usual.
    /// </returns>
    public bool HandleMessage(int msg, nint wParam, nint lParam)
    {
        uint message = unchecked((uint)msg);
        if (message == s_callbackMessage)
        {
            if (IsDocked)
            {
                OnShellNotification(unchecked((uint)wParam), lParam);
            }

            return true;
        }

        if (!IsDocked)
        {
            return false;
        }

        switch (message)
        {
            case WM_WINDOWPOSCHANGED:
                NotifyShell(ABM_WINDOWPOSCHANGED, 0);
                break;

            case WM_ACTIVATE:
                NotifyShell(ABM_ACTIVATE, (unchecked((uint)wParam) & 0xFFFF) != WA_INACTIVE ? 1 : 0);
                break;

            case WM_DISPLAYCHANGE:
            case WM_DPICHANGED:
                Renegotiate(commitAlways: true);
                break;

            case WM_SETTINGCHANGE when wParam == (nint)SPI_SETWORKAREA:
                // Also arrives after every ABM_SETPOS of this instance, so only act when the answer differs.
                Renegotiate(commitAlways: false);
                break;

            case WM_DESTROY:
                Undock();
                break;

            default:
                if (message == s_taskbarCreatedMessage)
                {
                    OnTaskbarCreated();
                }

                break;
        }

        return false;
    }

    /// <summary>
    /// Undocks like <see cref="Undock"/>, then gives the shell up to a second to take the message, so
    /// that the space is given back before the process ends. Safe to call more than once.
    /// </summary>
    public void Dispose()
    {
        _disposed = true;
        Undock();
        _queue.WaitIdle(s_queueWait);
    }

    private void OnShellNotification(uint notification, nint lParam)
    {
        switch (notification)
        {
            case ABN_POSCHANGED:
                Renegotiate(commitAlways: true);
                break;

            case ABN_STATECHANGE:
                Renegotiate(commitAlways: false);
                break;

            case ABN_FULLSCREENAPP:
                bool open = lParam != 0;
                if (open != _fullScreenAppOpen)
                {
                    _fullScreenAppOpen = open;
                    FullScreenAppChanged?.Invoke(open);
                }

                break;
        }
    }

    /// <summary>
    /// Handles the <c>TaskbarCreated</c> broadcast. A taskbar of a restarted Explorer has no record of this
    /// appbar and accepts the registration; a taskbar that only rebuilt itself still has the record and
    /// refuses it. In both cases the position is then committed again.
    /// </summary>
    /// <remarks>
    /// A new taskbar that does not answer yet (Explorer is still starting, and every program is adding its
    /// notification icon again) cannot take the registration now, and nothing would send it later: the
    /// window is undocked instead. The owner sees that (<see cref="IsDocked"/>, while handling this same
    /// broadcast) and docks again once the shell answers. The queued <c>ABM_REMOVE</c> is harmless for a
    /// taskbar that has no record, and clears the record a rebuilt one kept.
    /// </remarks>
    private void OnTaskbarCreated()
    {
        if (!ShellAnswers())
        {
            Undock();
            return;
        }

        APPBARDATA data = CreateData();
        data.uCallbackMessage = s_callbackMessage;
        SHAppBarMessage(ABM_NEW, ref data);

        // The new taskbar knows no position yet: commit it, also when the rectangle is the one sent before
        // (and at the next chance, should this negotiation be skipped).
        _requested = default;
        Renegotiate(commitAlways: true);
    }

    private void Register()
    {
        if (s_callbackMessage == 0)
        {
            throw new InvalidOperationException("The appbar callback message could not be registered.");
        }

        APPBARDATA data = CreateData();
        data.uCallbackMessage = s_callbackMessage;
        if (SHAppBarMessage(ABM_NEW, ref data) == 0)
        {
            throw new InvalidOperationException(
                "The shell did not accept the appbar: Explorer is not running, or the window is already registered as an appbar.");
        }

        Volatile.Write(ref _registered, true);

        // Explorer runs at a lower integrity level than a uiAccess or elevated process: without these
        // entries UIPI silently drops the callback and the TaskbarCreated broadcast. The same goes for
        // the work-area change Explorer broadcasts when the taskbar moves, and for the display change a
        // program of the user's broadcasts after changing the monitors: the docked window would keep a
        // strip of the screen that no longer fits.
        ChangeWindowMessageFilterEx(_hwnd, s_callbackMessage, MSGFLT_ALLOW, 0);
        if (s_taskbarCreatedMessage != 0)
        {
            ChangeWindowMessageFilterEx(_hwnd, s_taskbarCreatedMessage, MSGFLT_ALLOW, 0);
        }

        ChangeWindowMessageFilterEx(_hwnd, WM_SETTINGCHANGE, MSGFLT_ALLOW, 0);
        ChangeWindowMessageFilterEx(_hwnd, WM_DISPLAYCHANGE, MSGFLT_ALLOW, 0);
    }

    /// <summary>
    /// Re-negotiates in answer to a window message and raises <see cref="BoundsChanged"/> when the outcome
    /// differs. A request that arrives while a negotiation is talking to the shell (its cross-process calls
    /// dispatch incoming sent messages) is noted and served by that negotiation.
    /// </summary>
    private void Renegotiate(bool commitAlways)
    {
        if (_negotiating)
        {
            _renegotiationPending = true;
            _commitPending |= commitAlways;
            return;
        }

        if (!ShellAnswers())
        {
            // Explorer is busy or hung: the next window message or shell notification tries again. A
            // position that had to be committed is then committed, even if the rectangle is the same.
            if (commitAlways)
            {
                _requested = default;
            }

            return;
        }

        PixelRect before = _bounds;
        _negotiating = true;
        try
        {
            Negotiate(commitAlways);
        }
        finally
        {
            _negotiating = false;
        }

        PixelRect bounds = Bounds;
        if (IsDocked && bounds != before)
        {
            BoundsChanged?.Invoke(bounds);
        }
    }

    private void Negotiate(bool commitAlways)
    {
        using ThreadDpiScope dpi = new(_hwnd);
        for (int pass = 0; pass < MaxNegotiationPasses; pass++)
        {
            _renegotiationPending = false;
            _commitPending = false;
            NegotiateOnce(commitAlways);
            if (!_renegotiationPending)
            {
                break;
            }

            commitAlways = _commitPending;
        }

        _renegotiationPending = false;
        _commitPending = false;
    }

    /// <summary>
    /// One <c>ABM_QUERYPOS</c> / <c>ABM_SETPOS</c> round for the monitor the window is on.
    /// </summary>
    /// <param name="commitAlways">
    /// <see langword="true"/> to send <c>ABM_SETPOS</c> in any case; <see langword="false"/> to send it only
    /// when the rectangle to request differs from the one requested last.
    /// </param>
    private unsafe void NegotiateOnce(bool commitAlways)
    {
        MONITORINFO monitor = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (!GetMonitorInfoW(MonitorFromWindow(_hwnd, MONITOR_DEFAULTTONEAREST), ref monitor))
        {
            return;
        }

        int height = Math.Min(_heightPx, monitor.rcMonitor.Bottom - monitor.rcMonitor.Top);

        APPBARDATA data = CreateData();
        data.uEdge = (uint)_edge;
        data.rc = EdgeStrip(monitor.rcMonitor, monitor.rcMonitor, height);
        SHAppBarMessage(ABM_QUERYPOS, ref data);
        if (!IsDocked)
        {
            return;
        }

        // The shell moved the rectangle away from whatever already holds the edge (the taskbar, earlier
        // appbars). Its outer side is now final; the thickness is measured from there. A window that reaches
        // past that side (over the taskbar there) reserves only the rest of its height.
        int outerSide = _edge == AppBarEdge.Top ? data.rc.Top : data.rc.Bottom;
        int thickness = StripThickness(height, ReachBeyondStrip?.Invoke(outerSide) ?? 0);
        data.rc = EdgeStrip(data.rc, monitor.rcMonitor, thickness);
        RECT requested = data.rc;
        if (!commitAlways && SameRect(requested, _requested))
        {
            return;
        }

        SHAppBarMessage(ABM_SETPOS, ref data);
        if (!IsDocked)
        {
            return;
        }

        _requested = requested;
        _bounds = new PixelRect(data.rc.Left, data.rc.Top, data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top);
        _reach = height - thickness;
    }

    /// <summary>
    /// Returns the strip of the given thickness that lies against the docking edge of <paramref name="area"/>,
    /// kept inside <paramref name="monitor"/>.
    /// </summary>
    private RECT EdgeStrip(RECT area, RECT monitor, int thickness)
    {
        RECT strip = area;
        if (_edge == AppBarEdge.Top)
        {
            strip.Bottom = Math.Min(area.Top + thickness, monitor.Bottom);
        }
        else
        {
            strip.Top = Math.Max(area.Bottom - thickness, monitor.Top);
        }

        return strip;
    }

    /// <summary>Sends a notification-only appbar message that carries no rectangle, from the queue's thread.</summary>
    private void NotifyShell(uint appBarMessage, nint lParam)
    {
        APPBARDATA data = CreateData();
        data.lParam = lParam;
        _queue.Post(() => SHAppBarMessage(appBarMessage, ref data));
    }

    /// <summary>
    /// True when a call that needs an answer may be made now: Explorer's taskbar answers an empty message
    /// quickly, and the calls queued before have got through (so the shell sees every call in order).
    /// Without a taskbar the call is made anyway and fails the usual way (Explorer is not running).
    /// </summary>
    private bool ShellAnswers()
    {
        nint taskbar = FindWindowW("Shell_TrayWnd", null);
        if (taskbar != 0
            && (IsHungAppWindow(taskbar) || SendMessageTimeoutW(taskbar, WM_NULL, 0, 0, SMTO_ABORTIFHUNG, ProbeTimeoutMs, out _) == 0))
        {
            return false;
        }

        return _queue.WaitIdle(s_queueWait);
    }

    private unsafe APPBARDATA CreateData()
    {
        Debug.Assert(sizeof(APPBARDATA) == (nint.Size == 8 ? 48 : 36), "APPBARDATA does not match the layout in shellapi.h.");
        return new APPBARDATA { cbSize = (uint)sizeof(APPBARDATA), hWnd = _hwnd };
    }

    private void EnsureCalledOnWindowThread()
    {
        uint windowThread = GetWindowThreadProcessId(_hwnd, out _);
        if (windowThread == 0)
        {
            throw new InvalidOperationException("The window to dock no longer exists.");
        }

        if (windowThread != GetCurrentThreadId())
        {
            throw new InvalidOperationException("Dock must be called on the thread that owns the window.");
        }
    }

    private static bool SameRect(RECT a, RECT b) =>
        a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;

    /// <summary>
    /// A thread of its own that sends the appbar messages which need no answer, one after the other in
    /// the order they were queued. It is started with the first message and lives as long as the process
    /// (a background thread: it never keeps the process alive).
    /// </summary>
    private sealed class ShellQueue
    {
        // A plain object, not System.Threading.Lock: Monitor.Wait and Pulse need the monitor of the object.
        private readonly object _gate = new();
        private readonly Queue<Action> _work = new();
        private Thread? _thread;

        /// <summary>Messages queued or being sent.</summary>
        private int _pending;

        /// <summary>True when every queued message was sent.</summary>
        public bool IsIdle
        {
            get
            {
                lock (_gate)
                {
                    return _pending == 0;
                }
            }
        }

        public void Post(Action send)
        {
            lock (_gate)
            {
                _work.Enqueue(send);
                _pending++;
                if (_thread is null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "AppBar shell messages" };
                    _thread.Start();
                }

                Monitor.PulseAll(_gate);
            }
        }

        /// <summary>Waits until every queued message was sent; false when that did not happen within <paramref name="timeout"/>.</summary>
        public bool WaitIdle(TimeSpan timeout)
        {
            long deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
            lock (_gate)
            {
                while (_pending > 0)
                {
                    long left = deadline - Environment.TickCount64;
                    if (left <= 0)
                    {
                        return false;
                    }

                    Monitor.Wait(_gate, (int)left);
                }

                return true;
            }
        }

        private void Run()
        {
            while (true)
            {
                Action send;
                lock (_gate)
                {
                    while (_work.Count == 0)
                    {
                        Monitor.Wait(_gate);
                    }

                    send = _work.Dequeue();
                }

                try
                {
                    send();
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // A notification that could not be sent changes nothing; the next one may get through.
                    Debug.WriteLine($"AppBar shell message failed: {ex.Message}");
                }

                lock (_gate)
                {
                    _pending--;
                    Monitor.PulseAll(_gate);
                }
            }
        }
    }

    /// <summary>
    /// Switches the calling thread to the DPI awareness context of a window for the duration of a
    /// negotiation, so that monitor and appbar rectangles are in the coordinates of that window (physical
    /// pixels for a per-monitor aware window) whatever context the caller happens to run in.
    /// </summary>
    private readonly ref struct ThreadDpiScope
    {
        private readonly nint _previous;

        public ThreadDpiScope(nint hwnd)
        {
            nint context = GetWindowDpiAwarenessContext(hwnd);
            _previous = context != 0 ? SetThreadDpiAwarenessContext(context) : 0;
        }

        public void Dispose()
        {
            if (_previous != 0)
            {
                SetThreadDpiAwarenessContext(_previous);
            }
        }
    }
}
