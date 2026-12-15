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
        if (TouchTap.IsFromTouch(e))
        {
            // The finger was handled as touch: the mouse copy of it must not click a second time.
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (TouchTap.IsFromTouch(e))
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
        if (TouchTap.IsFromTouch(e))
        {
            e.Handled = true;
            return;
        }

        base.OnPreviewMouseLeftButtonDown(e);
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (TouchTap.IsFromTouch(e))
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
/// the finger (touch capture), so the lift is seen even after the finger slid away; handling the
/// touch also keeps WPF from turning it into mouse input.
/// </summary>
internal sealed class TouchTap(ButtonBase button, Action<bool> setPressed, Action click)
{
    private TouchDevice? _touch;

    /// <summary>True while the finger that holds the button is over it (a lift there clicks).</summary>
    private bool _over;

    /// <summary>True for mouse input that WPF made from a finger.</summary>
    public static bool IsFromTouch(MouseEventArgs e) =>
        e.StylusDevice is { } stylus && (stylus.TabletDevice is null || stylus.TabletDevice.Type == TabletDeviceType.Touch);

    public void Down(TouchEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        // A second finger on a button that is already held does not start another click. When the
        // finger that holds it has slid off, though, that one would not click: the new finger takes
        // the button over, so its tap is not lost. (The first finger keeps its capture until it lifts,
        // but no longer counts.)
        if (_touch is not { IsActive: true } || !_over)
        {
            _touch = e.TouchDevice;
            _over = true;
            button.CaptureTouch(e.TouchDevice);
            setPressed(true);
        }

        e.Handled = true;
    }

    public void Move(TouchEventArgs e)
    {
        if (ReferenceEquals(e.TouchDevice, _touch))
        {
            _over = IsOver(e);
            setPressed(_over);
            e.Handled = true;
        }
    }

    public void Up(TouchEventArgs e)
    {
        if (!ReferenceEquals(e.TouchDevice, _touch))
        {
            return;
        }

        bool over = IsOver(e);
        _touch = null;
        setPressed(false);
        button.ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
        if (over && button.IsEnabled)
        {
            click();
        }
    }

    public void Lost(TouchEventArgs e)
    {
        if (ReferenceEquals(e.TouchDevice, _touch))
        {
            _touch = null;
            setPressed(false);
        }
    }

    private bool IsOver(TouchEventArgs e)
    {
        Point p = e.GetTouchPoint(button).Position;
        return p.X >= 0 && p.Y >= 0 && p.X < button.ActualWidth && p.Y < button.ActualHeight;
    }
}
