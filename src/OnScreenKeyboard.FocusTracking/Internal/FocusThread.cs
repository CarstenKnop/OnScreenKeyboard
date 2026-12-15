using System.Diagnostics;
using System.Runtime.InteropServices;
using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>One evaluation of the focus, for diagnostics.</summary>
/// <param name="Source"><c>event</c> for a UI Automation focus event, <c>query</c> for a look of the watcher's own (start, after a tap, settling).</param>
/// <param name="Arrived">When the focus event arrived or the query started (<see cref="Clock.Now"/>).</param>
/// <param name="Evaluated">When the evaluation was complete.</param>
/// <param name="Verdict">
/// <c>editable</c>, <c>not editable</c>, <c>ignored</c>, or <c>unconfirmed</c> for a focus event whose
/// element does not have keyboard focus (the real focus is looked at instead).
/// </param>
/// <param name="ProcessId">The process that owns the focused element.</param>
/// <param name="ProcessName">Its executable name without extension.</param>
/// <param name="Description">Control type, framework, class and patterns; no element names.</param>
/// <param name="Name">The accessible name of an editable element; empty otherwise.</param>
/// <param name="FieldBounds">Where a tap must land while taps must hit the field (<see cref="FocusEvaluation.FieldBounds"/>); null otherwise.</param>
internal sealed record FocusTrace(
    string Source,
    TimeSpan Arrived,
    TimeSpan Evaluated,
    string Verdict,
    uint ProcessId,
    string ProcessName,
    string Description,
    string Name,
    ScreenRect? FieldBounds = null);

/// <summary>
/// The focus thread: a multithreaded-apartment thread that owns the UI Automation client and the
/// focus-changed registration, evaluates focus events and touch gestures one at a time and drives the
/// <see cref="FocusStateMachine"/>. The UI Automation callback only queues the element pointer, so
/// UI Automation's own threads are never held up, and no work happens on the caller's UI thread.
/// </summary>
internal sealed class FocusThread : IFocusEnvironment
{
    private readonly WatcherSession _session;
    private readonly FocusEvaluator _evaluator;
    private readonly ContactTracker _tracker;
    private readonly FocusStateMachine _machine;
    private readonly Thread _thread;
    private readonly ManualResetEvent _stop = new(false);
    private readonly AutoResetEvent _work = new(false);
    private readonly object _queueGate = new();
    private readonly List<WorkItem> _queue = [];

    private UiaAutomation? _automation;
    private bool _accepting;
    private bool _waitHandlesDisposed;
    private volatile int _state = (int)WatcherComponentState.Stopped;

    /// <summary>Creates the focus thread; nothing happens before <see cref="Start"/>.</summary>
    /// <param name="session">Receives the events and settings of the watcher.</param>
    /// <param name="filter">The windows to ignore.</param>
    /// <param name="tracker">The touch gestures (read from this thread, written by the touch thread).</param>
    public FocusThread(WatcherSession session, WindowFilter filter, ContactTracker tracker)
    {
        _session = session;
        _evaluator = new FocusEvaluator(filter, element => _automation?.GetParent(element), FieldBoundsWanted, TappedRoot);
        _tracker = tracker;
        _machine = new FocusStateMachine(this);
        _thread = new Thread(Run) { IsBackground = true, Name = "OnScreenKeyboard focus tracking" };
        _thread.SetApartmentState(ApartmentState.MTA);
    }

    /// <summary>Whether the UI Automation focus-changed handler is registered.</summary>
    public WatcherComponentState State => (WatcherComponentState)_state;

    /// <summary>How long RemoveFocusChangedEventHandler took at shutdown, once the thread has ended.</summary>
    public TimeSpan? HandlerRemovalTime { get; private set; }

    /// <inheritdoc />
    public TimeSpan TouchWindow => _session.TouchWindow;

    /// <inheritdoc />
    public bool RequireTapInsideElement => _session.RequireTapInsideElement;

    /// <inheritdoc />
    public bool TapMustHitField => _session.TapMustHitField;

    /// <inheritdoc />
    public IReadOnlyList<TouchGesture> RecentGestures => _tracker.Recent;

    /// <summary>
    /// How long after a gesture ended evaluations still work out <see cref="FocusEvaluation.FieldBounds"/>:
    /// well beyond the latest look that can judge a tap (a focus event within the touch window, then the
    /// keep-open time and the liveness retries of the check that follows it, about 1.7 s), because that look
    /// may wait behind earlier UI Automation calls to an application that does not answer, each of which
    /// can take up to 2 s.
    /// </summary>
    internal static readonly TimeSpan FieldBoundsPeriod = TimeSpan.FromSeconds(10);

    /// <summary>Starts the thread.</summary>
    public void Start()
    {
        _state = (int)WatcherComponentState.Starting;
        _thread.Start();
    }

    /// <summary>
    /// Whether an evaluation is to work out <see cref="FocusEvaluation.FieldBounds"/>: only while taps must hit
    /// the field, and only while a gesture is in progress or ended within <see cref="FieldBoundsPeriod"/>,
    /// because only a tap is ever judged against the field. Focus changes by keyboard or mouse then cost no
    /// walk up the UI Automation tree, which makes cross-process calls.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="recent">The most recent gestures, newest first.</param>
    /// <param name="tapMustHitField">Whether taps must hit the field.</param>
    internal static bool FieldBoundsWanted(TimeSpan now, IReadOnlyList<TouchGesture> recent, bool tapMustHitField) =>
        tapMustHitField && recent.Count > 0 && (recent[0].Up is not { } up || now - up <= FieldBoundsPeriod);

    /// <summary>
    /// The top-level window the newest gesture went to (<see cref="TouchGesture.RootAtDown"/>) while
    /// <see cref="FieldBoundsWanted(TimeSpan, IReadOnlyList{TouchGesture}, bool)"/> holds; else 0.
    /// </summary>
    /// <param name="now">The current time.</param>
    /// <param name="recent">The most recent gestures, newest first.</param>
    /// <param name="tapMustHitField">Whether taps must hit the field.</param>
    internal static nint TappedRoot(TimeSpan now, IReadOnlyList<TouchGesture> recent, bool tapMustHitField) =>
        FieldBoundsWanted(now, recent, tapMustHitField) ? recent[0].RootAtDown : 0;

    private bool FieldBoundsWanted() => FieldBoundsWanted(Clock.Now, _tracker.Recent, _session.TapMustHitField);

    private nint TappedRoot() => TappedRoot(Clock.Now, _tracker.Recent, _session.TapMustHitField);

    /// <summary>Asks the thread to end; does not wait for it.</summary>
    public void RequestStop()
    {
        lock (_queueGate)
        {
            _accepting = false;
            if (!_waitHandlesDisposed)
            {
                _stop.Set();
            }
        }
    }

    /// <summary>Waits for the thread to end, unless called on that thread.</summary>
    /// <returns>True when the thread has ended.</returns>
    public bool Join(TimeSpan timeout) =>
        Thread.CurrentThread != _thread && _thread.Join(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);

    /// <summary>Hands a finished gesture to the focus thread. Called on the touch thread.</summary>
    public void PostGestureEnded(TouchGesture gesture) => Post(new WorkItem(0, Clock.Now, gesture));

    /// <inheritdoc />
    public FocusEvaluation QueryFocus()
    {
        TimeSpan started = Clock.Now;
        UiaElement? element = _automation?.GetFocusedElement(out _);
        FocusEvaluation evaluation = _evaluator.Evaluate(element);
        Trace("query", started, evaluation);
        return evaluation;
    }

    /// <inheritdoc />
    public TextLiveness IsTextStillActive(FocusEvaluation text, FocusEvaluation current)
    {
        if (text.ProcessId == 0 || text.ProcessId != current.ProcessId)
        {
            return TextLiveness.Lost;
        }

        if (text.Element is UiaElement element)
        {
            return element.IsAlive() switch
            {
                true => TextLiveness.Active,
                false => TextLiveness.Lost,
                null => TextLiveness.Unknown,
            };
        }

        return text.FocusWindow != 0 && User32.IsWindow(text.FocusWindow) ? TextLiveness.Active : TextLiveness.Lost;
    }

    /// <inheritdoc />
    public void Release(FocusEvaluation evaluation) => evaluation.Element?.Dispose();

    /// <inheritdoc />
    public void RaiseGained(TextFocusInfo info) => _session.RaiseGained(info);

    /// <inheritdoc />
    public bool TappedWindowGaveWay(nint tappedRoot, ScreenPoint place, nint fieldRoot) =>
        Win32Focus.TappedWindowGaveWay(tappedRoot, place, fieldRoot);

    /// <inheritdoc />
    public void RaiseTouched(TextFocusInfo info) => _session.RaiseTouched(info);

    /// <inheritdoc />
    public void RaiseBroughtForward(TextFocusInfo info) => _session.RaiseBroughtForward(info);

    /// <inheritdoc />
    public void RaiseLost() => _session.RaiseLost();

    private void Post(WorkItem item)
    {
        lock (_queueGate)
        {
            if (!_accepting)
            {
                if (item.Element != 0)
                {
                    Marshal.Release(item.Element);
                }

                return;
            }

            _queue.Add(item);
            _work.Set();
        }
    }

    /// <summary>The UI Automation callback: runs on a UI Automation thread and only queues the element.</summary>
    private void OnFocusChanged(nint element)
    {
        Marshal.AddRef(element);
        Post(new WorkItem(element, Clock.Now, null));
    }

    private void Run()
    {
        bool comInitialized = false;
        try
        {
            // Bounding rectangles and caret positions in physical pixels, whatever the DPI awareness of the host process.
            User32.SetThreadDpiAwarenessContext(User32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

            lock (_queueGate)
            {
                _accepting = !_stop.WaitOne(0);
            }

            int hr = Ole32.CoInitializeEx(0, Ole32.COINIT_MULTITHREADED);
            comInitialized = hr >= 0;
            if (!comInitialized)
            {
                _session.Log($"uia: CoInitializeEx(MTA) failed with 0x{hr:X8}; focus tracking falls back to polling after taps");
            }
            else
            {
                Register();
            }

            if (_state == (int)WatcherComponentState.Starting)
            {
                _state = (int)WatcherComponentState.Failed;
            }

            // The state before the first focus event: a field that already has focus is reported once.
            _machine.OnInitialFocus(QueryFocus());
            Loop();
        }
        catch (Exception ex)
        {
            _session.Log($"uia: focus thread failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            Shutdown(comInitialized);
        }
    }

    private void Register()
    {
        long started = Stopwatch.GetTimestamp();
        _automation = UiaAutomation.TryCreate(out string error);
        if (_automation is null)
        {
            _session.Log($"uia: {error}; focus tracking falls back to polling after taps");
            return;
        }

        int hr = _automation.AddFocusChangedHandler(new FocusChangedHandler(OnFocusChanged));
        double milliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        if (hr < 0)
        {
            _session.Log($"uia: AddFocusChangedEventHandler failed with 0x{hr:X8}; focus tracking falls back to polling after taps");
            return;
        }

        _state = (int)WatcherComponentState.Running;
        _session.Log(
            $"uia: focus-changed handler registered in {milliseconds:0} ms ("
            + (_automation.HasTimeouts ? "CUIAutomation8, call timeouts 2000 ms" : "CUIAutomation without call timeouts")
            + ", MTA thread)");
    }

    private void Loop()
    {
        WaitHandle[] handles = [_stop, _work];
        while (true)
        {
            int timeout = Timeout.Infinite;
            if (_machine.NextDue is { } due)
            {
                double milliseconds = (due - Clock.Now).TotalMilliseconds;
                timeout = milliseconds <= 0 ? 0 : (int)Math.Min(Math.Ceiling(milliseconds), int.MaxValue);
            }

            if (WaitHandle.WaitAny(handles, timeout) == 0)
            {
                return;
            }

            if (!ProcessQueue())
            {
                return;
            }

            _machine.Tick(Clock.Now);
        }
    }

    /// <summary>Handles the queued work; only the newest focus event of a batch is evaluated.</summary>
    /// <returns>False when the thread was asked to stop.</returns>
    private bool ProcessQueue()
    {
        WorkItem[] batch;
        lock (_queueGate)
        {
            batch = [.. _queue];
            _queue.Clear();
        }

        int lastFocus = Array.FindLastIndex(batch, item => item.Element != 0);
        for (int i = 0; i < batch.Length; i++)
        {
            WorkItem item = batch[i];
            if (item.Gesture is { } gesture)
            {
                _session.TraceGesture(gesture);
                _machine.OnGestureEnded(gesture);
                continue;
            }

            if (i != lastFocus || _stop.WaitOne(0))
            {
                Marshal.Release(item.Element);
                continue;
            }

            FocusEvaluation evaluation = _evaluator.Evaluate(new UiaElement(item.Element));
            Trace("event", item.Time, evaluation);
            if (evaluation.IsUnconfirmed)
            {
                Release(evaluation);
                evaluation = QueryFocus();
            }

            _machine.OnFocusChanged(evaluation, item.Time, Clock.Now);
        }

        return !_stop.WaitOne(0);
    }

    private void Trace(string source, TimeSpan arrived, FocusEvaluation evaluation)
    {
        string verdict = evaluation.IsIgnored ? "ignored"
            : evaluation.IsUnconfirmed && source == "event" ? "unconfirmed"
            : evaluation.IsEditable ? "editable"
            : "not editable";
        _session.Trace(new FocusTrace(
            source,
            arrived,
            Clock.Now,
            verdict,
            evaluation.ProcessId,
            evaluation.ProcessName,
            evaluation.Description,
            evaluation.Info?.Name ?? string.Empty,
            evaluation.FieldBounds));
    }

    private void Shutdown(bool comInitialized)
    {
        try
        {
            lock (_queueGate)
            {
                _accepting = false;
            }

            _machine.Reset();
            if (_automation is not null)
            {
                long started = Stopwatch.GetTimestamp();
                _automation.RemoveFocusChangedHandler();
                HandlerRemovalTime = Stopwatch.GetElapsedTime(started);
                _automation.Dispose();
                _automation = null;
            }

            // Callbacks that were already running when the handler was removed may have queued elements.
            lock (_queueGate)
            {
                foreach (WorkItem item in _queue)
                {
                    if (item.Element != 0)
                    {
                        Marshal.Release(item.Element);
                    }
                }

                _queue.Clear();
            }
        }
        catch (Exception ex)
        {
            _session.Log($"uia: shutdown failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            if (comInitialized)
            {
                Ole32.CoUninitialize();
            }

            lock (_queueGate)
            {
                _waitHandlesDisposed = true;
                _stop.Dispose();
                _work.Dispose();
            }

            _state = (int)WatcherComponentState.Stopped;
        }
    }

    /// <summary>A queued focus event (an AddRef'ed element pointer) or a finished gesture.</summary>
    /// <param name="Element">The IUIAutomationElement of a focus event, or 0.</param>
    /// <param name="Time">When the item was queued.</param>
    /// <param name="Gesture">The finished gesture, or null.</param>
    private readonly record struct WorkItem(nint Element, TimeSpan Time, TouchGesture? Gesture);
}
