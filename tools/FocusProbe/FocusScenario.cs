using OnScreenKeyboard.FocusTracking;
using OnScreenKeyboard.FocusTracking.Internal;

namespace FocusProbe;

/// <summary>An event the state machine raised in a scenario.</summary>
/// <param name="Time">The simulated time.</param>
/// <param name="Kind"><c>Gained</c>, <c>Touched</c>, <c>Lost</c> or <c>Forward</c>.</param>
/// <param name="Info">The element, for Gained, Touched and Forward.</param>
internal readonly record struct ScenarioEvent(TimeSpan Time, string Kind, TextFocusInfo? Info)
{
    /// <summary>A compact form for comparisons: <c>Gained A touch</c>, <c>Touched A</c>, <c>Lost</c>, <c>Forward A</c>.</summary>
    public override string ToString() => Kind switch
    {
        "Gained" => $"Gained {Info!.Name}{(Info.ByTouch ? " touch" : string.Empty)}",
        "Touched" => $"Touched {Info!.Name}",
        "Forward" => $"Forward {Info!.Name}",
        _ => Kind,
    };
}

/// <summary>
/// A simulated world for <see cref="FocusStateMachine"/> and <see cref="ContactTracker"/>: a clock, a
/// touch screen whose part right of x = 1000 is the keyboard, and the focused element the test sets.
/// Every evaluation handed to the state machine carries a handle that counts its release, so that
/// leaks and double releases show up.
/// </summary>
internal sealed class FocusScenario : IFocusEnvironment
{
    /// <summary>Touches at or right of this x land on the keyboard (an ignored window).</summary>
    public const int KeyboardLeft = 1000;

    private const nint TouchScreen = 0x10;
    private const nint PenDevice = 0x20;

    private readonly List<ScenarioEvent> _events = [];
    private readonly List<ScenarioEvent> _forwards = [];
    private Func<FocusEvaluation> _focused;
    private int _created;
    private int _released;
    private int _doubleReleases;

    public FocusScenario()
    {
        Tracker = new ContactTracker(
            () => Cursor,
            point => point.X >= KeyboardLeft,
            _ => 20,
            OnGestureEnded,
            windowAt: point => WindowAt?.Invoke(point) ?? 0,
            fieldMargin: point => FieldMarginAt?.Invoke(point) ?? 0);
        Machine = new FocusStateMachine(this);
        _focused = () => Other(UiaIds.Pane);
    }

    /// <summary>The top-level window at a screen position, as the system's hit test finds it; null: unknown everywhere (0).</summary>
    public Func<ScreenPoint, nint>? WindowAt { get; set; }

    /// <summary>The field margin of the monitor at a screen position (<see cref="TouchGesture.FieldMargin"/>); null: 0.</summary>
    public Func<ScreenPoint, int>? FieldMarginAt { get; set; }

    /// <summary>
    /// The top-level windows that are cloaked now, as Start is once it handed its search box over to Search.
    /// A window that was destroyed or hidden is simply not in here.
    /// </summary>
    public HashSet<nint> Cloaked { get; } = [];

    public FocusStateMachine Machine { get; }

    public ContactTracker Tracker { get; }

    /// <summary>The simulated time.</summary>
    public TimeSpan Now { get; private set; } = TimeSpan.FromSeconds(10);

    /// <summary>The system cursor; touch moves it in reality, tests move it by hand.</summary>
    public ScreenPoint? Cursor { get; set; } = new(500, 500);

    /// <summary>What <see cref="IFocusEnvironment.IsTextStillActive"/> answers.</summary>
    public TextLiveness Liveness { get; set; } = TextLiveness.Lost;

    /// <summary>How often the state machine asked for the focused element.</summary>
    public int Queries { get; private set; }

    /// <summary>How often the state machine asked whether a text field is still alive.</summary>
    public int LivenessQueries { get; private set; }

    public IReadOnlyList<ScenarioEvent> Events => _events;

    /// <summary>The TextFieldBroughtForward events, apart from <see cref="Events"/> so that the other tests need not list them.</summary>
    public IReadOnlyList<ScenarioEvent> Forwards => _forwards;

    public TimeSpan TouchWindow => TimeSpan.FromMilliseconds(700);

    public bool RequireTapInsideElement => true;

    /// <summary>What <see cref="IFocusEnvironment.TapMustHitField"/> answers; tests may change it at any time.</summary>
    public bool TapMustHitField { get; set; }

    public IReadOnlyList<TouchGesture> RecentGestures => Tracker.Recent;

    /// <summary>An editable element; equal names mean the same element.</summary>
    /// <param name="name">The element's name; equal names mean the same element.</param>
    /// <param name="bounds">The element's own rectangle.</param>
    /// <param name="processId">The process that owns it.</param>
    /// <param name="password">Whether it is a password field.</param>
    /// <param name="field">
    /// Where a tap must land while taps must hit the field, as the evaluator works it out (the editor
    /// around an input proxy, say); by default the element's own rectangle when it is big enough to tap.
    /// </param>
    /// <param name="root">The top-level window of the Win32 focus (<see cref="FocusEvaluation.RootWindow"/>); 0 when unknown.</param>
    /// <param name="fieldRoot">
    /// The top-level window that really holds the field when it is not <paramref name="root"/> (a pop-up that
    /// does not take the Win32 focus); 0: the same. As the evaluator does, it is only known
    /// (<see cref="FocusEvaluation.FieldRootWindow"/>) once the newest gesture went to another window than <paramref name="root"/>.
    /// </param>
    /// <param name="processName">The name of the process that owns it (SearchHost for the Search window of the shell).</param>
    public FocusEvaluation Edit(
        string name, ScreenRect bounds, uint processId = 100, bool password = false, ScreenRect? field = null, nint root = 0, nint fieldRoot = 0, string processName = "app") => new()
    {
        ProcessName = processName,
        Info = new TextFocusInfo(root != 0 ? root : 0x1000, processId, processName, "Edit", name, password, bounds, false),
        Key = $"{processId}:{name}",
        ControlTypeId = UiaIds.Edit,
        ProcessId = processId,
        RootWindow = root,
        FieldRootWindow = fieldRoot != 0 && Tracker.Recent is [{ RootAtDown: not 0 and var tapped }, ..] && tapped != root ? fieldRoot : 0,
        HitBounds = FocusEvaluator.HitTarget(bounds),
        FieldBounds = field ?? FocusEvaluator.HitTarget(bounds),
        Element = new Handle(this),
    };

    /// <summary>An element that is not editable.</summary>
    public FocusEvaluation Other(int controlTypeId, uint processId = 100) => new()
    {
        ControlTypeId = controlTypeId,
        ProcessId = processId,
        Element = new Handle(this),
    };

    /// <summary>Focus inside the keyboard or another window of this process.</summary>
    public FocusEvaluation Ignored() => new() { IsIgnored = true, Element = new Handle(this) };

    /// <summary>Moves the focus; with <paramref name="raiseEvent"/> false the change is silent, as with a lazy UI Automation tree.</summary>
    public void SetFocus(Func<FocusEvaluation> focused, bool raiseEvent = true)
    {
        _focused = focused;
        if (raiseEvent)
        {
            Machine.OnFocusChanged(focused(), Now, Now);
        }
    }

    /// <summary>The watcher starts: the focus thread looks at what already has focus.</summary>
    public void Start(Func<FocusEvaluation> focused)
    {
        _focused = focused;
        Machine.OnInitialFocus(focused());
    }

    /// <summary>A contact goes down, or moves, on the touch screen (with HID positions).</summary>
    public void Down(uint id, int x, int y) =>
        Tracker.Report(TouchScreen, [new ContactSample(id, true, new ScreenPoint(x, y), new ScreenPoint(x, y))], false, Now);

    /// <summary>A contact that is down moves.</summary>
    public void Move(uint id, int x, int y) => Down(id, x, y);

    /// <summary>A contact lifts.</summary>
    public void Up(uint id) => Tracker.Report(TouchScreen, [new ContactSample(id, false, null, null)], false, Now);

    /// <summary>One finger taps and lifts after <paramref name="milliseconds"/>.</summary>
    public void Tap(int x, int y, double milliseconds = 80)
    {
        Down(1, x, y);
        Advance(milliseconds);
        Up(1);
    }

    /// <summary>
    /// One finger taps on a touch screen that reports no position, and the cursor does not move: where
    /// the tap landed is unknown.
    /// </summary>
    public void TapWithoutPosition(double milliseconds = 80)
    {
        DownWithoutPosition(1);
        Advance(milliseconds);
        Up(1);
    }

    /// <summary>A contact goes down, or stays down, on a touch screen that reports no position.</summary>
    public void DownWithoutPosition(uint id) =>
        Tracker.Report(TouchScreen, [new ContactSample(id, true, null, null)], false, Now);

    /// <summary>
    /// A pen hovers to (<paramref name="x"/>, <paramref name="y"/>), which moves the cursor there, and taps
    /// on a display turned a quarter turn: its reports carry no screen position.
    /// </summary>
    public void PenTapWithoutPosition(int x, int y, double milliseconds = 80)
    {
        Cursor = new ScreenPoint(x, y);
        Advance(40);
        PenDownWithoutPosition(1);
        Advance(milliseconds);
        PenUp(1);
    }

    /// <summary>A pen tip touches, or stays down, on a display turned a quarter turn: no screen position.</summary>
    public void PenDownWithoutPosition(uint id) =>
        Tracker.Report(PenDevice, [new ContactSample(id, true, null, null)], false, Now, isPen: true);

    /// <summary>A pen tip lifts.</summary>
    public void PenUp(uint id) => Tracker.Report(PenDevice, [new ContactSample(id, false, null, null)], false, Now, isPen: true);

    /// <summary>Lets simulated time pass, running every timer of the tracker and the state machine that falls due.</summary>
    public void Advance(double milliseconds)
    {
        TimeSpan end = Now + TimeSpan.FromMilliseconds(milliseconds);
        while (Earliest(Machine.NextDue, Tracker.NextTick) is { } due && due <= end)
        {
            if (due > Now)
            {
                Now = due;
            }

            Tracker.Tick(Now);
            Machine.Tick(Now);
        }

        Now = end;
    }

    /// <summary>The events in compact form.</summary>
    public string[] EventNames() => [.. _events.Select(e => e.ToString())];

    /// <summary>The TextFieldBroughtForward events in compact form.</summary>
    public string[] ForwardNames() => [.. _forwards.Select(e => e.ToString())];

    /// <summary>Resets the state machine and tells whether every evaluation was released exactly once.</summary>
    public string? CheckReleases()
    {
        Machine.Reset();
        if (_doubleReleases > 0)
        {
            return $"{_doubleReleases} evaluation(s) released twice";
        }

        return _created == _released ? null : $"{_created - _released} of {_created} evaluation(s) never released";
    }

    public FocusEvaluation QueryFocus()
    {
        Queries++;
        return _focused();
    }

    public TextLiveness IsTextStillActive(FocusEvaluation text, FocusEvaluation current)
    {
        LivenessQueries++;
        return Liveness;
    }

    public void Release(FocusEvaluation evaluation) => evaluation.Element?.Dispose();

    /// <summary>As Win32 answers it: the tapped window is cloaked now, and the hit test finds the field's window at the place.</summary>
    public bool TappedWindowGaveWay(nint tappedRoot, ScreenPoint place, nint fieldRoot) =>
        tappedRoot != 0 && fieldRoot != 0 && Cloaked.Contains(tappedRoot) && (WindowAt?.Invoke(place) ?? 0) == fieldRoot;

    public void RaiseGained(TextFocusInfo info) => _events.Add(new ScenarioEvent(Now, "Gained", info));

    public void RaiseTouched(TextFocusInfo info) => _events.Add(new ScenarioEvent(Now, "Touched", info));

    public void RaiseBroughtForward(TextFocusInfo info) => _forwards.Add(new ScenarioEvent(Now, "Forward", info));

    public void RaiseLost() => _events.Add(new ScenarioEvent(Now, "Lost", null));

    private static TimeSpan? Earliest(TimeSpan? a, TimeSpan? b) => a is null ? b : b is null ? a : a < b ? a : b;

    private void OnGestureEnded(TouchGesture gesture) => Machine.OnGestureEnded(gesture);

    /// <summary>Stands in for a UI Automation element: counts its release.</summary>
    private sealed class Handle : IDisposable
    {
        private readonly FocusScenario _owner;
        private bool _released;

        public Handle(FocusScenario owner)
        {
            _owner = owner;
            owner._created++;
        }

        public void Dispose()
        {
            if (_released)
            {
                _owner._doubleReleases++;
                return;
            }

            _released = true;
            _owner._released++;
        }
    }
}
