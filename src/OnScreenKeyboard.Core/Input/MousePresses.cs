namespace OnScreenKeyboard.Core.Input;

/// <summary>
/// Keeps the release of a mouse button with its press. Each of the two messages is judged when it arrives (see
/// <see cref="MouseCopy"/>), and what is known at that moment can differ between them: a finger came down in
/// between, or the last one left more than a moment ago. A press that was acted on followed by a release that is
/// ignored would leave a key down for good, so a release goes the way of its press.
/// </summary>
public sealed class MousePresses
{
    /// <summary>A press was taken as a mouse click, and its release has not come yet.</summary>
    private bool _clicked;

    /// <summary>A press was ignored as the copy of a finger, and its release has not come yet.</summary>
    private bool _ignored;

    /// <summary>
    /// Notes a press and how it was judged: true for the copy of a finger (ignored), false for a mouse click
    /// (acted on). Returns that judgment, which stands.
    /// </summary>
    public bool Press(bool copy)
    {
        if (copy)
        {
            _ignored = true;
        }
        else
        {
            _clicked = true;
        }

        return copy;
    }

    /// <summary>
    /// The outcome for a release: true when it is to be ignored as the copy of a finger. The release of a press
    /// that is still open gets what the press got; with a press of each kind open (a mouse button held while a
    /// finger taps), the release ends the one its own judgment fits. Without an open press its own judgment stands.
    /// </summary>
    /// <param name="copy">How the release was judged by itself: true for the copy of a finger.</param>
    public bool Release(bool copy)
    {
        if (copy)
        {
            if (_ignored)
            {
                _ignored = false;
                return true;
            }

            if (_clicked)
            {
                // The release of a click that was acted on is never dropped.
                _clicked = false;
                return false;
            }

            return true;
        }

        if (_clicked)
        {
            _clicked = false;
            return false;
        }

        if (_ignored)
        {
            // The lift of a finger whose press was ignored: nothing was pressed that this could release.
            _ignored = false;
            return true;
        }

        return false;
    }
}
