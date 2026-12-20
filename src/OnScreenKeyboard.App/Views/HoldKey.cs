using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// A key outside the keyboard view (Backspace, space and Enter beside the emoji picker) that works
/// like the keys on the keyboard: down while a finger, pen or mouse holds it, up when it is lifted
/// or slides off, so it repeats while held. Every finger is followed on its own. UI Automation sees
/// it as the key it stands for, with the same id (see <see cref="KeyAutomationPeer"/>); the keyboard
/// view, with that key, is hidden while it is on screen.
/// </summary>
internal sealed class HoldKey : Border, IAutomationKey
{
    /// <summary>How far (DIP) a finger may roll off the key before the key lets go.</summary>
    private const double SlideTolerance = 12;

    /// <summary>The pointer number of the mouse and the pen; fingers are numbered from 1.</summary>
    private const int MousePointer = 0;

    private readonly HashSet<int> _pointers = [];

    public HoldKey(string keyId, UIElement content)
    {
        KeyId = keyId;
        Child = content;
        Focusable = false;
        CornerRadius = new CornerRadius(6);
        BorderThickness = new Thickness(1);
        Margin = new Thickness(0, 2, 0, 2);
        SetResourceReference(BorderBrushProperty, Theme.KeyBorder);
        Stylus.SetIsPressAndHoldEnabled(this, false);
        Stylus.SetIsFlicksEnabled(this, false);
        Paint();
    }

    /// <summary>A pointer pressed the key; the number identifies the pointer.</summary>
    public event Action<HoldKey, int>? Pressed;

    /// <summary>A pointer let go of the key.</summary>
    public event Action<HoldKey, int>? Released;

    /// <summary>The id of the key in the keyboard layout ("Backspace", "Space", "Enter").</summary>
    public string KeyId { get; }

    public bool IsDown => _pointers.Count > 0;

    string IAutomationKey.AutomationName => KeyNames.Of(KeyId, null);

    Rect? IAutomationKey.ScreenBounds => null;

    /// <summary>Lets go of every pointer (the panel is about to disappear).</summary>
    public void Cancel()
    {
        ReleaseAllTouchCaptures();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        foreach (int pointer in _pointers.ToArray())
        {
            End(pointer);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new KeyAutomationPeer(this, this);

    protected override void OnTouchDown(TouchEventArgs e)
    {
        base.OnTouchDown(e);
        if (CaptureTouch(e.TouchDevice))
        {
            Begin(TouchPointer(e));
        }

        e.Handled = true;
    }

    protected override void OnTouchMove(TouchEventArgs e)
    {
        base.OnTouchMove(e);
        if (_pointers.Contains(TouchPointer(e)) && !IsNear(e.GetTouchPoint(this).Position))
        {
            // Slid off: the key lets go (through the lost capture), as a real key would.
            ReleaseTouchCapture(e.TouchDevice);
        }

        e.Handled = true;
    }

    protected override void OnTouchUp(TouchEventArgs e)
    {
        base.OnTouchUp(e);
        ReleaseTouchCapture(e.TouchDevice);
        e.Handled = true;
    }

    protected override void OnLostTouchCapture(TouchEventArgs e)
    {
        base.OnLostTouchCapture(e);
        End(TouchPointer(e));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        e.Handled = true;
        if (MouseOrigin.IsFingerCopy(e))
        {
            // The finger is already handled as touch.
            return;
        }

        if (CaptureMouse())
        {
            Begin(MousePointer);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pointers.Contains(MousePointer) && !MouseOrigin.IsFingerCopy(e) && !IsNear(e.GetPosition(this)))
        {
            ReleaseMouseCapture();
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        e.Handled = true;
        if (MouseOrigin.IsFingerCopy(e))
        {
            // The lift of a finger, which the touch has dealt with: a key held with the mouse stays held.
            return;
        }

        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        End(MousePointer);
    }

    private static int TouchPointer(TouchEventArgs e) => e.TouchDevice.Id + 1;

    private bool IsNear(Point p) =>
        p.X >= -SlideTolerance && p.Y >= -SlideTolerance && p.X <= ActualWidth + SlideTolerance && p.Y <= ActualHeight + SlideTolerance;

    private void Begin(int pointer)
    {
        if (_pointers.Add(pointer))
        {
            Paint();
            Pressed?.Invoke(this, pointer);
        }
    }

    private void End(int pointer)
    {
        if (_pointers.Remove(pointer))
        {
            Paint();
            Released?.Invoke(this, pointer);
        }
    }

    private void Paint()
    {
        SetResourceReference(BackgroundProperty, IsDown ? Theme.KeyPressedBg : Theme.KeyAltBg);
        if (Child is TextBlock text)
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, IsDown ? Theme.KeyPressedText : Theme.KeyText);
        }
    }
}
