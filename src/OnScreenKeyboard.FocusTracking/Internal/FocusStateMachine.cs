namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// Combines focus evaluations and touch gestures into the three events of <see cref="TextFocusWatcher"/>.
/// Single-threaded and free of I/O: time and the outside world come in through the parameters and
/// <see cref="IFocusEnvironment"/>, which is what makes the rules testable without a touch screen.
/// </summary>
/// <remarks>
/// <para>
/// Focus enters editable text: TextFocusGained at once, unless it is the field that already had
/// focus. ByTouch is set when a gesture on another window than the keyboard was in progress, or
/// ended at most <see cref="IFocusEnvironment.TouchWindow"/> before the focus event.
/// </para>
/// <para>
/// The user touched a text field: TextFieldTouched when a tap (one contact that did not travel)
/// moved focus into editable text, or when a tap landed on the field that already had focus. The
/// latter raises no focus event, so the focus is looked at again shortly after every tap. A pan or a
/// pinch that moves focus into a field raises TextFocusGained with ByTouch, but no TextFieldTouched.
/// </para>
/// <para>
/// While <see cref="IFocusEnvironment.TapMustHitField"/> is set, every TextFieldTouched needs a tap whose
/// known position lies on <see cref="FocusEvaluation.FieldBounds"/> (with <see cref="TouchGesture.FieldMargin"/>,
/// 12 device-independent pixels, at least <see cref="TapMargin"/>) and that went to the top-level window
/// holding the field, also a tap that moves focus into a field. That window is
/// <see cref="FocusEvaluation.FieldRootWindow"/> when it was looked up (a field in a pop-up window that does
/// not take the Win32 focus), else <see cref="FocusEvaluation.RootWindow"/>; for a field of the Search window,
/// a tapped window that is cloaked now while the Search window lies at the tap (Start handing its search box
/// over to Search) counts as that window. A tap
/// that only brings a window forward (its title bar, its taskbar button, a button that opens a window with a
/// focused field) or lands on another window lying over the field (a dialog, a menu, the taskbar) then raises
/// TextFocusGained with ByTouch, but no TextFieldTouched. A field whose place is unknown counts no tap. A tap
/// whose position is unknown counts only on a field that had focus before the tap began (no window came
/// forward): a field found by a look of the watcher's own dates from that look.
/// </para>
/// <para>
/// Also only while TapMustHitField is set: when a touch gesture (a tap, a pan, any other) moved focus into a
/// text field and raised no TextFieldTouched, TextFieldBroughtForward follows once per field, after the
/// gesture ended (at once when focus arrives after the lift) and no newer touch is down, so that an open
/// keyboard can follow the field without moving its window under a finger. After a pan or a drag the field
/// is looked at again at the lift, because the gesture may have moved it.
/// </para>
/// <para>
/// Focus leaves editable text: TextFocusLost once focus has rested <see cref="SettleDelay"/> on
/// something that is not editable; while it rests on an element the Windows touch keyboard stays
/// open for (list, menu, check box, ...) only after <see cref="KeepOpenTimeout"/>. Exception: when a
/// tap on the keyboard itself (its arrow or Tab key) moved focus to such an element and the text
/// field still exists in the same process, as when arrowing through a suggestion list, the text
/// focus is kept until focus moves on.
/// </para>
/// <para>Focus that moves to an ignored window (the keyboard, this process) changes nothing.</para>
/// </remarks>
internal sealed class FocusStateMachine
{
    /// <summary>
    /// How long focus has to rest outside editable text before the loss is reported. Focus often
    /// passes through a window or a pane on its way into a text field, and a Win32 control creates
    /// its caret only after the focus event.
    /// </summary>
    internal static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>How long focus may rest on a list, menu, check box, ... before the loss is reported.</summary>
    internal static readonly TimeSpan KeepOpenTimeout = TimeSpan.FromSeconds(1);

    /// <summary>
    /// How long after the last contact lifted the focused element is looked at. A tap on a field that
    /// already has focus raises no focus event, and a tap that moves focus needs this long to do so.
    /// </summary>
    internal static readonly TimeSpan TapSettleDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>The second look after a tap, for applications that build their UI Automation tree on first use.</summary>
    internal static readonly TimeSpan TapRetryDelay = TimeSpan.FromMilliseconds(400);

    /// <summary>A focus event may be stamped this much earlier than the contact that caused it (two threads, two clock reads).</summary>
    internal static readonly TimeSpan GestureLeadTolerance = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// Pixels around an element that still count as a tap on it (while taps must hit the field, at least
    /// this many: the gesture's own <see cref="TouchGesture.FieldMargin"/> grows with the display scale).
    /// </summary>
    internal const int TapMargin = 12;

    private const int MaxLivenessRetries = 3;

    /// <summary>The process of the Search window that Start hands its search box over to.</summary>
    private const string ShellSearchProcess = "SearchHost";

    private readonly IFocusEnvironment _env;
    private readonly List<TapCheck> _tapChecks = [];

    private FocusEvaluation? _current;

    /// <summary>When the current field got focus; null when it had focus when the watcher started.</summary>
    private TimeSpan? _currentFocusedAt;
    private PendingCheck? _check;
    private long _touchedGesture = -1;
    private string _touchedKey = string.Empty;
    private long _pendingTouchGesture = -1;
    private string _pendingTouchKey = string.Empty;

    /// <summary>The gesture in progress that moved focus into the current field, for TextFieldBroughtForward at its end; -1 when none.</summary>
    private long _pendingForwardGesture = -1;

    /// <summary>The newest gesture TextFieldBroughtForward was raised for, and the field it was raised for last.</summary>
    private long _forwardedGesture = -1;
    private string _forwardedKey = string.Empty;

    /// <summary>A TextFieldBroughtForward held back while a newer gesture was down, for the end of that gesture; null when none.</summary>
    private TouchGesture? _heldForward;
    private string _heldForwardKey = string.Empty;

    /// <summary>Creates the state machine.</summary>
    /// <param name="environment">The outside world.</param>
    public FocusStateMachine(IFocusEnvironment environment) => _env = environment;

    /// <summary>True while focus is known to be in editable text.</summary>
    public bool IsTextFocused => _current is not null;

    /// <summary>When <see cref="Tick"/> has to run next, or null when nothing is pending.</summary>
    public TimeSpan? NextDue
    {
        get
        {
            TimeSpan? next = _check?.Due;
            foreach (TapCheck check in _tapChecks)
            {
                if (next is null || check.Due < next)
                {
                    next = check.Due;
                }
            }

            return next;
        }
    }

    /// <summary>
    /// Takes the focus found when the watcher starts: a text field that already has focus is reported
    /// once, and never as touched, whatever touch happened just before (a tap on another on-screen
    /// keyboard, say). Takes ownership of <paramref name="evaluation"/>.
    /// </summary>
    /// <param name="evaluation">What has focus.</param>
    public void OnInitialFocus(FocusEvaluation evaluation)
    {
        if (evaluation.IsEditable)
        {
            EnterText(evaluation, default, seen: null);
            return;
        }

        _env.Release(evaluation);
    }

    /// <summary>Handles a focus change. Takes ownership of <paramref name="evaluation"/>.</summary>
    /// <param name="evaluation">What received focus.</param>
    /// <param name="eventTime">When the focus event arrived.</param>
    /// <param name="now">The current time.</param>
    public void OnFocusChanged(FocusEvaluation evaluation, TimeSpan eventTime, TimeSpan now)
    {
        if (evaluation.IsIgnored)
        {
            _env.Release(evaluation);
            return;
        }

        GestureMatch cause = FindGesture(eventTime);
        if (evaluation.IsEditable)
        {
            _check = null;
            EnterText(evaluation, cause, eventTime);
            return;
        }

        bool keepsOpen = UiaIds.KeepsKeyboardOpen(evaluation.ControlTypeId);
        _env.Release(evaluation);

        // A Win32 control creates its caret only after its focus event: focus may already be in the
        // field that the check will find editable.
        ScheduleCheck(now, keepsOpen, cause, eventTime);
    }

    /// <summary>Handles the end of a gesture (last contact lifted).</summary>
    /// <param name="gesture">The finished gesture.</param>
    public void OnGestureEnded(TouchGesture gesture)
    {
        if (_heldForward is { } held && gesture.Id > held.Id)
        {
            // The newer touch is off the screen: the field may be followed now, unless it lost focus.
            _heldForward = null;
            if (_current is { } still && still.Key == _heldForwardKey
                && !(gesture.IsTap && !gesture.HitIgnoredWindow && TapLandsOn(gesture, still)))
            {
                // (A tap of the newer touch on the field itself raises TextFieldTouched instead.)
                RaiseForwardOnce(held, still);
            }
        }

        bool focusedDuringGesture = _pendingTouchGesture == gesture.Id;
        if (focusedDuringGesture)
        {
            _pendingTouchGesture = -1;
        }

        bool forwardPending = _pendingForwardGesture == gesture.Id;
        if (forwardPending)
        {
            _pendingForwardGesture = -1;
        }

        if (gesture.Up is not { } up || !gesture.IsTap || gesture.HitIgnoredWindow)
        {
            if (forwardPending && !gesture.HitIgnoredWindow && _current is { } panned)
            {
                // A pan or a pinch moved focus into the field; now that the fingers are off the screen, an
                // open keyboard may follow it. The drag may have moved the field: look where it is now.
                FocusEvaluation fresh = _env.QueryFocus();
                RaiseForwardOnce(gesture, fresh.IsEditable && fresh.Key == panned.Key ? fresh : panned);
                _env.Release(fresh);
            }

            return;
        }

        if (focusedDuringGesture && _current is { } current && current.Key == _pendingTouchKey
            && (!_env.TapMustHitField || TapLandsOn(gesture, current)))
        {
            // Focus entered the field while this tap was in progress (most frameworks move focus on
            // the down contact): now that it has turned out to be a tap, it counts as touching the field.
            RaiseTouchedOnce(gesture, current);
            return;
        }

        if (forwardPending && _current is { } entered)
        {
            // The tap moved focus into a field it did not touch (while taps must hit the field).
            RaiseForwardOnce(gesture, entered);
        }

        // Also after a tap that moved focus into a field it did not land on, while taps must hit the
        // field: the look after the tap may find focus in the field that was really tapped.
        _tapChecks.Add(new TapCheck(gesture, up + TapSettleDelay, 0));
    }

    /// <summary>Runs whatever became due.</summary>
    /// <param name="now">The current time.</param>
    public void Tick(TimeSpan now)
    {
        if (_check is { } check && check.Due <= now)
        {
            RunCheck(check, now);
        }

        for (int i = 0; i < _tapChecks.Count;)
        {
            TapCheck tap = _tapChecks[i];
            if (tap.Due > now)
            {
                i++;
                continue;
            }

            _tapChecks.RemoveAt(i);
            RunTapCheck(tap, now);
        }
    }

    /// <summary>Forgets everything and releases the retained evaluation. Raises no events.</summary>
    public void Reset()
    {
        if (_current is not null)
        {
            _env.Release(_current);
            _current = null;
        }

        _tapChecks.Clear();
        _check = null;
        _pendingTouchGesture = -1;
        _pendingForwardGesture = -1;
        _heldForward = null;
    }

    /// <param name="now">The current time.</param>
    /// <param name="keepsOpen">Focus rests on an element the Windows touch keyboard stays open for.</param>
    /// <param name="cause">The gesture behind the focus change, if any.</param>
    /// <param name="seen">When focus was last seen outside editable text, for the time a field found by the check reports.</param>
    private void ScheduleCheck(TimeSpan now, bool keepsOpen, GestureMatch cause, TimeSpan seen)
    {
        PendingCheck check = _check ??= new PendingCheck(now);
        check.Gesture = cause.Own ? null : cause.Gesture ?? check.Gesture;
        check.ByOwnInput = cause.Own;
        check.Retries = 0;
        check.Seen = seen;

        // Every further focus event pushes a short check back, but a stream of them cannot postpone
        // the verdict beyond the keep-open timeout.
        TimeSpan deadline = check.Since + KeepOpenTimeout;
        TimeSpan soon = now + SettleDelay;
        check.Due = _current is not null && keepsOpen ? deadline : (soon < deadline ? soon : deadline);
    }

    private void RunCheck(PendingCheck check, TimeSpan now)
    {
        _check = null;
        FocusEvaluation fresh = _env.QueryFocus();
        if (fresh.IsIgnored)
        {
            _env.Release(fresh);
            return;
        }

        if (fresh.IsEditable)
        {
            EnterText(fresh, new GestureMatch(check.Gesture, false), check.Seen, focusedSince: now);
            return;
        }

        if (_current is null)
        {
            _env.Release(fresh);
            return;
        }

        if (UiaIds.KeepsKeyboardOpen(fresh.ControlTypeId))
        {
            TimeSpan deadline = check.Since + KeepOpenTimeout;
            if (now < deadline)
            {
                check.Due = deadline;
                _check = check;
                _env.Release(fresh);
                return;
            }

            if (check.ByOwnInput)
            {
                TextLiveness liveness = _env.IsTextStillActive(_current, fresh);
                if (liveness == TextLiveness.Active)
                {
                    _env.Release(fresh);
                    return;
                }

                if (liveness == TextLiveness.Unknown && check.Retries < MaxLivenessRetries)
                {
                    check.Retries++;
                    check.Due = now + SettleDelay;
                    _check = check;
                    _env.Release(fresh);
                    return;
                }
            }
        }

        _env.Release(fresh);
        LeaveText();
    }

    private void RunTapCheck(TapCheck tap, TimeSpan now)
    {
        TouchGesture gesture = tap.Gesture;
        if (gesture.Id <= _touchedGesture)
        {
            // This tap, or a newer one, already counted (gesture ids only grow): a late look after an
            // older tap is stale.
            return;
        }

        FocusEvaluation fresh = _env.QueryFocus();
        if (fresh.IsIgnored)
        {
            _env.Release(fresh);
            return;
        }

        if (fresh.IsEditable)
        {
            // A new field got focus through the tap (its focus event may never come, or come late),
            // or the tap landed on the field that already had focus (EnterText checks where).
            _check = null;
            EnterText(fresh, new GestureMatch(gesture, false), gesture.Down, focusedSince: now);
            return;
        }

        bool keepsOpen = UiaIds.KeepsKeyboardOpen(fresh.ControlTypeId);
        _env.Release(fresh);
        if (tap.Attempt == 0)
        {
            _tapChecks.Add(new TapCheck(gesture, now + TapRetryDelay, 1));
        }

        if (_current is not null && _check is null)
        {
            // Focus left the text field without a focus event.
            ScheduleCheck(now, keepsOpen, new GestureMatch(gesture, false), now);
        }
    }

    /// <param name="evaluation">The editable element that has focus.</param>
    /// <param name="cause">The gesture behind the focus change, if any.</param>
    /// <param name="seen">When the focus change was seen (<see cref="TextFocusInfo.FocusTimestamp"/>); null when unknown.</param>
    /// <param name="focusedSince">
    /// When a look of the watcher's own found the field; null: <paramref name="seen"/>. A new field dates from
    /// it when the rule for taps of unknown position asks whether the field had focus before a tap: focus
    /// may have arrived without a focus event at any time up to the look.
    /// </param>
    private void EnterText(FocusEvaluation evaluation, GestureMatch cause, TimeSpan? seen, TimeSpan? focusedSince = null)
    {
        bool isNew = _current is null || _current.Key != evaluation.Key;
        bool strict = _env.TapMustHitField;
        TouchGesture? touch = cause.Own ? null : cause.Gesture;
        if (touch is not null && !isNew && !strict && _env.RequireTapInsideElement && !TapHits(touch, evaluation))
        {
            // The field already had focus: a touch counts only when it landed on the field, so that a
            // tap on a toolbar button, an empty area or the title bar (which may make the application
            // raise a focus event for the field again) does not bring the keyboard back. (While taps
            // must hit the field, the stricter test further down applies to every field instead.)
            touch = null;
        }

        // Whether the field already had focus before this touch began, so the touch cannot have brought
        // its window forward (read before the current field changes).
        bool focusedBefore = touch is not null && !isNew && FocusedBefore(touch);

        FocusEvaluation? previous = _current;
        _current = evaluation;
        if (isNew)
        {
            _currentFocusedAt = focusedSince ?? seen;
        }

        if (previous is not null && !ReferenceEquals(previous, evaluation))
        {
            _env.Release(previous);
        }

        if (isNew)
        {
            _env.RaiseGained(evaluation.Info! with
            {
                ByTouch = touch is not null,
                FocusTimestamp = seen is { } time ? Clock.ToTimestamp(time) : null,
            });
        }

        if (touch is null)
        {
            return;
        }

        if (touch.Up is null)
        {
            // Whether this was a tap, and where it lifted, is known when the gesture ends (OnGestureEnded).
            _pendingTouchGesture = touch.Id;
            _pendingTouchKey = evaluation.Key;
            if (isNew)
            {
                if (LatestOf(touch) is { Up: not null } ended)
                {
                    // A look made with an old copy of the gesture, which has ended since. A tap that landed on
                    // the field is counted by the look after it (TextFieldTouched), so nothing is brought forward.
                    if (!(ended.IsTap && strict && TapLandsOn(ended, evaluation)))
                    {
                        RaiseForwardOnce(ended, evaluation);
                    }
                }
                else
                {
                    _pendingForwardGesture = touch.Id;
                }
            }
        }
        else if (touch.IsTap && (!strict || TapLandsOn(touch, evaluation) || (focusedBefore && !touch.HasPosition)))
        {
            // While taps must hit the field, a tap elsewhere (the title bar or the taskbar button of the
            // window that put focus in this field) only moved focus: ByTouch above, but no touch. A tap
            // whose position is unknown still counts on a field that already had focus, as without the
            // option: it may have moved the caret, and the user can tap a field twice to open the keyboard.
            RaiseTouchedOnce(touch, evaluation);
        }
        else if (isNew)
        {
            // A touch that has ended moved focus into this field without touching it.
            RaiseForwardOnce(touch, evaluation);
        }
    }

    /// <summary>The newest copy of <paramref name="gesture"/> among the recent gestures (it may have ended since), else itself.</summary>
    private TouchGesture LatestOf(TouchGesture gesture)
    {
        foreach (TouchGesture recent in _env.RecentGestures)
        {
            if (recent.Id == gesture.Id)
            {
                return recent;
            }
        }

        return gesture;
    }

    /// <summary>The current field got focus before <paramref name="gesture"/> began, or had it when the watcher started.</summary>
    private bool FocusedBefore(TouchGesture gesture) =>
        _currentFocusedAt is not { } since || since < gesture.Down - GestureLeadTolerance;

    private void RaiseTouchedOnce(TouchGesture gesture, FocusEvaluation evaluation)
    {
        if (gesture.Id < _touchedGesture || (_touchedGesture == gesture.Id && _touchedKey == evaluation.Key))
        {
            // Already counted, or a newer tap counted already (a late focus event or look after an older one).
            return;
        }

        _touchedGesture = gesture.Id;
        _touchedKey = evaluation.Key;
        _env.RaiseTouched(evaluation.Info! with { ByTouch = true, TouchTimestamp = Clock.ToTimestamp(gesture.Down) });
    }

    /// <summary>
    /// Raises TextFieldBroughtForward for a gesture that has ended, while taps must hit the field: once per
    /// gesture and field, not for a gesture on the keyboard, and not when this gesture or a newer one counted a
    /// touch. While a newer touch is down it is held back until that touch ends, so that the window does not
    /// move under a finger.
    /// </summary>
    private void RaiseForwardOnce(TouchGesture gesture, FocusEvaluation evaluation)
    {
        if (!_env.TapMustHitField || gesture.HitIgnoredWindow || gesture.Id < _forwardedGesture
            || (gesture.Id == _forwardedGesture && _forwardedKey == evaluation.Key) || gesture.Id <= _touchedGesture)
        {
            return;
        }

        if (_env.RecentGestures is [{ Up: null } newer, ..] && newer.Id > gesture.Id)
        {
            // Another touch is down: wait until it ends.
            _heldForward = gesture;
            _heldForwardKey = evaluation.Key;
            return;
        }

        _forwardedGesture = gesture.Id;
        _forwardedKey = evaluation.Key;
        _env.RaiseBroughtForward(evaluation.Info! with { ByTouch = true, TouchTimestamp = Clock.ToTimestamp(gesture.Down) });
    }

    private void LeaveText()
    {
        _env.Release(_current!);
        _current = null;
        _pendingTouchGesture = -1;
        _pendingForwardGesture = -1;
        _heldForward = null;
        _env.RaiseLost();
    }

    /// <summary>
    /// Finds the gesture that can have caused a focus event: the newest one that started before the
    /// event and was still in progress, or ended at most <see cref="IFocusEnvironment.TouchWindow"/>
    /// before it. A gesture on the keyboard itself is returned too (as <see cref="GestureMatch.Own"/>),
    /// so that a key of the keyboard is not mistaken for a touch on the application.
    /// </summary>
    private GestureMatch FindGesture(TimeSpan eventTime)
    {
        TimeSpan window = _env.TouchWindow;
        foreach (TouchGesture gesture in _env.RecentGestures)
        {
            if (gesture.Down - GestureLeadTolerance > eventTime)
            {
                continue;
            }

            if (gesture.Up is { } up && eventTime - up > window)
            {
                break;
            }

            return new GestureMatch(gesture, gesture.HitIgnoredWindow);
        }

        return default;
    }

    private static bool TapHits(TouchGesture gesture, FocusEvaluation evaluation) =>
        !gesture.HasPosition || evaluation.HitBounds is not { } bounds || gesture.Touches(bounds, TapMargin);

    /// <summary>
    /// The test while taps must hit the field: a known position of the tap lies on
    /// <see cref="FocusEvaluation.FieldBounds"/> grown by the gesture's field margin, and the tap went to the
    /// top-level window that holds the field. An unknown tap position or field rectangle does not count.
    /// </summary>
    private bool TapLandsOn(TouchGesture gesture, FocusEvaluation evaluation) =>
        evaluation.FieldBounds is { } bounds
        && gesture.Touches(bounds, Math.Max(TapMargin, gesture.FieldMargin))
        && OnFieldWindow(gesture, evaluation);

    /// <summary>
    /// The tap went to the top-level window that holds the field (<see cref="FocusEvaluation.FieldRootWindow"/>
    /// when it was looked up, else <see cref="FocusEvaluation.RootWindow"/>): a tap on a dialog, a menu, the
    /// taskbar or another window lying over the field does not count. One exception: Start hands its search box
    /// over to the Search window. A field of the Search window counts when the tapped window is cloaked now and
    /// the Search window lies at the place of the tap. Start and other shell windows also cloak themselves when
    /// they close (after a tile or a notification was tapped), so this holds only for Search's own fields.
    /// A window that is unknown on either side decides nothing.
    /// </summary>
    private bool OnFieldWindow(TouchGesture gesture, FocusEvaluation evaluation)
    {
        nint fieldRoot = evaluation.FieldRootWindow != 0 ? evaluation.FieldRootWindow : evaluation.RootWindow;
        return gesture.RootAtDown == 0
            || fieldRoot == 0
            || gesture.RootAtDown == fieldRoot
            || (string.Equals(evaluation.ProcessName, ShellSearchProcess, StringComparison.OrdinalIgnoreCase)
                && (gesture.DownPoint ?? gesture.CursorPoint) is { } place
                && _env.TappedWindowGaveWay(gesture.RootAtDown, place, fieldRoot));
    }

    /// <summary>The gesture behind a focus change, if any.</summary>
    /// <param name="Gesture">The gesture, or null when focus did not change by touch.</param>
    /// <param name="Own">The gesture was on the keyboard itself or another window of this process.</param>
    private readonly record struct GestureMatch(TouchGesture? Gesture, bool Own);

    /// <summary>A planned second look at the focused element after a tap.</summary>
    private readonly record struct TapCheck(TouchGesture Gesture, TimeSpan Due, int Attempt);

    /// <summary>A planned look at the focus after it moved to something that is not editable.</summary>
    private sealed class PendingCheck(TimeSpan since)
    {
        /// <summary>When focus first moved away from editable text (or to a non-editable element).</summary>
        public TimeSpan Since { get; } = since;

        public TimeSpan Due { get; set; }

        /// <summary>The touch behind the latest focus change, for ByTouch when editable text turns up after all.</summary>
        public TouchGesture? Gesture { get; set; }

        /// <summary>The latest focus change came from a tap on the keyboard itself.</summary>
        public bool ByOwnInput { get; set; }

        public int Retries { get; set; }

        /// <summary>
        /// When focus was last seen to move (the latest focus event) or found outside editable text:
        /// a field that turns up later got focus no earlier than about then.
        /// </summary>
        public TimeSpan Seen { get; set; }
    }
}
