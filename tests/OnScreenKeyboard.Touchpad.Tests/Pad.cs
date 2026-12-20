namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>
/// An engine wired to a <see cref="RecordingSink"/>, with helpers that remember where each finger
/// is so a test can say "move finger 1 four units down".
/// </summary>
/// <remarks>
/// Pointer acceleration and the lift guard are off unless a test turns them on, so that pointer
/// travel can be asserted to the exact count and at the moment of the movement.
/// </remarks>
internal sealed class Pad
{
    private readonly Dictionary<int, (double X, double Y)> _fingers = [];

    public Pad(Action<TouchpadSettings>? configure = null)
    {
        Settings = new TouchpadSettings { Acceleration = false, LiftGuardMs = 0 };
        configure?.Invoke(Settings);
        Sink = new RecordingSink();
        Engine = new TouchpadGestureEngine(Sink, Settings);
    }

    public TouchpadSettings Settings { get; }

    public RecordingSink Sink { get; }

    public TouchpadGestureEngine Engine { get; }

    public List<string> Events => Sink.Events;

    /// <summary>The given action, repeated.</summary>
    public static string[] Times(int count, string action) => [.. Enumerable.Repeat(action, count)];

    /// <summary>Asserts that the sink has received exactly these actions, in this order, since the start.</summary>
    public void ShouldHaveEmitted(params string[] expected) => Assert.Equal(expected, Sink.Events);

    public void Down(int id, double x, double y, long timeMs)
    {
        _fingers[id] = (x, y);
        Engine.ContactDown(id, x, y, timeMs);
    }

    public void MoveTo(int id, double x, double y, long timeMs)
    {
        _fingers[id] = (x, y);
        Engine.ContactMove(id, x, y, timeMs);
    }

    public void MoveBy(int id, double dx, double dy, long timeMs)
    {
        (double x, double y) = _fingers[id];
        MoveTo(id, x + dx, y + dy, timeMs);
    }

    /// <summary>Lifts a finger where it is.</summary>
    public void Up(int id, long timeMs)
    {
        (double x, double y) = _fingers[id];
        _fingers.Remove(id);
        Engine.ContactUp(id, x, y, timeMs);
    }

    /// <summary>Finger 1 goes down at (50, 50) and lifts in the same place.</summary>
    public void Tap(long downTimeMs, long upTimeMs)
    {
        Down(1, 50, 50, downTimeMs);
        Up(1, upTimeMs);
    }

    /// <summary>
    /// Puts finger 1 down at (50, 50) at time 0 and lets it rest until its hold-back is over, so
    /// that every later movement of it moves the pointer.
    /// </summary>
    /// <returns>The time at which the finger is ready: 250.</returns>
    public long MovingFinger()
    {
        Down(1, 50, 50, 0);
        Engine.Tick(250);
        return 250;
    }

    /// <summary>Puts finger 1 down at (100, 100) and finger 2 at (200, 100), both at the same time.</summary>
    public void TwoFingersDown(long timeMs)
    {
        Down(1, 100, 100, timeMs);
        Down(2, 200, 100, timeMs);
    }

    /// <summary>
    /// Puts two fingers down at time 0 and lets them rest until a two-finger tap is ruled out, so
    /// that every later movement of them scrolls.
    /// </summary>
    /// <returns>The time at which the fingers are ready: 250.</returns>
    public long ScrollingFingers()
    {
        TwoFingersDown(0);
        Engine.Tick(250);
        return 250;
    }

    /// <summary>
    /// Moves fingers 1 and 2 together: in each step finger 1 moves by the given amount, then
    /// finger 2. The first step happens one interval after <paramref name="startTimeMs"/>.
    /// </summary>
    /// <returns>The time of the last step.</returns>
    public long TwoFingerSwipe(double dx, double dy, int steps, long startTimeMs, long intervalMs = 5)
    {
        long time = startTimeMs;
        for (int i = 0; i < steps; i++)
        {
            time += intervalMs;
            MoveBy(1, dx, dy, time);
            MoveBy(2, dx, dy, time);
        }

        return time;
    }
}
