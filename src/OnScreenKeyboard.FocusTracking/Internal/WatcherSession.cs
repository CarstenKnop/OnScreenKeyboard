using System.Diagnostics;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>What happened when a session was stopped, for diagnostics.</summary>
/// <param name="TouchThreadEnded">The touch thread ended within the time Stop allows.</param>
/// <param name="FocusThreadEnded">The focus thread ended within the time Stop allows.</param>
/// <param name="HandlerRemovalTime">How long RemoveFocusChangedEventHandler took, when the focus thread ended and had registered it.</param>
internal readonly record struct StopReport(bool TouchThreadEnded, bool FocusThreadEnded, TimeSpan? HandlerRemovalTime);

/// <summary>
/// One Start-to-Stop run of a <see cref="TextFocusWatcher"/>: the touch thread, the focus thread and the
/// gate that raises events one at a time and never after Stop has returned.
/// </summary>
internal sealed class WatcherSession
{
    /// <summary>How long Stop waits for an event handler that is running right now.</summary>
    private static readonly TimeSpan HandlerDrainTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>How long a raising thread waits for the gate before it checks again whether the session stopped.</summary>
    private const int GatePollMilliseconds = 50;

    private readonly TextFocusWatcher _owner;
    private readonly object _raiseGate = new();
    private volatile bool _stopped;

    /// <summary>Creates the session; nothing runs before <see cref="Start"/>.</summary>
    /// <param name="owner">The watcher whose events are raised.</param>
    /// <param name="filter">The windows to ignore.</param>
    public WatcherSession(TextFocusWatcher owner, WindowFilter filter)
    {
        _owner = owner;
        Touch = new TouchInput(filter, OnGestureEnded, OnStartedElsewhere, Log);
        Focus = new FocusThread(this, filter, Touch.Tracker);
    }

    /// <summary>The touch thread.</summary>
    public TouchInput Touch { get; }

    /// <summary>The focus thread.</summary>
    public FocusThread Focus { get; }

    /// <summary>The watcher's current <see cref="TextFocusWatcher.TouchWindow"/>.</summary>
    public TimeSpan TouchWindow => _owner.TouchWindow;

    /// <summary>The watcher's current <see cref="TextFocusWatcher.RequireTapInsideElement"/>.</summary>
    public bool RequireTapInsideElement => _owner.RequireTapInsideElement;

    /// <summary>The watcher's current <see cref="TextFocusWatcher.TapMustHitField"/>.</summary>
    public bool TapMustHitField => _owner.TapMustHitField;

    /// <summary>Starts both threads.</summary>
    public void Start()
    {
        Focus.Start();
        Touch.Start();
    }

    /// <summary>
    /// Stops raising events at once (waiting briefly for a handler that is running right now), asks
    /// both threads to end and waits for them for at most <paramref name="budget"/>. A thread that
    /// takes longer (an application that does not answer UI Automation) finishes in the background.
    /// </summary>
    public StopReport Stop(TimeSpan budget)
    {
        long started = Stopwatch.GetTimestamp();
        bool taken = false;
        try
        {
            // Re-entrant: Stop called from inside an event handler gets the gate at once.
            Monitor.TryEnter(_raiseGate, HandlerDrainTimeout, ref taken);
            _stopped = true;
        }
        finally
        {
            if (taken)
            {
                Monitor.Exit(_raiseGate);
            }
        }

        Touch.RequestStop();
        Focus.RequestStop();
        bool touchEnded = Touch.Join(budget - Stopwatch.GetElapsedTime(started));
        bool focusEnded = Focus.Join(budget - Stopwatch.GetElapsedTime(started));
        return new StopReport(touchEnded, focusEnded, focusEnded ? Focus.HandlerRemovalTime : null);
    }

    /// <summary>Raises TextFocusGained.</summary>
    public void RaiseGained(TextFocusInfo info) => Raise(() => _owner.OnGained(info));

    /// <summary>Raises TextFieldTouched.</summary>
    public void RaiseTouched(TextFocusInfo info) => Raise(() => _owner.OnTouched(info));

    /// <summary>Raises TextFieldBroughtForward.</summary>
    public void RaiseBroughtForward(TextFocusInfo info) => Raise(() => _owner.OnBroughtForward(info));

    /// <summary>Raises TextFocusLost.</summary>
    public void RaiseLost() => Raise(_owner.OnLost);

    /// <summary>Raises DiagnosticMessage.</summary>
    public void Log(string message) => Raise(() => _owner.OnDiagnostic(message));

    /// <summary>Reports one focus evaluation to the internal trace.</summary>
    public void Trace(FocusTrace trace) => Raise(() => _owner.OnTrace(trace));

    /// <summary>Reports one finished touch gesture to the internal trace.</summary>
    public void TraceGesture(TouchGesture gesture) => Raise(() => _owner.OnGestureTrace(gesture));

    /// <summary>Called on the touch thread when the last contact of a gesture lifted.</summary>
    private void OnGestureEnded(TouchGesture gesture) => Focus.PostGestureEnded(gesture);

    /// <summary>
    /// Called on the touch thread when a gesture turned out to have started on another window than
    /// the keyboard. Raised straight from here: going through the focus thread could wait for a slow
    /// UI Automation call.
    /// </summary>
    private void OnStartedElsewhere(TouchGesture gesture) => Raise(_owner.OnTouchedElsewhere);

    private void Raise(Action raise)
    {
        while (!_stopped)
        {
            bool taken = false;
            try
            {
                Monitor.TryEnter(_raiseGate, GatePollMilliseconds, ref taken);
                if (taken && !_stopped)
                {
                    raise();
                    return;
                }
            }
            catch (Exception)
            {
                // The watcher isolates every handler; nothing may escape onto a background thread.
                return;
            }
            finally
            {
                if (taken)
                {
                    Monitor.Exit(_raiseGate);
                }
            }
        }
    }
}
