using Xunit.Abstractions;
using static OnScreenKeyboard.Touchpad.Tests.RecordingSink;

namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>
/// Drives the engine with long pseudo-random event streams, including the mistakes a host can make
/// (unknown and repeated ids, unusable positions, time running backwards, Cancel at any moment,
/// settings changed in the middle of a gesture), and checks after every call the rules that must
/// hold whatever happens. The streams are seeded, so a failure names the seed and step that
/// reproduce it.
/// </summary>
public class RandomizedInvariantTests(ITestOutputHelper output)
{
    private const int SeedCount = 25;
    private const int StepsPerSeed = 4000;

    [Fact]
    public void Random_event_streams_never_break_the_rules()
    {
        var tally = new Tally();
        for (int seed = 1; seed <= SeedCount; seed++)
        {
            new Session(seed, tally).Play(StepsPerSeed);
        }

        output.WriteLine(
            $"Left clicks {tally.LeftClicks}, right clicks {tally.RightClicks}, drags {tally.Drags}, " +
            $"cancelled drags {tally.CancelledDrags}, moves {tally.Moves}, " +
            $"vertical wheel steps {tally.VerticalWheelSteps}, horizontal wheel steps {tally.HorizontalWheelSteps}");

        // The rules only mean something if the streams reached every gesture.
        Assert.True(tally.LeftClicks > 0, "No stream contained a left click.");
        Assert.True(tally.RightClicks > 0, "No stream contained a right click.");
        Assert.True(tally.Drags > 0, "No stream contained a drag.");
        Assert.True(tally.CancelledDrags > 0, "No stream cancelled a drag.");
        Assert.True(tally.Moves > 0, "No stream moved the pointer.");
        Assert.True(tally.VerticalWheelSteps > 0, "No stream scrolled vertically.");
        Assert.True(tally.HorizontalWheelSteps > 0, "No stream scrolled horizontally.");
    }

    /// <summary>How often the streams reached each gesture, over all seeds.</summary>
    private sealed class Tally
    {
        public int LeftClicks { get; set; }

        public int RightClicks { get; set; }

        public int Drags { get; set; }

        public int CancelledDrags { get; set; }

        public int Moves { get; set; }

        public int VerticalWheelSteps { get; set; }

        public int HorizontalWheelSteps { get; set; }
    }

    /// <summary>One seeded stream of events, with a model of which fingers are down.</summary>
    private sealed class Session
    {
        private const int MaxId = 4;

        /// <summary>Movement shared by all fingers per event, so that swipes and scrolls happen.</summary>
        private static readonly (double X, double Y)[] Drifts =
        [
            (0, 0), (0.3, -0.2), (0, 2.5), (0, -2.5), (2.5, 0), (-2.5, 0), (1.5, 1.5), (-2, 1),
        ];

        private static readonly string[][] AllowedLiftOutcomes =
        [
            [],
            [LeftUp],
            [LeftDown, LeftUp],
            [RightDown, RightUp],
        ];

        private readonly int _seed;
        private readonly Tally _tally;
        private readonly Random _random;
        private readonly TouchpadSettings _settings = new();
        private readonly RecordingSink _sink = new();
        private readonly TouchpadGestureEngine _engine;
        private readonly Dictionary<int, (double X, double Y)> _down = [];
        private (double X, double Y) _drift;
        private long _time;
        private int _step;
        private int _touchStart;

        public Session(int seed, Tally tally)
        {
            _seed = seed;
            _tally = tally;
            _random = new Random(seed);
            _engine = new TouchpadGestureEngine(_sink, _settings);
        }

        private enum Call
        {
            Down,
            Move,
            Up,
            Tick,
            Cancel,
        }

        public void Play(int steps)
        {
            for (_step = 0; _step < steps; _step++)
            {
                _time += _random.Next(100) == 0 ? -_random.Next(1, 60) : _random.Next(0, 25);

                int roll = _random.Next(1000);
                if (roll < 100)
                {
                    Down();
                }
                else if (roll < 220)
                {
                    Up();
                }
                else if (roll < 820)
                {
                    Move();
                }
                else if (roll < 940)
                {
                    Invoke(Call.Tick, () => _engine.Tick(_time), () => { });
                }
                else if (roll < 960)
                {
                    _drift = Drifts[_random.Next(Drifts.Length)];
                }
                else if (roll < 970)
                {
                    Invoke(Call.Cancel, _engine.Cancel, _down.Clear);
                }
                else
                {
                    ChangeSetting();
                }
            }

            foreach ((int id, (double x, double y)) in _down.ToArray())
            {
                _time += 10;
                Invoke(Call.Up, () => _engine.ContactUp(id, x, y, _time), () => _down.Remove(id));
            }

            Check(_engine.ContactCount == 0, "contacts remain after every finger lifted");
            Check(!_sink.AnyButtonHeld, "a button is down after every finger lifted");

            _tally.Moves += _sink.Moves.Count;
            _tally.VerticalWheelSteps += _sink.WheelSteps.Count(step => !step.Horizontal);
            _tally.HorizontalWheelSteps += _sink.WheelSteps.Count(step => step.Horizontal);
        }

        private T Pick<T>(params T[] values) => values[_random.Next(values.Length)];

        private double Noise(double amplitude) => ((_random.NextDouble() * 2) - 1) * amplitude;

        private int PickDownId() => _down.Keys.ElementAt(_random.Next(_down.Count));

        private int FreeId()
        {
            for (int id = 1; id <= MaxId; id++)
            {
                if (!_down.ContainsKey(id))
                {
                    return id;
                }
            }

            return _random.Next(1, MaxId + 1);
        }

        private void Down()
        {
            // Mostly a new finger; sometimes a repeated ContactDown for a finger that is down.
            int id = _random.Next(5) == 0 ? _random.Next(1, MaxId + 1) : FreeId();
            (double X, double Y) position = _down.TryGetValue(id, out var current) && _random.Next(2) == 0
                ? (current.X + Noise(3), current.Y + Noise(3))
                : (_random.NextDouble() * 300, _random.NextDouble() * 300);
            bool usable = _random.Next(50) != 0;
            double x = usable ? position.X : double.NaN;

            Invoke(
                Call.Down,
                () => _engine.ContactDown(id, x, position.Y, _time),
                () =>
                {
                    if (usable)
                    {
                        _down[id] = position;
                    }
                });
        }

        private void Move()
        {
            int id = _down.Count > 0 && _random.Next(10) != 0 ? PickDownId() : _random.Next(0, MaxId + 2);
            if (!_down.TryGetValue(id, out var current))
            {
                // An id that is not down: the engine must ignore it.
                Invoke(Call.Move, () => _engine.ContactMove(id, 10, 10, _time), () => { });
                return;
            }

            double x = current.X + _drift.X + Noise(1);
            double y = current.Y + _drift.Y + Noise(1);
            int kind = _random.Next(100);
            if (kind < 3)
            {
                x += Noise(60);
                y += Noise(60);
            }

            bool usable = kind < 98;
            double reportedX = usable ? x : double.PositiveInfinity;

            Invoke(
                Call.Move,
                () => _engine.ContactMove(id, reportedX, y, _time),
                () =>
                {
                    if (usable)
                    {
                        _down[id] = (x, y);
                    }
                });
        }

        private void Up()
        {
            int id = _down.Count > 0 && _random.Next(7) != 0 ? PickDownId() : _random.Next(0, MaxId + 2);
            (double x, double y) = _down.TryGetValue(id, out var current) ? current : (5.0, 5.0);
            if (_random.Next(5) == 0)
            {
                // The lift is reported somewhere other than the last movement.
                x += Noise(15);
                y += Noise(15);
            }

            if (_random.Next(30) == 0)
            {
                x = double.NaN;
            }

            Invoke(Call.Up, () => _engine.ContactUp(id, x, y, _time), () => _down.Remove(id));
        }

        private void ChangeSetting()
        {
            switch (_random.Next(8))
            {
                case 0:
                    _settings.Speed = Pick(1.0, 1.0, 0.5, 2.5, 0.0, double.NaN);
                    break;
                case 1:
                    _settings.Acceleration = _random.Next(2) == 0;
                    break;
                case 2:
                    _settings.TapToClick = _random.Next(4) != 0;
                    break;
                case 3:
                    _settings.NaturalScrolling = _random.Next(2) == 0;
                    break;
                case 4:
                    _settings.ScrollSpeed = Pick(1.0, 1.0, 3.0, 0.0, -2.0);
                    break;
                case 5:
                    _settings.TapMaxDurationMs = Pick(200, 200, 100, 0, 500, -50);
                    break;
                case 6:
                    _settings.TapMaxTravel = Pick(8.0, 8.0, 20.0, 0.0, double.NaN);
                    break;
                default:
                    _settings.DoubleTapWindowMs = Pick(300, 300, 0, 1000, -5);
                    break;
            }
        }

        /// <summary>Makes one call into the engine, updates the model, and checks the rules.</summary>
        private void Invoke(Call call, Action action, Action updateModel)
        {
            int mark = _sink.Events.Count;
            int countBefore = _down.Count;
            bool wasDragging = _engine.IsDragging;

            try
            {
                action();
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(Where($"{call} failed: {exception.Message}"), exception);
            }

            updateModel();
            if (countBefore == 0 && _down.Count > 0)
            {
                _touchStart = mark;
            }

            List<string> emitted = _sink.Events.GetRange(mark, _sink.Events.Count - mark);
            Verify(call, emitted, countBefore, wasDragging);
        }

        private void Verify(Call call, List<string> emitted, int countBefore, bool wasDragging)
        {
            int count = _down.Count;
            Check(_engine.ContactCount == count, $"ContactCount is {_engine.ContactCount}, expected {count}");
            Check(_engine.IsDragging == _sink.IsHeld(MouseButton.Left), "IsDragging does not match the left button");
            Check(!_sink.IsHeld(MouseButton.Right), "the right button was left down");
            Check(!_sink.IsHeld(MouseButton.Middle), "the middle button was pressed");
            Check(count > 0 || !_sink.AnyButtonHeld, "a button is down with no finger on the pad");

            bool moved = emitted.Any(IsMove);
            bool scrolled = emitted.Any(IsWheel);

            switch (call)
            {
                case Call.Down:
                case Call.Move:
                case Call.Tick:
                    // Movement of a slow finger is passed on a moment later: by the next movement or by a tick.
                    Check(!moved || ((call is Call.Move or Call.Tick) && count == 1), "the pointer moved without exactly one finger down, or in a landing");
                    Check(!scrolled || (call == Call.Move && count == 2), "scrolling outside a two-finger movement");
                    Check(count < 3 || emitted.Count == 0, "something was emitted with three or more fingers down");
                    Check(!emitted.Contains(LeftUp) && !emitted.Contains(RightDown), "a click or release without a lift");
                    Check(!emitted.Contains(LeftDown) || (countBefore == 1 && !wasDragging), "a drag started without a single finger");
                    if (!wasDragging && _engine.IsDragging)
                    {
                        _tally.Drags++;
                    }

                    break;

                case Call.Up:
                    Check(
                        AllowedLiftOutcomes.Any(outcome => outcome.SequenceEqual(emitted)),
                        $"a lift emitted [{string.Join(", ", emitted)}]");
                    bool clicked = emitted.Contains(LeftDown) || emitted.Contains(RightDown);
                    Check(!clicked || count == 0, "a click before the last finger lifted");
                    if (clicked)
                    {
                        // A tap never moves the pointer or scrolls, from its first touch to its click.
                        Check(
                            !_sink.Events.Skip(_touchStart).Any(e => IsMove(e) || IsWheel(e)),
                            "a touch that moved the pointer or scrolled ended in a click");
                    }

                    if (emitted.Contains(LeftDown))
                    {
                        _tally.LeftClicks++;
                    }

                    if (emitted.Contains(RightDown))
                    {
                        _tally.RightClicks++;
                    }

                    break;

                case Call.Cancel:
                    Check(
                        wasDragging ? emitted.SequenceEqual([LeftUp]) : emitted.Count == 0,
                        $"Cancel emitted [{string.Join(", ", emitted)}]");
                    if (wasDragging)
                    {
                        _tally.CancelledDrags++;
                    }

                    break;
            }
        }

        private void Check(bool condition, string rule) => Assert.True(condition, Where(rule));

        private string Where(string message) => $"Seed {_seed}, step {_step}, time {_time}: {message}";
    }
}
