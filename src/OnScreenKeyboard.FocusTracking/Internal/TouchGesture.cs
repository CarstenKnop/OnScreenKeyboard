namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>A point on the virtual screen in physical pixels.</summary>
internal readonly record struct ScreenPoint(int X, int Y);

/// <summary>
/// An immutable snapshot of one touch gesture: everything between the first contact going down and
/// the last contact lifting, over all touch screens and pens.
/// </summary>
/// <param name="Id">Increases by one for every gesture.</param>
/// <param name="Down">When the first contact went down (<see cref="Clock.Now"/> time base).</param>
/// <param name="Up">When the last contact lifted; null while the gesture is still in progress.</param>
/// <param name="HitIgnoredWindow">
/// The gesture started on the keyboard or on another window of this process. Taken from the HID
/// position when the device reports one; otherwise from the system cursor, in which case it is only
/// final once the cursor moved or the gesture ended.
/// </param>
/// <param name="MaxContacts">The largest number of simultaneous contacts seen.</param>
/// <param name="Moved">The primary contact travelled further than a tap allows.</param>
/// <param name="DownPoint">Where the primary contact went down, from the HID report; null when it could not be mapped to the screen.</param>
/// <param name="UpPoint">The last reported position of the primary contact; null when it could not be mapped.</param>
/// <param name="CursorPoint">
/// Where the system cursor went during the gesture (touch moves the hidden cursor along); null when
/// the gesture has HID positions or the cursor did not move.
/// </param>
internal sealed record TouchGesture(
    long Id,
    TimeSpan Down,
    TimeSpan? Up,
    bool HitIgnoredWindow,
    int MaxContacts,
    bool Moved,
    ScreenPoint? DownPoint,
    ScreenPoint? UpPoint,
    ScreenPoint? CursorPoint)
{
    /// <summary>True for a single contact that stayed in place: the kind of touch that puts a caret into a text field.</summary>
    public bool IsTap => MaxContacts <= 1 && !Moved;

    /// <summary>True when at least one position of the gesture is known.</summary>
    public bool HasPosition => DownPoint is not null || UpPoint is not null || CursorPoint is not null;

    /// <summary>
    /// The top-level window under the place where the gesture started, by the system's own hit test, taken
    /// as soon as that place is known; 0 when it is unknown. A dialog, a menu or the taskbar lying over a
    /// field is a window of its own, so a tap on it is no tap on the field.
    /// </summary>
    public nint RootAtDown { get; init; }

    /// <summary>
    /// How many pixels beside a field still count as a tap on it while taps must hit the field: 12
    /// device-independent pixels on the monitor where the gesture started; 0 while that place is unknown.
    /// </summary>
    public int FieldMargin { get; init; }

    /// <summary>
    /// Tests whether any known position of the gesture lies inside <paramref name="bounds"/> grown by
    /// <paramref name="margin"/> pixels.
    /// </summary>
    public bool Touches(ScreenRect bounds, int margin) =>
        Inside(DownPoint, bounds, margin) || Inside(UpPoint, bounds, margin) || Inside(CursorPoint, bounds, margin);

    private static bool Inside(ScreenPoint? point, ScreenRect bounds, int margin) =>
        point is { } p && bounds.Contains(p.X, p.Y, margin);
}
