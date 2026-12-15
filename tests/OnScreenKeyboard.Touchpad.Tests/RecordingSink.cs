namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>
/// A mouse sink that writes down every action and fails the test on an action no real mouse could
/// make sense of: an empty move, an empty wheel turn, a button pressed twice or released unpressed.
/// </summary>
internal sealed class RecordingSink : IMouseSink
{
    public const string LeftDown = "Down(Left)";
    public const string LeftUp = "Up(Left)";
    public const string RightDown = "Down(Right)";
    public const string RightUp = "Up(Right)";

    private readonly HashSet<MouseButton> _held = [];

    /// <summary>Every action in order, in the notation of the helpers below.</summary>
    public List<string> Events { get; } = [];

    /// <summary>Every pointer move in order.</summary>
    public List<(int Dx, int Dy)> Moves { get; } = [];

    /// <summary>Every wheel delta in order, with its axis.</summary>
    public List<(int Delta, bool Horizontal)> WheelSteps { get; } = [];

    public int TotalDx { get; private set; }

    public int TotalDy { get; private set; }

    public bool AnyButtonHeld => _held.Count > 0;

    public static string Moved(int dx, int dy) => $"Move({dx},{dy})";

    public static string WheelV(int delta) => $"Wheel({delta},V)";

    public static string WheelH(int delta) => $"Wheel({delta},H)";

    public static bool IsMove(string action) => action.StartsWith("Move(", StringComparison.Ordinal);

    public static bool IsWheel(string action) => action.StartsWith("Wheel(", StringComparison.Ordinal);

    public bool IsHeld(MouseButton button) => _held.Contains(button);

    public int Count(string action) => Events.Count(e => e == action);

    public void Move(int dx, int dy)
    {
        Assert.False(dx == 0 && dy == 0, "The engine emitted a move of zero.");
        TotalDx += dx;
        TotalDy += dy;
        Moves.Add((dx, dy));
        Events.Add(Moved(dx, dy));
    }

    public void ButtonDown(MouseButton button)
    {
        Assert.True(_held.Add(button), $"{button} was pressed while it was already down.");
        Events.Add($"Down({button})");
    }

    public void ButtonUp(MouseButton button)
    {
        Assert.True(_held.Remove(button), $"{button} was released while it was not down.");
        Events.Add($"Up({button})");
    }

    public void Wheel(int delta, bool horizontal)
    {
        Assert.NotEqual(0, delta);
        WheelSteps.Add((delta, horizontal));
        Events.Add(horizontal ? WheelH(delta) : WheelV(delta));
    }
}
