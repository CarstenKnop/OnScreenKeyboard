using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace OnScreenKeyboard.App.Views;

/// <summary>A button that a <see cref="TouchScroller"/> can press and click on behalf of a finger.</summary>
internal interface ITouchClickable
{
    /// <summary>Shows or removes the pressed look.</summary>
    void SetTouchPressed(bool pressed);

    /// <summary>Acts exactly as a click would.</summary>
    void TouchClick();
}

/// <summary>
/// A button that reacts to every finger. WPF turns only the first finger on the screen into mouse
/// input, and ordinary buttons act on mouse input, so a tap made while another finger rests on the
/// keyboard would be lost. This button takes each finger itself instead.
/// </summary>
internal sealed class TouchButton : Button, ITouchClickable
{
    private readonly TouchTap _tap;

    public TouchButton() => _tap = new TouchTap(this, pressed => IsPressed = pressed, OnClick);

    void ITouchClickable.SetTouchPressed(bool pressed) => IsPressed = pressed;

    void ITouchClickable.TouchClick()
    {
        if (IsEnabled)
        {
            OnClick();
        }
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        _tap.Down(e);
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        _tap.Move(e);
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        _tap.Up(e);
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        _tap.Lost(e);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (MouseOrigin.IsFingerCopy(e))
        {
            // The finger was handled as touch: the mouse copy of it must not click a second time.
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (MouseOrigin.IsFingerCopy(e))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonUp(e);
    }
}

/// <summary>The toggle-button form of <see cref="TouchButton"/>.</summary>
internal sealed class TouchToggleButton : ToggleButton, ITouchClickable
{
    private readonly TouchTap _tap;

    public TouchToggleButton() => _tap = new TouchTap(this, pressed => IsPressed = pressed, OnClick);

    void ITouchClickable.SetTouchPressed(bool pressed) => IsPressed = pressed;

    void ITouchClickable.TouchClick()
    {
        if (IsEnabled)
        {
            OnClick();
        }
    }

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        _tap.Down(e);
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        _tap.Move(e);
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        _tap.Up(e);
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        _tap.Lost(e);
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (MouseOrigin.IsFingerCopy(e))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (MouseOrigin.IsFingerCopy(e))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonUp(e);
    }
}

/// <summary>
/// The touch behaviour of <see cref="TouchButton"/> and <see cref="TouchToggleButton"/>: pressed
/// while a finger is on the button, clicked when that finger is lifted over it. The button keeps
/// the finger (touch capture), so the lift is seen even after the finger slid away. Windows makes
/// mouse input of the first finger as well; the buttons ignore that copy (see <see cref="MouseOrigin"/>).
/// </summary>
internal sealed class TouchTap(ButtonBase button, Action<bool> setPressed, Action click)
{
    private TouchDevice? _touch;

    /// <summary>True while the finger that holds the button is over it (a lift there clicks).</summary>
    private bool _over;

    public void Down(TouchEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        // A finger comes down once. One with the number of the finger that holds the button means that the
        // holder is gone and its lift will never arrive: WPF makes new objects for all fingers when a touch
        // device it has not seen yet sends its first input, and the old ones stay as they were.
        TouchDevice finger = e.TouchDevice;
        bool holderGone = _touch is { } holder && !ReferenceEquals(holder, finger) && holder.Id == finger.Id;

        // A second finger on a button that is already held does not start another click. When the
        // finger that holds it has slid off, though, that one would not click: the new finger takes
        // the button over, so its tap is not lost. (The first finger keeps its capture until it lifts,
        // but no longer counts.)
        if (_touch is not { IsActive: true } || !_over || holderGone)
        {
            if (holderGone && _touch is { } gone)
            {
                button.ReleaseTouchCapture(gone);
            }

            _touch = finger;
            _over = true;
            button.CaptureTouch(finger);
            setPressed(true);
        }

        e.Handled = true;
    }

    public void Move(TouchEventArgs e)
    {
        if (IsHolder(e.TouchDevice))
        {
            _over = IsOver(e);
            setPressed(_over);
            e.Handled = true;
        }
    }

    public void Up(TouchEventArgs e)
    {
        if (!IsHolder(e.TouchDevice) || _touch is not { } holder)
        {
            return;
        }

        bool over = IsOver(e);
        _touch = null;
        setPressed(false);
        button.ReleaseTouchCapture(e.TouchDevice);
        if (!ReferenceEquals(holder, e.TouchDevice))
        {
            button.ReleaseTouchCapture(holder);
        }

        e.Handled = true;
        if (over && button.IsEnabled)
        {
            click();
        }
    }

    public void Lost(TouchEventArgs e)
    {
        if (IsHolder(e.TouchDevice))
        {
            _touch = null;
            setPressed(false);
        }
    }

    /// <summary>
    /// True for the finger that holds the button. Fingers are told apart by their number, not by the object WPF
    /// has for them: WPF may replace the objects while a finger is down.
    /// </summary>
    private bool IsHolder(TouchDevice finger) => _touch is { } holder && holder.Id == finger.Id;

    private bool IsOver(TouchEventArgs e)
    {
        Point p = e.GetTouchPoint(button).Position;
        return p.X >= 0 && p.Y >= 0 && p.X < button.ActualWidth && p.Y < button.ActualHeight;
    }
}
