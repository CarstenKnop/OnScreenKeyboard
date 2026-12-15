namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>One contact of a digitizer report.</summary>
/// <param name="Id">The contact identifier, unique per device while the contact is down.</param>
/// <param name="IsDown">True while the finger or pen tip touches the surface.</param>
/// <param name="Position">The contact position on the screen, or null when the device could not be mapped to the screen.</param>
/// <param name="Motion">
/// The contact position in pixels along the device's own axes, for measuring how far a contact
/// travelled whatever the display rotation; null when the device could not be mapped to a display.
/// </param>
internal readonly record struct ContactSample(uint Id, bool IsDown, ScreenPoint? Position, ScreenPoint? Motion);

/// <summary>
/// Turns per-device contact reports into gestures ("first contact down" to "last contact lifted").
/// All mutating members are called on the touch thread; <see cref="Recent"/> may be read from any thread.
/// </summary>
internal sealed class ContactTracker
{
    /// <summary>How long after the first contact the cursor is sampled to find the touched window when the device reports no position.</summary>
    internal static readonly TimeSpan WindowSamplingPeriod = TimeSpan.FromMilliseconds(100);

    /// <summary>A device that tracks contacts but stayed silent this long is taken to have lost its lift report.</summary>
    internal static readonly TimeSpan SilentContactTimeout = TimeSpan.FromSeconds(3);

    /// <summary>A device whose reports cannot be parsed counts as touched until it has been silent this long.</summary>
    internal static readonly TimeSpan ActivityTimeout = TimeSpan.FromMilliseconds(150);

    private const int RecentCapacity = 4;

    private readonly Func<ScreenPoint?> _cursorPosition;
    private readonly Func<ScreenPoint, bool> _isIgnoredAt;
    private readonly Func<ScreenPoint, int> _tapTolerance;
    private readonly Action<TouchGesture> _gestureEnded;
    private readonly Action<TouchGesture>? _startedElsewhere;
    private readonly Func<ScreenPoint, nint>? _windowAt;
    private readonly Func<ScreenPoint, int>? _fieldMargin;
    private readonly Dictionary<nint, DeviceState> _devices = [];

    private TouchGesture[] _recent = [];
    private long _nextId = 1;

    private TouchGesture? _active;
    private nint _primaryDevice;
    private uint _primaryContact;
    private ScreenPoint? _motionOrigin;
    private long _toleranceSquared;
    private ScreenPoint? _cursorAtDown;
    private bool _placeDecided;
    private bool _placeReported;

    /// <summary>Creates a tracker.</summary>
    /// <param name="cursorPosition">Returns the system cursor position, or null when it is unavailable.</param>
    /// <param name="isIgnoredAt">Tells whether the window at a screen position is the keyboard or belongs to this process.</param>
    /// <param name="tapTolerance">Returns how many pixels a contact at the given position may travel and still be a tap.</param>
    /// <param name="gestureEnded">Called on the touch thread when the last contact of a gesture lifted.</param>
    /// <param name="startedElsewhere">
    /// Called on the touch thread, once per gesture, as soon as a gesture is known to have started on
    /// another window than the ignored ones: at once when the device reports where the contact went
    /// down, else when the cursor moves with it. Not called when the place is never seen.
    /// </param>
    /// <param name="windowAt">Returns the top-level window at a screen position (<see cref="TouchGesture.RootAtDown"/>), or 0.</param>
    /// <param name="fieldMargin">Returns <see cref="TouchGesture.FieldMargin"/> for a gesture that starts at a screen position.</param>
    public ContactTracker(
        Func<ScreenPoint?> cursorPosition,
        Func<ScreenPoint, bool> isIgnoredAt,
        Func<ScreenPoint, int> tapTolerance,
        Action<TouchGesture> gestureEnded,
        Action<TouchGesture>? startedElsewhere = null,
        Func<ScreenPoint, nint>? windowAt = null,
        Func<ScreenPoint, int>? fieldMargin = null)
    {
        _cursorPosition = cursorPosition;
        _isIgnoredAt = isIgnoredAt;
        _tapTolerance = tapTolerance;
        _gestureEnded = gestureEnded;
        _startedElsewhere = startedElsewhere;
        _windowAt = windowAt;
        _fieldMargin = fieldMargin;
    }

    /// <summary>The most recent gestures, newest first, including the one in progress. Safe to read from any thread.</summary>
    public IReadOnlyList<TouchGesture> Recent => Volatile.Read(ref _recent);

    /// <summary>When <see cref="Tick"/> has to run next, or null when no contact is down.</summary>
    public TimeSpan? NextTick
    {
        get
        {
            TimeSpan? next = null;
            foreach (DeviceState device in _devices.Values)
            {
                if (device.Contacts.Count == 0)
                {
                    continue;
                }

                TimeSpan due = device.LastReport + device.Timeout;
                if (next is null || due < next)
                {
                    next = due;
                }
            }

            return next;
        }
    }

    /// <summary>Applies one parsed report of a device that reports contact state.</summary>
    /// <param name="device">The raw input device handle.</param>
    /// <param name="contacts">The valid contacts of the report.</param>
    /// <param name="allLifted">The report states that no contact is on the surface.</param>
    /// <param name="now">The current time.</param>
    /// <param name="isPen">The device is a pen, which moves the cursor while it hovers, before its tip touches.</param>
    public void Report(nint device, ReadOnlySpan<ContactSample> contacts, bool allLifted, TimeSpan now, bool isPen = false)
    {
        DeviceState state = GetDevice(device, SilentContactTimeout);
        state.LastReport = now;
        state.IsPen = isPen;
        if (allLifted)
        {
            state.Contacts.Clear();
        }

        foreach (ContactSample contact in contacts)
        {
            if (contact.IsDown)
            {
                state.Contacts[contact.Id] = contact;
            }
            else
            {
                state.Contacts.Remove(contact.Id);
            }
        }

        Update(device, contacts, now);
    }

    /// <summary>Notes a report of a device whose reports cannot be parsed: it counts as one contact until it falls silent.</summary>
    /// <param name="device">The raw input device handle.</param>
    /// <param name="now">The current time.</param>
    public void Activity(nint device, TimeSpan now)
    {
        DeviceState state = GetDevice(device, ActivityTimeout);
        state.LastReport = now;
        state.Contacts[0] = new ContactSample(0, true, null, null);
        Update(device, [], now);
    }

    /// <summary>Forgets a device that was unplugged; its contacts count as lifted.</summary>
    /// <param name="device">The raw input device handle.</param>
    /// <param name="now">The current time.</param>
    public void RemoveDevice(nint device, TimeSpan now)
    {
        if (_devices.Remove(device))
        {
            Update(device, [], now);
        }
    }

    /// <summary>Lifts the contacts of devices that have been silent for longer than their timeout.</summary>
    /// <param name="now">The current time.</param>
    public void Tick(TimeSpan now)
    {
        bool changed = false;
        foreach (DeviceState device in _devices.Values)
        {
            if (device.Contacts.Count > 0 && now - device.LastReport >= device.Timeout)
            {
                device.Contacts.Clear();
                changed = true;
            }
        }

        if (changed)
        {
            Update(0, [], now);
        }
    }

    private DeviceState GetDevice(nint device, TimeSpan timeout)
    {
        if (!_devices.TryGetValue(device, out DeviceState? state))
        {
            state = new DeviceState(timeout);
            _devices.Add(device, state);
        }

        return state;
    }

    private int TotalContacts()
    {
        int total = 0;
        foreach (DeviceState state in _devices.Values)
        {
            total += state.Contacts.Count;
        }

        return total;
    }

    private void Update(nint device, ReadOnlySpan<ContactSample> contacts, TimeSpan now)
    {
        int total = TotalContacts();
        if (total == 0)
        {
            if (_active is not null)
            {
                End(now);
            }
        }
        else if (_active is null)
        {
            Begin(device, contacts, total, now);
        }
        else
        {
            Continue(total, now);
        }
    }

    private void Begin(nint device, ReadOnlySpan<ContactSample> contacts, int total, TimeSpan now)
    {
        _primaryDevice = device;
        _primaryContact = 0;
        _motionOrigin = null;
        ScreenPoint? downPoint = null;
        foreach (ContactSample contact in contacts)
        {
            if (contact.IsDown)
            {
                _primaryContact = contact.Id;
                downPoint = contact.Position;
                _motionOrigin = contact.Motion ?? contact.Position;
                break;
            }
        }

        // The cursor may still be where the previous touch or the mouse left it (often on the
        // keyboard itself), so it only says where this touch is once it has moved. A HID
        // position decides at once. A pen whose position is not mapped (a display turned a quarter
        // turn) has moved the cursor to its tip while it hovered: the cursor is its place, unless the
        // cursor still moves as the gesture starts (Continue), which then decides as for a finger.
        _cursorAtDown = _cursorPosition();
        ScreenPoint? hoverPoint = downPoint is null && _devices.TryGetValue(device, out DeviceState? state) && state.IsPen ? _cursorAtDown : null;
        ScreenPoint? place = downPoint ?? hoverPoint;
        _placeDecided = downPoint is not null;
        bool ignored = place is { } point && _isIgnoredAt(point);

        long tolerance = (downPoint ?? _cursorAtDown) is { } origin ? _tapTolerance(origin) : 0;
        _toleranceSquared = tolerance * tolerance;

        _active = new TouchGesture(_nextId++, now, null, ignored, total, false, downPoint, downPoint, hoverPoint);
        if (place is { } at)
        {
            _active = AtPlace(_active, at);
        }

        _placeReported = false;
        Publish(_active);
        if (_placeDecided)
        {
            ReportPlace(_active);
        }
    }

    private void Continue(int total, TimeSpan now)
    {
        TouchGesture gesture = _active!;
        TouchGesture updated = gesture;

        if (total > gesture.MaxContacts)
        {
            updated = updated with { MaxContacts = total };
        }

        if (_devices.TryGetValue(_primaryDevice, out DeviceState? primary)
            && primary.Contacts.TryGetValue(_primaryContact, out ContactSample sample))
        {
            if (sample.Position is { } current && updated.UpPoint != current)
            {
                updated = updated with { UpPoint = current };
            }

            if (!updated.Moved && _motionOrigin is { } origin && (sample.Motion ?? sample.Position) is { } motion)
            {
                long dx = motion.X - origin.X;
                long dy = motion.Y - origin.Y;
                if ((dx * dx) + (dy * dy) > _toleranceSquared)
                {
                    updated = updated with { Moved = true };
                }
            }
        }

        bool placeFound = false;
        if (!_placeDecided && now - gesture.Down <= WindowSamplingPeriod
            && _cursorPosition() is { } cursor && cursor != _cursorAtDown)
        {
            _placeDecided = true;
            placeFound = true;
            updated = AtPlace(updated with { CursorPoint = cursor, HitIgnoredWindow = _isIgnoredAt(cursor) }, cursor);
        }

        if (!ReferenceEquals(updated, gesture))
        {
            _active = updated;
            Publish(updated);
        }

        if (placeFound)
        {
            ReportPlace(updated);
        }
    }

    private void End(TimeSpan now)
    {
        TouchGesture ended = _active! with { Up = now };
        _active = null;

        bool placeFound = false;
        if (!_placeDecided)
        {
            // Without a HID position and without cursor movement while the gesture started: a
            // cursor that moved by the time of the lift shows the place, an unmoved one means the
            // touch was where the cursor already was.
            if (_cursorPosition() is { } cursor && cursor != _cursorAtDown)
            {
                placeFound = true;
                ended = AtPlace(ended with { CursorPoint = cursor, HitIgnoredWindow = _isIgnoredAt(cursor) }, cursor);
            }
            else if (ended.CursorPoint is not null)
            {
                // A pen's hover position (Begin) that no cursor movement overrode: its place after all.
                placeFound = true;
            }
            else if (_cursorAtDown is { } before)
            {
                // Only a guess (the cursor may have stayed where the mouse left it): not reported as a place.
                ended = ended with { HitIgnoredWindow = _isIgnoredAt(before) };
            }
        }

        Publish(ended);
        if (placeFound)
        {
            ReportPlace(ended);
        }

        _gestureEnded(ended);
    }

    /// <summary>Notes, once the place where the gesture started is known, the window there and the field margin of its monitor.</summary>
    private TouchGesture AtPlace(TouchGesture gesture, ScreenPoint place) =>
        gesture with { RootAtDown = _windowAt?.Invoke(place) ?? 0, FieldMargin = _fieldMargin?.Invoke(place) ?? 0 };

    /// <summary>Tells, once per gesture, that it started on another window than the ignored ones.</summary>
    private void ReportPlace(TouchGesture gesture)
    {
        if (_placeReported)
        {
            return;
        }

        _placeReported = true;
        if (!gesture.HitIgnoredWindow)
        {
            _startedElsewhere?.Invoke(gesture);
        }
    }

    private void Publish(TouchGesture gesture)
    {
        TouchGesture[] current = _recent;
        TouchGesture[] next;
        if (current.Length > 0 && current[0].Id == gesture.Id)
        {
            next = (TouchGesture[])current.Clone();
            next[0] = gesture;
        }
        else
        {
            next = new TouchGesture[Math.Min(current.Length + 1, RecentCapacity)];
            next[0] = gesture;
            Array.Copy(current, 0, next, 1, next.Length - 1);
        }

        Volatile.Write(ref _recent, next);
    }

    private sealed class DeviceState(TimeSpan timeout)
    {
        public Dictionary<uint, ContactSample> Contacts { get; } = [];

        public TimeSpan Timeout { get; } = timeout;

        public TimeSpan LastReport { get; set; }

        /// <summary>The device is a pen (from its latest report).</summary>
        public bool IsPen { get; set; }
    }
}
