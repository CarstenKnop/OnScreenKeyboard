namespace OnScreenKeyboard.Touchpad;

/// <summary>A mouse button that can be pressed and released through an <see cref="IMouseSink"/>.</summary>
/// <remarks>
/// <see cref="TouchpadGestureEngine"/> itself only presses <see cref="Left"/> (tap, tap-and-drag) and
/// <see cref="Right"/> (two-finger tap). <see cref="Middle"/> exists so that the same sink can serve
/// the on-screen mouse buttons of the host application.
/// </remarks>
public enum MouseButton
{
    /// <summary>The primary (left) button.</summary>
    Left,

    /// <summary>The secondary (right) button.</summary>
    Right,

    /// <summary>The middle (wheel) button.</summary>
    Middle,
}
