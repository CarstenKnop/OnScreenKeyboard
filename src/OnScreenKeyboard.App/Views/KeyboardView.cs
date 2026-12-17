using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// Draws the keys of a layout and turns touch, pen and mouse input into
/// <see cref="KeyboardEngine.Press"/> / <see cref="KeyboardEngine.Release"/> calls.
/// A key goes down when the pointer goes down and up when it is released or slides off the key;
/// every touch contact is tracked on its own, so several keys can be held at once.
/// </summary>
internal sealed class KeyboardView : Canvas
{
    public const double MainUnits = 16;
    public const double NavUnits = 3;
    public const double NumpadUnits = 4;
    public const double BlockGap = 0.4;
    public const double FunctionRowHeight = 0.8;
    public const double FunctionRowGap = 0.15;
    public const double MainRows = 5;

    private const int MousePointerId = -1;

    /// <summary>How far outside its key a finger may roll before the key is released, in key units.</summary>
    private const double SlideTolerance = 0.3;

    /// <summary>A touch beside the keys (in the gap between two blocks, say) goes to a key this near, in key units.</summary>
    private const double NearestKeyReach = 0.35;

    private readonly List<KeyCap> _caps = [];
    private readonly Dictionary<int, Track> _tracks = [];
    private KeyboardLayout? _layout;
    private KeyboardEngine? _engine;
    private bool _showFunctionRow = true;
    private bool _showNav;
    private bool _showNumpad;
    private bool _capsLock;
    private bool _numLock = true;
    private bool _scrollLock;
    private double _unit = 1;
    private double _bottomExtension;

    public KeyboardView()
    {
        // A transparent background makes the gaps between the keys hit-testable.
        Background = Brushes.Transparent;
        Focusable = false;
        ClipToBounds = true;
        UseLayoutRounding = true;

        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Stylus.SetIsTapFeedbackEnabled(this, false);
        Stylus.SetIsTouchFeedbackEnabled(this, false);
    }

    /// <summary>Raised after keys were added, removed or moved (for the test-state dump).</summary>
    public event Action? KeysArranged;

    /// <summary>A key was touched, and where on it: 0 to 1 from its left and top edge, a little outside when the touch was beside it.</summary>
    public event Action<KeyDefinition, double, double>? Touched;

    public bool ShowFunctionRow
    {
        get => _showFunctionRow;
        set => SetSection(ref _showFunctionRow, value);
    }

    public bool ShowNav
    {
        get => _showNav;
        set => SetSection(ref _showNav, value);
    }

    public bool ShowNumpad
    {
        get => _showNumpad;
        set => SetSection(ref _showNumpad, value);
    }

    /// <summary>
    /// How much taller the bottom row is than the others, in key units. At the bottom of the screen the space bar
    /// and its neighbours reach the screen's very edge, where a thumb that aims a little low still hits them.
    /// </summary>
    public double BottomExtension
    {
        get => _bottomExtension;
        set
        {
            if (Math.Abs(_bottomExtension - value) > 0.001)
            {
                _bottomExtension = value;
                ArrangeKeys();
            }
        }
    }

    /// <summary>Width of the visible sections in key units.</summary>
    public double UnitsWide =>
        MainUnits + (_showNav ? BlockGap + NavUnits : 0) + (_showNumpad ? BlockGap + NumpadUnits : 0);

    /// <summary>Height of the visible rows in key units.</summary>
    public double UnitsHigh => MainRows + _bottomExtension + (_showFunctionRow ? FunctionRowHeight + FunctionRowGap : 0);

    public IReadOnlyList<KeyCap> Caps => _caps;

    public void SetLayout(KeyboardLayout layout, KeyboardEngine engine)
    {
        // Keys are about to be replaced: let go of whatever is held on the old ones.
        CancelPointers();
        if (_engine is not null)
        {
            _engine.StateChanged -= UpdateVisuals;
        }

        _layout = layout;
        _engine = engine;
        _engine.StateChanged += UpdateVisuals;
        Rebuild();
    }

    public void SetLocks(bool capsLock, bool numLock, bool scrollLock)
    {
        if (capsLock == _capsLock && numLock == _numLock && scrollLock == _scrollLock)
        {
            return;
        }

        _capsLock = capsLock;
        _numLock = numLock;
        _scrollLock = scrollLock;
        UpdateVisuals();
    }

    /// <summary>Releases every pointer the view tracks (used when the keyboard hides).</summary>
    public void CancelPointers()
    {
        foreach (int id in _tracks.Keys.ToArray())
        {
            EndPress(id);
        }

        ReleaseAllTouchCaptures();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        ArrangeKeys();
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (BeginPress(TouchId(e), e.GetTouchPoint(this).Position))
        {
            CaptureTouch(e.TouchDevice);
        }

        // Handled: the touch must not be promoted to a mouse click as well.
        e.Handled = true;
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        MovePress(TouchId(e), e.GetTouchPoint(this).Position);
        e.Handled = true;
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        EndPress(TouchId(e));
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        EndPress(TouchId(e));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (IsTouch(e))
        {
            return;
        }

        if (BeginPress(MousePointerId, e.GetPosition(this)))
        {
            CaptureMouse();
        }

        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsTouch(e) && _tracks.ContainsKey(MousePointerId))
        {
            MovePress(MousePointerId, e.GetPosition(this));
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsTouch(e))
        {
            return;
        }

        EndPress(MousePointerId);
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        EndPress(MousePointerId);
    }

    /// <summary>Touch contacts are numbered from 0; shift them so they never collide with the mouse id.</summary>
    private static int TouchId(TouchEventArgs e) => e.TouchDevice.Id + 1;

    /// <summary>True for mouse events that WPF synthesised from a touch contact (pen input is kept).</summary>
    private static bool IsTouch(MouseEventArgs e) =>
        e.StylusDevice is { } stylus && (stylus.TabletDevice is null || stylus.TabletDevice.Type == TabletDeviceType.Touch);

    private bool BeginPress(int pointerId, Point position)
    {
        if (_engine is null)
        {
            return false;
        }

        EndPress(pointerId);
        KeyCap? cap = HitTest(position);
        if (cap is null)
        {
            return false;
        }

        _tracks[pointerId] = new Track(cap, position);
        _engine.Press(pointerId, cap.Key);
        Touched?.Invoke(cap.Key, (position.X - cap.Cell.X) / cap.Cell.Width, (position.Y - cap.Cell.Y) / cap.Cell.Height);
        return true;
    }

    private void MovePress(int pointerId, Point position)
    {
        if (_engine is null || !_tracks.TryGetValue(pointerId, out Track? track) || track.SlidOff)
        {
            return;
        }

        Rect allowed = Rect.Union(track.Cap.Cell, track.Start);
        double tolerance = _unit * SlideTolerance;
        allowed.Inflate(tolerance, tolerance);
        if (!allowed.Contains(position))
        {
            // The finger slid off: release the key, and ignore this contact until it lifts.
            track.SlidOff = true;
            _engine.Release(pointerId);
        }
    }

    private void EndPress(int pointerId)
    {
        if (_tracks.Remove(pointerId, out Track? track) && !track.SlidOff)
        {
            _engine?.Release(pointerId);
        }
    }

    /// <summary>The key at a place: the one whose cell it is in, else the nearest one when that is close by.</summary>
    private KeyCap? HitTest(Point position)
    {
        KeyCap? nearest = null;
        double shortest = _unit * NearestKeyReach;
        foreach (KeyCap cap in _caps)
        {
            Rect cell = cap.Cell;
            if (cell.Contains(position))
            {
                return cap;
            }

            double x = Math.Max(0, Math.Max(cell.Left - position.X, position.X - cell.Right));
            double y = Math.Max(0, Math.Max(cell.Top - position.Y, position.Y - cell.Bottom));
            double distance = Math.Sqrt((x * x) + (y * y));
            if (distance < shortest)
            {
                shortest = distance;
                nearest = cap;
            }
        }

        return nearest;
    }

    private void SetSection(ref bool field, bool value)
    {
        if (field == value)
        {
            return;
        }

        // Keys may disappear under a finger: let go of everything first.
        CancelPointers();
        _engine?.ReleaseAll();
        field = value;
        Rebuild();
    }

    private bool IsShown(KeyDefinition key) =>
        (key.Row != KeyDefinition.FunctionRow || _showFunctionRow)
        && key.Block switch
        {
            KeyBlock.Nav => _showNav,
            KeyBlock.Numpad => _showNumpad,
            _ => true,
        }
        && key.When switch
        {
            KeyCondition.NavShown => _showNav,
            KeyCondition.NavHidden => !_showNav,
            _ => true,
        };

    private void Rebuild()
    {
        Children.Clear();
        _caps.Clear();
        _tracks.Clear();
        if (_layout is null)
        {
            return;
        }

        foreach (KeyDefinition key in _layout.Keys.Where(IsShown))
        {
            var cap = new KeyCap(key);
            _caps.Add(cap);
            Children.Add(cap);
        }

        ArrangeKeys();
        UpdateVisuals();
    }

    private void ArrangeKeys()
    {
        if (_caps.Count == 0 || ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        double unitX = ActualWidth / UnitsWide;
        double unitY = ActualHeight / UnitsHigh;
        _unit = Math.Min(unitX, unitY);
        double gap = Math.Clamp(_unit * 0.09, 2, 7);

        double navOrigin = MainUnits + BlockGap;
        double numpadOrigin = navOrigin + (_showNav ? NavUnits + BlockGap : 0);
        double rowsTop = _showFunctionRow ? FunctionRowHeight + FunctionRowGap : 0;

        foreach (KeyCap cap in _caps)
        {
            KeyDefinition key = cap.Key;
            double origin = key.Block switch
            {
                KeyBlock.Nav => navOrigin,
                KeyBlock.Numpad => numpadOrigin,
                _ => 0,
            };

            bool functionRow = key.Row == KeyDefinition.FunctionRow;
            double top = functionRow ? 0 : rowsTop + key.Row;
            double height = functionRow ? FunctionRowHeight : key.Height;
            if (!functionRow && key.Row + key.Height >= MainRows - 0.01)
            {
                height += _bottomExtension;
            }

            var cell = new Rect((origin + key.X) * unitX, top * unitY, key.Width * unitX, height * unitY);
            cap.Place(cell, gap, _unit);
        }

        KeysArranged?.Invoke();
    }

    private void UpdateVisuals()
    {
        if (_engine is null)
        {
            return;
        }

        bool shift = _engine.IsModifierActive(ModifierKind.Shift);
        bool altGr = _engine.IsModifierActive(ModifierKind.AltGr);
        foreach (KeyCap cap in _caps)
        {
            KeyDefinition key = cap.Key;
            bool led = key.Toggle switch
            {
                ToggleKind.Caps => _capsLock,
                ToggleKind.Num => _numLock,
                ToggleKind.Scroll => _scrollLock,
                _ => false,
            };

            cap.Update(new CapState(
                _engine.IsPressed(key),
                _engine.GetModifierState(key),
                led,
                shift,
                altGr,
                _capsLock,
                _numLock));
        }
    }

    private sealed class Track(KeyCap cap, Point start)
    {
        public KeyCap Cap { get; } = cap;

        /// <summary>Where the finger came down; beside the key when the key was only the nearest one.</summary>
        public Point Start { get; } = start;

        public bool SlidOff { get; set; }
    }
}
