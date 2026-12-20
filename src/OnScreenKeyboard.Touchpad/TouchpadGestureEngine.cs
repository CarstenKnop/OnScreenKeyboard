namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// Turns raw touch contacts on a rectangle into the mouse actions of a laptop touchpad: pointer
/// movement, tap to click, tap-and-drag, two-finger tap for a right click and two-finger scrolling.
/// </summary>
/// <remarks>
/// <para>
/// The engine is pure logic. It has no clock, no timers and no platform calls: the host reports each
/// contact with <see cref="ContactDown"/>, <see cref="ContactMove"/> and <see cref="ContactUp"/>,
/// passing the event time in milliseconds, and receives the resulting actions on its
/// <see cref="IMouseSink"/>. Positions are in any consistent unit (the host passes device-independent
/// pixels); times must come from one monotonic source. The engine is not thread-safe: call it from a
/// single thread, and do not call back into it from inside a sink method.
/// </para>
/// <para><b>Hold-back.</b>
/// A new contact produces nothing until it has travelled more than
/// <see cref="TouchpadSettings.TapMaxTravel"/> from where it landed or has been down longer than
/// <see cref="TouchpadSettings.TapMaxDurationMs"/>, so a tap never nudges the pointer. The movement
/// event that crosses the travel threshold is itself swallowed and movement continues from that
/// position; when the hold-back ends by time, the next movement is passed on in full. Either way
/// there is no jump. Time-based transitions are noticed on the next contact event or
/// <see cref="Tick"/>.
/// </para>
/// <para><b>One finger.</b>
/// Relative pointer movement, scaled by <see cref="TouchpadSettings.Speed"/> and, with
/// <see cref="TouchpadSettings.Acceleration"/>, by <see cref="PointerAcceleration.Gain"/>. Fractions
/// of a count are carried over to the next movement, so slow movement is not lost.
/// </para>
/// <para><b>Lift guard.</b>
/// The movement of a finger that moves slower than <see cref="TouchpadSettings.LiftGuardSpeed"/> is passed on
/// <see cref="TouchpadSettings.LiftGuardMs"/> late (on the next contact event or <see cref="Tick"/> after that
/// time), and movement still waiting when the finger lifts or another finger lands is dropped. A fingertip
/// rolls off the surface as it lifts; without the guard that roll moves the pointer away from its target.
/// </para>
/// <para><b>Taps.</b>
/// A touch that ends while it is still held back is a tap. One contact gives a left click, two
/// contacts that overlapped give a right click when the last one lifts (each contact has its own
/// time limit, counted from its own landing). Three or more contacts never click. A tap needs
/// <see cref="TouchpadSettings.TapToClick"/>.
/// </para>
/// <para><b>Tap-and-drag.</b>
/// When a touch lands within <see cref="TouchpadSettings.DoubleTapWindowMs"/> after a one-finger tap
/// and its hold-back ends (by travel or by time), the left button is pressed and stays down until
/// that contact lifts. If the touch lifts as a tap instead, it is a second click. A drag can follow
/// any one-finger tap, so tap, tap, touch-and-move gives a double-click drag. Starting a drag needs
/// <see cref="TouchpadSettings.TapToClick"/> at the moment it is detected; a drag in progress always
/// ends with the release of the button.
/// </para>
/// <para><b>Two fingers.</b>
/// No pointer movement. Once a two-finger tap is ruled out, the average movement of the two contacts
/// scrolls: one input unit gives <see cref="WheelDeltaPerUnit"/> wheel units, times
/// <see cref="TouchpadSettings.ScrollSpeed"/>. Scrolling locks to one axis when the net movement since
/// the second finger landed reaches 5 units on one axis with at least 1.5 times the travel of the
/// other axis, or 15 units regardless. The lock has hysteresis: it changes axis only after 20 units
/// of travel across the locked axis in excess of twice the travel along it, so a diagonal drift
/// never switches. Wheel deltas are emitted whenever at least <see cref="MinWheelStep"/> units have
/// accumulated; the whole accumulated amount is sent and the fraction is carried over. When one of
/// the two fingers lifts, the other is held back afresh from its current position, so it neither
/// makes the pointer jump nor taps.
/// </para>
/// <para><b>Three or more fingers.</b>
/// Nothing is emitted while three or more contacts are down. When the count drops back to two,
/// scrolling starts afresh from the current positions; the touch never ends in a click.
/// </para>
/// </remarks>
public sealed class TouchpadGestureEngine
{
    /// <summary>
    /// Wheel units produced by one input unit of averaged two-finger travel at a
    /// <see cref="TouchpadSettings.ScrollSpeed"/> of 1.0. With 3.0, 40 units of travel are one wheel
    /// notch (120).
    /// </summary>
    public const double WheelDeltaPerUnit = 3.0;

    /// <summary>
    /// The smallest absolute wheel delta the engine emits: a quarter of a notch. Smaller amounts
    /// accumulate until they reach this size.
    /// </summary>
    public const int MinWheelStep = 30;

    private const double AxisLockTravel = 5.0;
    private const double AxisLockRatio = 1.5;
    private const double AxisForcedLockTravel = 15.0;
    private const double AxisSwitchRatio = 2.0;
    private const double AxisSwitchTravel = 20.0;

    private const double MaxCoordinate = 1e9;
    private const double MaxFactor = 1000.0;
    private const int MaxStep = 1_000_000;

    private readonly IMouseSink _sink;
    private readonly TouchpadSettings _settings;
    private readonly List<Contact> _contacts = new(capacity: 4);

    // A touch lasts from the first contact landing until the last contact lifts.
    private int _touchContacts;
    private bool _tapPossible;
    private bool _dragArmed;
    private Contact? _dragContact;
    private long? _lastTapTime;

    private double _moveRemainderX;
    private double _moveRemainderY;

    // Pointer movement of a slow finger that waits for the lift guard, oldest first.
    private readonly Queue<(long Due, double X, double Y)> _waitingMoves = new();

    // Whether the current touch has moved the pointer, scrolled or pressed a button.
    private bool _touchActed;

    private ScrollAxis _scrollAxis;
    private double _axisNetX;
    private double _axisNetY;
    private double _axisSwitch;
    private double _wheelX;
    private double _wheelY;

    /// <summary>Creates an engine that reports to a sink and follows the given settings.</summary>
    /// <param name="sink">Receives the mouse actions.</param>
    /// <param name="settings">
    /// The behaviour settings. The engine keeps the reference and reads it on every event, so later
    /// changes take effect immediately.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="sink"/> or <paramref name="settings"/> is <see langword="null"/>.</exception>
    public TouchpadGestureEngine(IMouseSink sink, TouchpadSettings settings)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentNullException.ThrowIfNull(settings);
        _sink = sink;
        _settings = settings;
    }

    private enum ScrollAxis
    {
        Undecided,
        Vertical,
        Horizontal,
    }

    /// <summary>
    /// Whether the engine currently holds the left button down for a tap-and-drag. It becomes
    /// <see langword="false"/> again when the dragging contact lifts or on <see cref="Cancel"/>.
    /// </summary>
    public bool IsDragging => _dragContact is not null;

    /// <summary>The number of contacts that are currently down.</summary>
    public int ContactCount => _contacts.Count;

    /// <summary>
    /// The earliest time, in milliseconds, at which a call to <see cref="Tick"/> changes the state
    /// of the engine, or <see langword="null"/> when no such call is needed.
    /// </summary>
    /// <remarks>
    /// The host can read this after each contact event and arm a one-shot timer instead of polling:
    /// it is the moment a motionless touch stops being a tap, which is when a pending tap-and-drag
    /// presses the left button.
    /// </remarks>
    public long? NextTickTimeMs
    {
        get
        {
            long? earliest = _waitingMoves.Count > 0 ? _waitingMoves.Peek().Due : null;
            if (_contacts.Count != 1 && !_tapPossible)
            {
                return earliest;
            }

            foreach (Contact contact in _contacts)
            {
                if (!contact.Held)
                {
                    continue;
                }

                long due = contact.AnchorTime + TapDurationLimit + 1;
                if (earliest is null || due < earliest)
                {
                    earliest = due;
                }
            }

            return earliest;
        }
    }

    private long TapDurationLimit => Math.Max(0, _settings.TapMaxDurationMs);

    /// <summary>Reports that a finger touched the pad.</summary>
    /// <param name="id">The id of the contact; it identifies the finger until it lifts.</param>
    /// <param name="x">The horizontal position in input units.</param>
    /// <param name="y">The vertical position in input units.</param>
    /// <param name="timeMs">The time of the event in milliseconds.</param>
    /// <remarks>
    /// A second call for an id that is still down moves that contact to the new position without
    /// emitting movement for the distance; the contact keeps its landing point and time, so it can
    /// still be a tap if the new position is within the tap travel. A call whose position is not a
    /// finite number, or is larger than 10⁹ in magnitude, is ignored.
    /// </remarks>
    public void ContactDown(int id, double x, double y, long timeMs)
    {
        if (!IsUsable(x, y))
        {
            return;
        }

        if (_contacts.Count > 0)
        {
            // Another finger landing shakes the one that was moving the pointer.
            _waitingMoves.Clear();
        }

        Advance(timeMs);

        Contact? existing = Find(id);
        if (existing is not null)
        {
            existing.Rebase(x, y, timeMs);
            ReleaseIfTravelled(existing);
            return;
        }

        if (_contacts.Count == 0)
        {
            BeginTouch(timeMs);
        }
        else
        {
            // A drag starts with one finger only.
            _dragArmed = false;
        }

        var contact = new Contact(id, x, y, timeMs);
        _contacts.Add(contact);
        _touchContacts++;
        if (_touchContacts > 2)
        {
            _tapPossible = false;
        }

        if (_contacts.Count == 2)
        {
            ResetScroll();
        }
    }

    /// <summary>Reports that a finger moved on the pad.</summary>
    /// <param name="id">The id given to <see cref="ContactDown"/>. Unknown ids are ignored.</param>
    /// <param name="x">The horizontal position in input units.</param>
    /// <param name="y">The vertical position in input units.</param>
    /// <param name="timeMs">The time of the event in milliseconds.</param>
    /// <remarks>
    /// A call whose position is not a finite number, or is larger than 10⁹ in magnitude, is ignored.
    /// </remarks>
    public void ContactMove(int id, double x, double y, long timeMs)
    {
        Contact? contact = Find(id);
        if (contact is null || !IsUsable(x, y))
        {
            return;
        }

        Advance(timeMs);

        double dx = x - contact.X;
        double dy = y - contact.Y;
        contact.MoveTo(x, y, timeMs);

        switch (_contacts.Count)
        {
            case 1:
                if (contact.Held)
                {
                    ReleaseIfTravelled(contact);
                }
                else
                {
                    MovePointer(contact, dx, dy, timeMs);
                }

                break;

            case 2:
                // Each event moves one of the two contacts, so the average movement is half of it.
                double averageX = dx / 2;
                double averageY = dy / 2;
                TrackScrollAxis(averageX, averageY);
                if (_tapPossible)
                {
                    ReleaseIfTravelled(contact);
                }
                else
                {
                    _touchActed = true;
                    Scroll(averageX, averageY);
                }

                break;
        }
    }

    /// <summary>Reports that a finger left the pad.</summary>
    /// <param name="id">The id given to <see cref="ContactDown"/>. Unknown ids are ignored.</param>
    /// <param name="x">The horizontal position in input units.</param>
    /// <param name="y">The vertical position in input units.</param>
    /// <param name="timeMs">The time of the event in milliseconds.</param>
    /// <remarks>
    /// The position only decides whether the touch was a tap; it does not move the pointer or
    /// scroll. A position that is not usable (see <see cref="ContactMove"/>) is ignored and the
    /// contact lifts where it last was. Clicks are emitted from inside this call.
    /// </remarks>
    public void ContactUp(int id, double x, double y, long timeMs)
    {
        Contact? contact = Find(id);
        if (contact is null)
        {
            return;
        }

        // What the finger did in its last moment on the pad is its lift, not a movement: a lift never moves the pointer.
        _waitingMoves.Clear();
        Advance(timeMs);

        if (IsUsable(x, y))
        {
            contact.Rebase(x, y, timeMs);
        }

        ReleaseIfTravelled(contact);
        _contacts.Remove(contact);

        if (_contacts.Count == 0 && IsForgivenTap(contact, timeMs))
        {
            _tapPossible = true;
        }

        if (ReferenceEquals(_dragContact, contact))
        {
            _dragContact = null;
            _sink.ButtonUp(MouseButton.Left);
        }

        switch (_contacts.Count)
        {
            case 0:
                EndTouch(timeMs);
                break;

            case 1:
                if (!_tapPossible)
                {
                    // The finger that remains after a two-finger gesture starts over from where it
                    // is: no jump, and no pointer movement from the other finger's sloppy lift.
                    _contacts[0].Hold(timeMs);
                }

                break;

            case 2:
                ResetScroll();
                break;
        }
    }

    /// <summary>
    /// Lets time pass without a contact event, so a touch that does not move can still stop being a
    /// tap: a motionless second touch after a tap becomes a drag, and a resting finger starts moving
    /// the pointer with its first movement.
    /// </summary>
    /// <param name="timeMs">The current time in milliseconds, from the same source as the contact events.</param>
    /// <remarks>
    /// Calling this is optional and may happen at any rate; see <see cref="NextTickTimeMs"/> for the
    /// moment it matters. Without it the same transitions happen on the next contact event.
    /// </remarks>
    public void Tick(long timeMs) => Advance(timeMs);

    /// <summary>
    /// Abandons everything in progress: releases the left button if a drag holds it, forgets all
    /// contacts and forgets the last tap. Use it when touch capture is lost, the pad is hidden or
    /// the application closes.
    /// </summary>
    /// <remarks>
    /// Later <see cref="ContactMove"/> and <see cref="ContactUp"/> calls for the forgotten contacts
    /// are ignored. Calling this again has no effect.
    /// </remarks>
    public void Cancel()
    {
        bool wasDragging = _dragContact is not null;

        _contacts.Clear();
        _dragContact = null;
        _dragArmed = false;
        _tapPossible = false;
        _touchContacts = 0;
        _lastTapTime = null;
        _moveRemainderX = 0;
        _moveRemainderY = 0;
        _waitingMoves.Clear();
        _touchActed = false;
        ResetScroll();

        if (wasDragging)
        {
            _sink.ButtonUp(MouseButton.Left);
        }
    }

    private static bool IsUsable(double x, double y) =>
        Math.Abs(x) <= MaxCoordinate && Math.Abs(y) <= MaxCoordinate;

    private static double Factor(double value) => value > 0 ? Math.Min(value, MaxFactor) : 0;

    /// <summary>Removes the whole part from an accumulator and returns it, leaving the fraction.</summary>
    private static int TakeWhole(ref double accumulator)
    {
        double whole = Math.Truncate(accumulator);
        if (Math.Abs(whole) <= MaxStep)
        {
            accumulator -= whole;
            return (int)whole;
        }

        accumulator = 0;
        return whole > 0 ? MaxStep : -MaxStep;
    }

    private Contact? Find(int id)
    {
        foreach (Contact contact in _contacts)
        {
            if (contact.Id == id)
            {
                return contact;
            }
        }

        return null;
    }

    private void BeginTouch(long timeMs)
    {
        _touchContacts = 0;
        _tapPossible = true;
        _touchActed = false;
        _moveRemainderX = 0;
        _moveRemainderY = 0;
        _waitingMoves.Clear();

        long window = Math.Max(0, _settings.DoubleTapWindowMs);
        _dragArmed = _settings.TapToClick
            && _lastTapTime is long tapTime
            && timeMs >= tapTime
            && timeMs - tapTime <= window;
        _lastTapTime = null;
    }

    private void EndTouch(long timeMs)
    {
        bool tapped = _tapPossible && _settings.TapToClick;
        int contacts = _touchContacts;

        _tapPossible = false;
        _dragArmed = false;
        _touchContacts = 0;

        if (!tapped)
        {
            return;
        }

        if (contacts == 1)
        {
            _lastTapTime = timeMs;
            Click(MouseButton.Left);
        }
        else if (contacts == 2)
        {
            Click(MouseButton.Right);
        }
    }

    private void Click(MouseButton button)
    {
        _sink.ButtonDown(button);
        _sink.ButtonUp(button);
    }

    /// <summary>Ends the hold-back of every contact that has been down longer than a tap may last.</summary>
    private void Advance(long timeMs)
    {
        EmitDueMoves(timeMs);
        long limit = TapDurationLimit;
        for (int i = 0; i < _contacts.Count; i++)
        {
            Contact contact = _contacts[i];
            if (contact.Held && timeMs - contact.AnchorTime > limit)
            {
                Release(contact);
            }
        }
    }

    /// <summary>Ends the hold-back of a contact that has travelled farther than a tap may.</summary>
    private void ReleaseIfTravelled(Contact contact)
    {
        double limit = _settings.TapMaxTravel > 0 ? _settings.TapMaxTravel : 0;
        if (contact.Held && contact.TravelFromAnchor > limit)
        {
            Release(contact);
        }
    }

    /// <summary>
    /// Ends the hold-back of a contact. The touch can no longer be a tap, and if it followed a tap
    /// closely enough this is the moment it becomes a drag.
    /// </summary>
    private void Release(Contact contact)
    {
        contact.Release();
        _tapPossible = false;

        bool startDrag = _dragArmed && _settings.TapToClick;
        _dragArmed = false;
        if (startDrag)
        {
            _dragContact = contact;
            _touchActed = true;
            _sink.ButtonDown(MouseButton.Left);
        }
    }

    /// <summary>
    /// A short one-finger touch that travelled a little too far for a tap, but lifted before any of that travel
    /// had moved the pointer: nobody saw it move, so it is the tap it was meant to be.
    /// </summary>
    private bool IsForgivenTap(Contact contact, long timeMs)
    {
        double slop = _settings.TapMaxTravel > 0 ? _settings.TapMaxTravel : 0;
        return !_tapPossible
            && !_touchActed
            && _touchContacts == 1
            && _settings.TapForgivenTravel > slop
            && contact.FarthestFromLanding <= _settings.TapForgivenTravel
            && timeMs >= contact.LandingTime
            && timeMs - contact.LandingTime <= TapDurationLimit;
    }

    private void MovePointer(Contact contact, double dx, double dy, long timeMs)
    {
        double gain = Factor(_settings.Speed);
        if (_settings.Acceleration)
        {
            gain *= PointerAcceleration.Gain(contact.Speed);
        }

        double moveX = dx * gain;
        double moveY = dy * gain;

        // A slow finger is aiming: its movement waits a moment, and is dropped if the finger lifts first.
        // Movement behind waiting movement waits too, so nothing overtakes.
        long guard = Math.Max(0, _settings.LiftGuardMs);
        bool slow = guard > 0 && !(contact.SpeedBeforeMove >= _settings.LiftGuardSpeed);
        if (slow || _waitingMoves.Count > 0)
        {
            _waitingMoves.Enqueue((slow ? timeMs + guard : timeMs, moveX, moveY));
            EmitDueMoves(timeMs);
            return;
        }

        EmitMove(moveX, moveY);
    }

    /// <summary>Passes on the waiting pointer movement whose time has come.</summary>
    private void EmitDueMoves(long timeMs)
    {
        if (_waitingMoves.Count == 0)
        {
            return;
        }

        double moveX = 0;
        double moveY = 0;
        bool any = false;
        while (_waitingMoves.Count > 0 && _waitingMoves.Peek().Due <= timeMs)
        {
            (_, double x, double y) = _waitingMoves.Dequeue();
            moveX += x;
            moveY += y;
            any = true;
        }

        if (any)
        {
            EmitMove(moveX, moveY);
        }
    }

    private void EmitMove(double moveX, double moveY)
    {
        _moveRemainderX += moveX;
        _moveRemainderY += moveY;
        int stepX = TakeWhole(ref _moveRemainderX);
        int stepY = TakeWhole(ref _moveRemainderY);
        if (stepX != 0 || stepY != 0)
        {
            _touchActed = true;
            _sink.Move(stepX, stepY);
        }
    }

    private void ResetScroll()
    {
        _scrollAxis = ScrollAxis.Undecided;
        _axisNetX = 0;
        _axisNetY = 0;
        _axisSwitch = 0;
        _wheelX = 0;
        _wheelY = 0;
    }

    /// <summary>Follows the averaged two-finger movement to decide which axis scrolls.</summary>
    private void TrackScrollAxis(double dx, double dy)
    {
        switch (_scrollAxis)
        {
            case ScrollAxis.Undecided:
                _axisNetX += dx;
                _axisNetY += dy;
                double netX = Math.Abs(_axisNetX);
                double netY = Math.Abs(_axisNetY);
                double major = Math.Max(netX, netY);
                double minor = Math.Min(netX, netY);
                bool clear = major >= AxisLockTravel && major >= AxisLockRatio * minor;
                if (clear || major >= AxisForcedLockTravel)
                {
                    LockScrollAxis(netY >= netX ? ScrollAxis.Vertical : ScrollAxis.Horizontal);
                }

                break;

            case ScrollAxis.Vertical:
                LeanAcross(across: Math.Abs(dx), along: Math.Abs(dy), ScrollAxis.Horizontal);
                break;

            case ScrollAxis.Horizontal:
                LeanAcross(across: Math.Abs(dy), along: Math.Abs(dx), ScrollAxis.Vertical);
                break;
        }
    }

    /// <summary>
    /// Hysteresis of the axis lock: travel across the locked axis fills a leaky bucket that travel
    /// along the axis drains twice as fast. Only a full bucket switches the axis.
    /// </summary>
    private void LeanAcross(double across, double along, ScrollAxis otherAxis)
    {
        _axisSwitch = Math.Max(0, _axisSwitch + across - (AxisSwitchRatio * along));
        if (_axisSwitch >= AxisSwitchTravel)
        {
            LockScrollAxis(otherAxis);
        }
    }

    private void LockScrollAxis(ScrollAxis axis)
    {
        _scrollAxis = axis;
        _axisSwitch = 0;

        // Whatever accumulated on the axis that does not scroll is dropped.
        if (axis == ScrollAxis.Vertical)
        {
            _wheelX = 0;
        }
        else
        {
            _wheelY = 0;
        }
    }

    private void Scroll(double dx, double dy)
    {
        double scale = WheelDeltaPerUnit * Factor(_settings.ScrollSpeed);
        if (!_settings.NaturalScrolling)
        {
            scale = -scale;
        }

        // Natural: fingers down moves the content down, which is the wheel turned up (positive);
        // fingers right moves the content right, which is scrolling left (negative).
        // Until the axis is decided both directions accumulate, so nothing is lost by waiting.
        if (_scrollAxis != ScrollAxis.Horizontal)
        {
            _wheelY += dy * scale;
        }

        if (_scrollAxis != ScrollAxis.Vertical)
        {
            _wheelX -= dx * scale;
        }

        switch (_scrollAxis)
        {
            case ScrollAxis.Vertical:
                EmitWheel(ref _wheelY, horizontal: false);
                break;

            case ScrollAxis.Horizontal:
                EmitWheel(ref _wheelX, horizontal: true);
                break;
        }
    }

    private void EmitWheel(ref double accumulator, bool horizontal)
    {
        if (Math.Abs(accumulator) < MinWheelStep)
        {
            return;
        }

        _sink.Wheel(TakeWhole(ref accumulator), horizontal);
    }
}
