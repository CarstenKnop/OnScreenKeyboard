using System.Windows;
using System.Windows.Input;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// Turns a press-and-drag on an element (finger, pen or mouse) into movement in screen pixels.
/// Used to move and to resize the floating keyboard, because a window that never takes focus
/// cannot rely on the system's own move and size loop.
/// </summary>
internal sealed class PointerDrag
{
    private readonly FrameworkElement _element;
    private readonly Func<object, bool> _canStart;
    private TouchDevice? _touch;
    private bool _mouse;
    private Point _start;

    /// <param name="element">The element the user grabs.</param>
    /// <param name="canStart">Asked with the event's original source; return false to ignore the press.</param>
    public PointerDrag(FrameworkElement element, Func<object, bool>? canStart = null)
    {
        _element = element;
        _canStart = canStart ?? (_ => true);

        element.TouchDown += OnTouchDown;
        element.TouchMove += OnTouchMove;
        element.TouchUp += OnTouchUp;
        element.LostTouchCapture += OnLostTouchCapture;
        element.MouseLeftButtonDown += OnMouseDown;
        element.MouseMove += OnMouseMove;
        element.MouseLeftButtonUp += OnMouseUp;
        element.LostMouseCapture += OnLostMouseCapture;
    }

    public event Action? Started;

    /// <summary>Total movement since the drag started, in physical screen pixels.</summary>
    public event Action<int, int>? Moved;

    public event Action? Ended;

    /// <summary>Ends a drag in progress (it raises <see cref="Ended"/>).</summary>
    public void Cancel()
    {
        if (_touch is { } touch)
        {
            _element.ReleaseTouchCapture(touch);
        }

        if (_mouse)
        {
            _element.ReleaseMouseCapture();
        }
    }

    /// <summary>True while a finger, pen or mouse is dragging.</summary>
    public bool IsActive => _touch is not null || _mouse;

    private bool Active => IsActive;

    private void OnTouchDown(object? sender, TouchEventArgs e)
    {
        if (Active || !_canStart(e.OriginalSource))
        {
            return;
        }

        if (_element.CaptureTouch(e.TouchDevice))
        {
            _touch = e.TouchDevice;
            Begin(_element.PointToScreen(e.GetTouchPoint(_element).Position));
            e.Handled = true;
        }
    }

    private void OnTouchMove(object? sender, TouchEventArgs e)
    {
        if (ReferenceEquals(e.TouchDevice, _touch))
        {
            Move(_element.PointToScreen(e.GetTouchPoint(_element).Position));
            e.Handled = true;
        }
    }

    private void OnTouchUp(object? sender, TouchEventArgs e)
    {
        if (ReferenceEquals(e.TouchDevice, _touch))
        {
            _element.ReleaseTouchCapture(e.TouchDevice);
            e.Handled = true;
        }
    }

    private void OnLostTouchCapture(object? sender, TouchEventArgs e)
    {
        if (ReferenceEquals(e.TouchDevice, _touch))
        {
            _touch = null;
            Ended?.Invoke();
        }
    }

    private void OnMouseDown(object? sender, MouseButtonEventArgs e)
    {
        // Fingers arrive as touch events above; their mouse copies are ignored. A pen only ever
        // arrives as mouse input (with a stylus device of its own), so it is accepted here.
        if (Active || TouchTap.IsFromTouch(e) || !_canStart(e.OriginalSource))
        {
            return;
        }

        if (_element.CaptureMouse())
        {
            _mouse = true;
            Begin(_element.PointToScreen(e.GetPosition(_element)));
            e.Handled = true;
        }
    }

    private void OnMouseMove(object? sender, MouseEventArgs e)
    {
        if (_mouse)
        {
            Move(_element.PointToScreen(e.GetPosition(_element)));
        }
    }

    private void OnMouseUp(object? sender, MouseButtonEventArgs e)
    {
        if (_mouse)
        {
            _element.ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    private void OnLostMouseCapture(object? sender, MouseEventArgs e)
    {
        if (_mouse)
        {
            _mouse = false;
            Ended?.Invoke();
        }
    }

    private void Begin(Point screen)
    {
        _start = screen;
        Started?.Invoke();
    }

    private void Move(Point screen) =>
        Moved?.Invoke((int)Math.Round(screen.X - _start.X), (int)Math.Round(screen.Y - _start.Y));
}
