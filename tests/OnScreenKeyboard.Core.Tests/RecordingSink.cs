using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>
/// A key sink that writes down every event in order, as <c>Down(KeyA)</c> and <c>Up(KeyA)</c>, and fails
/// the test on a key-up for a key that is not down: the engine must never release what it did not press.
/// A key-down for a key that is already down is allowed, because that is what an auto-repeat sends.
/// </summary>
internal sealed class RecordingSink : IKeySink
{
    private readonly HashSet<string> _down = new(StringComparer.Ordinal);
    private readonly Action<string>? _observer;

    /// <param name="observer">Also receives every event, for a log shared with the engine's own events.</param>
    public RecordingSink(Action<string>? observer = null)
    {
        _observer = observer;
    }

    /// <summary>Every event in order.</summary>
    public List<string> Events { get; } = [];

    /// <summary>Ids of the keys that are down as far as the receiving application can tell.</summary>
    public IReadOnlyCollection<string> KeysDown => _down;

    public static string Down(KeyDefinition key) => $"Down({key.Id})";

    public static string Up(KeyDefinition key) => $"Up({key.Id})";

    public static bool IsDown(string recorded) => recorded.StartsWith("Down(", StringComparison.Ordinal);

    /// <summary>The key id inside a recorded event.</summary>
    public static string IdOf(string recorded) => recorded[(recorded.IndexOf('(', StringComparison.Ordinal) + 1)..^1];

    public bool IsKeyDown(KeyDefinition key) => _down.Contains(key.Id);

    public void KeyDown(KeyDefinition key)
    {
        Assert.NotNull(key);
        _down.Add(key.Id);
        Record(Down(key));
    }

    public void KeyUp(KeyDefinition key)
    {
        Assert.NotNull(key);
        if (!_down.Remove(key.Id))
        {
            Assert.Fail($"{key.Id} was released while it was not down. Events so far: {string.Join(", ", Events)}");
        }

        Record(Up(key));
    }

    private void Record(string recorded)
    {
        Events.Add(recorded);
        _observer?.Invoke(recorded);
    }
}
