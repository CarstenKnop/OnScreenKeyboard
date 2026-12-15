namespace OnScreenKeyboard.Touchpad;

/// <summary>
/// Receives the mouse actions that <see cref="TouchpadGestureEngine"/> derives from touch contacts.
/// The host application implements this interface and turns each call into real mouse input.
/// </summary>
/// <remarks>
/// The engine calls the sink synchronously from inside <see cref="TouchpadGestureEngine.ContactDown"/>,
/// <see cref="TouchpadGestureEngine.ContactMove"/>, <see cref="TouchpadGestureEngine.ContactUp"/>,
/// <see cref="TouchpadGestureEngine.Tick"/> and <see cref="TouchpadGestureEngine.Cancel"/>, on the
/// calling thread. Every <see cref="ButtonDown"/> is eventually followed by exactly one
/// <see cref="ButtonUp"/> for the same button.
/// </remarks>
public interface IMouseSink
{
    /// <summary>Moves the pointer relative to its current position.</summary>
    /// <param name="dx">Horizontal travel in pointer counts; positive is to the right.</param>
    /// <param name="dy">Vertical travel in pointer counts; positive is down.</param>
    void Move(int dx, int dy);

    /// <summary>Presses a mouse button.</summary>
    /// <param name="button">The button to press.</param>
    void ButtonDown(MouseButton button);

    /// <summary>Releases a mouse button.</summary>
    /// <param name="button">The button to release.</param>
    void ButtonUp(MouseButton button);

    /// <summary>Turns the mouse wheel.</summary>
    /// <param name="delta">
    /// Wheel travel where 120 is one notch. The engine emits fractions of a notch, so the value is
    /// usually not a multiple of 120. A positive vertical delta scrolls up (wheel turned away from
    /// the user); a positive horizontal delta scrolls to the right.
    /// </param>
    /// <param name="horizontal"><see langword="true"/> for the horizontal wheel, <see langword="false"/> for the vertical wheel.</param>
    void Wheel(int delta, bool horizontal);
}
