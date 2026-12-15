using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;
using static OnScreenKeyboard.Core.Tests.RecordingSink;
using static OnScreenKeyboard.Core.Tests.TestKeys;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>
/// Random sequences of presses, releases, repeats and resets, checked after every step against rules
/// that must always hold: the application sees exactly the keys the engine holds, nothing is released
/// that was not pressed, only the latest key repeats, and everything is up after ReleaseAll.
/// </summary>
public class RandomizedEngineTests
{
    private const int Fingers = 4;

    private static readonly KeyDefinition[] Pool =
    [
        A, B, E, H, Space, Backspace, Escape, CapsLock, ArrowUp, ArrowUpCompact,
        ShiftLeft, ShiftRight, ControlLeft, AltGr, MetaLeft,
    ];

    /// <summary>One definition per key id: ArrowUp and ArrowUpCompact are the same key.</summary>
    private static readonly KeyDefinition[] DistinctKeys = [.. Pool.DistinctBy(k => k.Id)];

    [Fact]
    public void Random_input_keeps_the_application_in_step_with_the_engine()
    {
        for (int seed = 1; seed <= 400; seed++)
        {
            new Simulation(seed, switchStickiness: false).Run(steps: 300);
        }
    }

    [Fact]
    public void Random_input_with_the_sticky_setting_switched_now_and_then_keeps_the_application_in_step_with_the_engine()
    {
        for (int seed = 1; seed <= 200; seed++)
        {
            new Simulation(seed, switchStickiness: true).Run(steps: 300);
        }
    }

    private sealed class Simulation(int seed, bool switchStickiness)
    {
        private readonly Random _random = new(seed);
        private readonly TestKeyboard _kb = new();
        private readonly Dictionary<int, KeyDefinition> _fingers = [];
        private readonly List<string> _trace = [];
        private KeyDefinition? _latestPlainPress;
        private int _step;
        private int _eventsCounted;
        private int _plainDowns;

        public void Run(int steps)
        {
            for (_step = 0; _step < steps; _step++)
            {
                int roll = _random.Next(100);
                if (roll < 45)
                {
                    Press();
                }
                else if (roll < 85)
                {
                    Release();
                }
                else if (roll < 95)
                {
                    RepeatTick();
                }
                else if (roll < 97)
                {
                    _trace.Add("ReleaseLatchedModifiers");
                    _kb.Engine.ReleaseLatchedModifiers();
                }
                else if (roll < 98 || !switchStickiness)
                {
                    ReleaseAll();
                }
                else
                {
                    _trace.Add($"StickyModifiers = {!_kb.Engine.StickyModifiers}");
                    int logLength = _kb.Log.Count;
                    _kb.Engine.StickyModifiers = !_kb.Engine.StickyModifiers;
                    Check(_kb.Log.Count == logLength, "changing StickyModifiers must not send anything");
                }

                CheckInvariants();
            }

            ReleaseAll();
            CheckInvariants();
            Check(_kb.Sink.KeysDown.Count == 0, "everything must be up after ReleaseAll");
            Check(!_kb.Engine.ActiveModifiers.Any(), "no modifier may be active after ReleaseAll");
        }

        private void Press()
        {
            int finger = _random.Next(1, Fingers + 1);
            KeyDefinition key = Pool[_random.Next(Pool.Length)];
            _trace.Add($"Press({finger}, {key.Id}{(key.When == KeyCondition.Always ? "" : " [compact]")})");

            // A finger that is already down first lets go of its key: that is a change of its own.
            int expectedChanges = _kb.StateChanges + (_fingers.ContainsKey(finger) ? 2 : 1);
            bool modifierAlreadyDown = key.Type == KeyType.Modifier && _fingers.Any(f => f.Key != finger && f.Value.Id == key.Id);
            _kb.Press(finger, key);
            _fingers[finger] = key;
            if (key.Type != KeyType.Modifier)
            {
                _latestPlainPress = key;
            }
            else if (!modifierAlreadyDown)
            {
                // A modifier that goes down (or is tapped) ends the repeat, like any other key.
                _latestPlainPress = null;
            }

            Check(_kb.StateChanges == expectedChanges, "Press must raise StateChanged once, after the release of the finger's previous key if it had one");
        }

        private void Release()
        {
            int finger = _random.Next(1, Fingers + 1);
            _trace.Add($"Release({finger})");

            int stateChanges = _kb.StateChanges;
            bool known = _fingers.Remove(finger);
            _kb.Release(finger);
            Check(_kb.StateChanges == stateChanges + (known ? 1 : 0), "Release must raise StateChanged once for a finger that was down, else never");
        }

        private void RepeatTick()
        {
            _trace.Add("RepeatTick");
            KeyDefinition? repeating = _kb.Engine.RepeatKey;
            int events = _kb.Sink.Events.Count;
            int typed = _kb.Typed.Count;

            _kb.Engine.RepeatTick();

            if (repeating is null)
            {
                Check(_kb.Sink.Events.Count == events && _kb.Typed.Count == typed, "RepeatTick without a repeat key must do nothing");
            }
            else
            {
                Check(
                    _kb.Sink.Events.Count == events + 1 && _kb.Sink.Events[^1] == Down(repeating) && _kb.Typed.Count == typed + 1,
                    "RepeatTick must send exactly one key-down for the repeat key and report it as typed");
            }
        }

        private void ReleaseAll()
        {
            _trace.Add("ReleaseAll");
            int stateChanges = _kb.StateChanges;
            _kb.Engine.ReleaseAll();
            _fingers.Clear();
            _latestPlainPress = null;
            Check(_kb.StateChanges == stateChanges + 1, "ReleaseAll must raise StateChanged once");
            Check(_kb.Sink.KeysDown.Count == 0, "ReleaseAll must let go of every key");
        }

        private void CheckInvariants()
        {
            foreach (KeyDefinition key in DistinctKeys)
            {
                bool fingerOnKey = _fingers.Values.Any(k => k.Id == key.Id);
                if (_kb.Engine.IsPressed(key) != fingerOnKey)
                {
                    Fail($"IsPressed({key.Id}) must be true exactly while a finger is on it");
                }

                ModifierState state = _kb.Engine.GetModifierState(key);
                if (key.Type == KeyType.Modifier)
                {
                    if (_kb.Sink.IsKeyDown(key) != (state != ModifierState.Up))
                    {
                        Fail($"{key.Id} ({state}) must be down in the application exactly while it is not Up");
                    }

                    if ((state == ModifierState.Held && !fingerOnKey) || (state == ModifierState.Latched && fingerOnKey))
                    {
                        Fail($"{key.Id} is {state} {(fingerOnKey ? "with" : "without")} a finger on it");
                    }
                }
                else if (_kb.Sink.IsKeyDown(key) != fingerOnKey || state != ModifierState.Up)
                {
                    Fail($"{key.Id} must be down in the application exactly while a finger is on it, and never report a modifier state");
                }
            }

            for (; _eventsCounted < _kb.Sink.Events.Count; _eventsCounted++)
            {
                string recorded = _kb.Sink.Events[_eventsCounted];
                if (IsDown(recorded) && Pool.First(k => k.Id == IdOf(recorded)).Type != KeyType.Modifier)
                {
                    _plainDowns++;
                }
            }

            Check(_kb.Typed.Count == _plainDowns, "KeyTyped must be raised once for every non-modifier key-down");

            string? expectedRepeat = _latestPlainPress is { Repeat: true } latest && _kb.Engine.IsPressed(latest) ? latest.Id : null;
            if (_kb.Engine.RepeatKey?.Id != expectedRepeat)
            {
                Fail($"the repeat key must be the latest pressed key while it is held ({expectedRepeat ?? "none"})");
            }

            string? announced = _kb.RepeatChanges.Count == 0 ? null : _kb.RepeatChanges[^1];
            Check(announced == _kb.Engine.RepeatKey?.Id, "RepeatKeyChanged must have announced the current repeat key");
        }

        private void Check(bool condition, string rule)
        {
            if (!condition)
            {
                Fail(rule);
            }
        }

        private void Fail(string rule) =>
            Assert.Fail(
                $"Seed {seed}, step {_step}: {rule}.{Environment.NewLine}" +
                $"Last steps: {string.Join(", ", _trace.TakeLast(25))}{Environment.NewLine}" +
                $"Last events: {string.Join(", ", _kb.Sink.Events.TakeLast(25))}");
    }
}
