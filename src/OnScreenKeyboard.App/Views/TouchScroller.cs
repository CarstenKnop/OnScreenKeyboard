using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// Finger scrolling for a page of buttons (the emoji grid and its tabs, the settings page). WPF's
/// own panning cannot be used: the buttons take every finger themselves (see <see cref="TouchButton"/>),
/// so a drag that starts on a button would never reach the scroll viewer. This class takes each
/// finger first instead. A finger that moves more than a few pixels scrolls the page, with some
/// momentum after it is lifted; a finger that is lifted where it went down taps the button under
/// it. Fingers are followed one by one, so a second finger can tap while the first one rests.
/// </summary>
internal sealed class TouchScroller
{
    /// <summary>How far a finger may move (DIP) and still tap.</summary>
    private const double TapSlop = 10;

    /// <summary>The momentum after a flick fades with this time constant (ms).</summary>
    private const double MomentumTimeConstantMs = 325;

    /// <summary>A finger lifted slower than this (DIP per ms) leaves no momentum.</summary>
    private const double MinMomentumSpeed = 0.05;

    private const double MaxMomentumSpeed = 8;

    /// <summary>
    /// A page gliding slower than this (DIP per ms, about 2 DIP a frame) looks still: a finger that lands
    /// then taps as usual instead of only stopping the page.
    /// </summary>
    private const double VisibleGlideSpeed = 0.12;

    private readonly ScrollViewer _scroll;
    private readonly bool _horizontal;

    /// <summary>
    /// The fingers on the page, by the number of the finger and not by the object WPF has for it: WPF may make
    /// a new object for a finger while it is down, and the old one never lifts.
    /// </summary>
    private readonly Dictionary<int, Contact> _contacts = [];
    private readonly DispatcherTimer _momentumTimer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private Contact? _panner;
    private double _offset;
    private double _velocity;
    private double _lastTick;

    private TouchScroller(ScrollViewer scroll, Orientation orientation)
    {
        _scroll = scroll;
        _horizontal = orientation == Orientation.Horizontal;
        scroll.PanningMode = PanningMode.None;

        // Without a background the gaps between the buttons and the margins are not hit-testable:
        // a finger there would reach the window behind the page and never start a scroll.
        scroll.Background ??= Brushes.Transparent;

        scroll.PreviewTouchDown += OnTouchDown;
        scroll.PreviewTouchMove += OnTouchMove;
        scroll.PreviewTouchUp += OnTouchUp;
        scroll.LostTouchCapture += OnLostTouchCapture;

        // The scroll bar and the mouse wheel scroll the page too: a page still gliding stops for them,
        // or the next momentum step would put it back.
        scroll.PreviewMouseDown += (_, _) => StopMomentum();
        scroll.PreviewMouseWheel += (_, _) => StopMomentum();
        scroll.IsVisibleChanged += (_, _) =>
        {
            if (!scroll.IsVisible)
            {
                Cancel();
            }
        };

        _momentumTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        _momentumTimer.Tick += (_, _) => OnMomentumTick();
    }

    private double Now => _clock.Elapsed.TotalMilliseconds;

    /// <summary>How far the page can scroll in the direction this scroller moves it.</summary>
    private double Scrollable => Math.Max(0, _horizontal ? _scroll.ScrollableWidth : _scroll.ScrollableHeight);

    /// <summary>Makes the scroll viewer scroll by finger (up and down, or sideways) and pass taps on to its buttons.</summary>
    public static TouchScroller Attach(ScrollViewer scroll, Orientation orientation = Orientation.Vertical) => new(scroll, orientation);

    /// <summary>Lets go of every finger and stops the momentum.</summary>
    public void Cancel()
    {
        StopMomentum();
        foreach (Contact contact in _contacts.Values)
        {
            contact.Button?.SetTouchPressed(false);
        }

        _contacts.Clear();
        _panner = null;
        _scroll.ReleaseAllTouchCaptures();
    }

    private static T? FindAbove<T>(DependencyObject? node, DependencyObject root)
        where T : class
    {
        for (; node is not null && !ReferenceEquals(node, root); node = Parent(node))
        {
            if (node is T found)
            {
                return found;
            }
        }

        return null;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);

    private static bool IsOver(ITouchClickable button, TouchEventArgs e)
    {
        if (button is not FrameworkElement element)
        {
            return false;
        }

        Point p = e.GetTouchPoint(element).Position;
        return p.X >= 0 && p.Y >= 0 && p.X < element.ActualWidth && p.Y < element.ActualHeight;
    }

    /// <summary>The position of a point along the scrolling direction.</summary>
    private double Along(Point p) => _horizontal ? p.X : p.Y;

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        // A finger that catches a page still visibly moving stops it; that touch is not a tap. The slow
        // end of a glide looks still, so a finger landing then taps as usual.
        bool caught = _momentumTimer.IsEnabled && Math.Abs(_velocity) >= VisibleGlideSpeed;
        StopMomentum();

        // A finger comes down once: one still listed under this number will never lift.
        Forget(e.TouchDevice.Id);

        var source = e.OriginalSource as DependencyObject;
        if (FindAbove<ScrollBar>(source, _scroll) is not null)
        {
            // The scroll bar works as it always does.
            return;
        }

        if (!_scroll.CaptureTouch(e.TouchDevice))
        {
            return;
        }

        ITouchClickable? button = caught ? null : FindAbove<ITouchClickable>(source, _scroll);
        if (button is UIElement { IsEnabled: false } || (button is not null && _contacts.Values.Any(c => !c.Moved && ReferenceEquals(c.Button, button))))
        {
            // A disabled button, or one another finger is already pressing: one button gives one click,
            // as everywhere else on the keyboard.
            button = null;
        }

        var contact = new Contact(e.TouchDevice, e.GetTouchPoint(_scroll).Position, button);
        _contacts[e.TouchDevice.Id] = contact;
        contact.Button?.SetTouchPressed(true);
        e.Handled = true;
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (!_contacts.TryGetValue(e.TouchDevice.Id, out Contact? contact))
        {
            return;
        }

        e.Handled = true;
        Point p = e.GetTouchPoint(_scroll).Position;
        double from = Along(p);
        if (!contact.Moved && (p - contact.Start).Length > TapSlop)
        {
            contact.Moved = true;
            contact.Button?.SetTouchPressed(false);

            // The page follows from where the movement stopped being a tap. While the page is still being drawn, a
            // quick swipe arrives as one single movement; counted from its end, it would scroll nothing.
            double start = Along(contact.Start);
            from = start + Math.Clamp(from - start, -TapSlop, TapSlop);
        }

        if (!contact.Moved)
        {
            return;
        }

        if (_panner is null)
        {
            // This finger moves the page from here on.
            StopMomentum();
            _panner = contact;
            contact.Anchor = from;
            contact.AnchorOffset = _horizontal ? _scroll.HorizontalOffset : _scroll.VerticalOffset;
        }

        if (!ReferenceEquals(_panner, contact))
        {
            return;
        }

        double wanted = contact.AnchorOffset - (Along(p) - contact.Anchor);
        double offset = Math.Clamp(wanted, 0, Scrollable);
        if (offset != wanted)
        {
            // At the end of the page: moving the other way scrolls again at once.
            contact.Anchor = Along(p);
            contact.AnchorOffset = offset;
        }

        ScrollTo(offset);
        contact.AddSample(Now, Along(p));
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        if (!_contacts.Remove(e.TouchDevice.Id, out Contact? contact))
        {
            return;
        }

        e.Handled = true;
        _scroll.ReleaseTouchCapture(e.TouchDevice);
        if (!ReferenceEquals(contact.Device, e.TouchDevice))
        {
            // The object the finger came down as still holds on to the page.
            _scroll.ReleaseTouchCapture(contact.Device);
        }

        contact.Button?.SetTouchPressed(false);

        if (ReferenceEquals(_panner, contact))
        {
            _panner = null;
            StartMomentum(contact.Velocity(Now));
        }
        else if (!contact.Moved && contact.Button is { } button && IsOver(button, e))
        {
            button.TouchClick();
        }
    }

    private void OnLostTouchCapture(object? sender, TouchEventArgs e)
    {
        // Only the object that is listed: one that WPF replaced must not take the finger's new entry with it.
        if (_contacts.TryGetValue(e.TouchDevice.Id, out Contact? contact) && ReferenceEquals(contact.Device, e.TouchDevice))
        {
            _contacts.Remove(e.TouchDevice.Id);
            contact.Button?.SetTouchPressed(false);
            if (ReferenceEquals(_panner, contact))
            {
                _panner = null;
            }
        }
    }

    /// <summary>Lets go of a finger whose lift will not arrive.</summary>
    private void Forget(int finger)
    {
        if (_contacts.Remove(finger, out Contact? contact))
        {
            contact.Button?.SetTouchPressed(false);
            if (ReferenceEquals(_panner, contact))
            {
                _panner = null;
            }

            _scroll.ReleaseTouchCapture(contact.Device);
        }
    }

    private void ScrollTo(double offset)
    {
        _offset = offset;
        if (_horizontal)
        {
            _scroll.ScrollToHorizontalOffset(offset);
        }
        else
        {
            _scroll.ScrollToVerticalOffset(offset);
        }
    }

    private void StartMomentum(double fingerVelocity)
    {
        if (Math.Abs(fingerVelocity) < MinMomentumSpeed || _contacts.Values.Any(c => c.Moved))
        {
            return;
        }

        _velocity = Math.Clamp(fingerVelocity, -MaxMomentumSpeed, MaxMomentumSpeed);
        _lastTick = Now;
        _momentumTimer.Start();
    }

    private void StopMomentum()
    {
        _momentumTimer.Stop();
        _velocity = 0;
    }

    private void OnMomentumTick()
    {
        double now = Now;
        double dt = Math.Max(1, now - _lastTick);
        _lastTick = now;

        double end = Scrollable;
        ScrollTo(Math.Clamp(_offset - (_velocity * dt), 0, end));
        _velocity *= Math.Exp(-dt / MomentumTimeConstantMs);
        if (Math.Abs(_velocity) < 0.02 || _offset <= 0 || _offset >= end)
        {
            StopMomentum();
        }
    }

    /// <summary>One finger on the page.</summary>
    private sealed class Contact(TouchDevice device, Point start, ITouchClickable? button)
    {
        private readonly Queue<(double Time, double Position)> _samples = new();

        /// <summary>The object WPF had for the finger when it came down.</summary>
        public TouchDevice Device { get; } = device;

        public Point Start { get; } = start;

        /// <summary>The button under the finger when it went down, if it may still be tapped.</summary>
        public ITouchClickable? Button { get; } = button;

        /// <summary>True once the finger moved too far for a tap.</summary>
        public bool Moved { get; set; }

        /// <summary>Where the finger was (along the scrolling direction) when the page was at <see cref="AnchorOffset"/>.</summary>
        public double Anchor { get; set; }

        public double AnchorOffset { get; set; }

        public void AddSample(double time, double position)
        {
            _samples.Enqueue((time, position));
            while (_samples.Count > 2 && time - _samples.Peek().Time > 100)
            {
                _samples.Dequeue();
            }
        }

        /// <summary>How fast the finger moved just before it was lifted (DIP per ms, down or right is positive).</summary>
        public double Velocity(double now)
        {
            if (_samples.Count < 2)
            {
                return 0;
            }

            (double firstTime, double first) = _samples.Peek();
            (double lastTime, double last) = _samples.Last();
            if (now - lastTime > 60 || lastTime - firstTime < 5)
            {
                // The finger had stopped before it was lifted.
                return 0;
            }

            return (last - first) / (lastTime - firstTime);
        }
    }
}
