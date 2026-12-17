using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.Touchpad;
using static OnScreenKeyboard.App.Native.NativeMethods;
using PadButton = OnScreenKeyboard.Touchpad.MouseButton;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The mouse pad: a surface that moves the real mouse pointer like a laptop touchpad (tap to
/// click, tap-and-drag, two-finger scroll, two-finger tap for a right click) and two buttons
/// that can be held down. The gestures are worked out by <see cref="TouchpadGestureEngine"/>.
/// </summary>
/// <remarks>
/// The pad takes its fingers straight from the window's pointer messages (<see cref="HandlePointerMessage"/>), not
/// from WPF's touch events. A touch that reaches WPF also reaches Windows' default handling, which makes mouse input
/// of it: the pointer is thrown to the finger and back for every movement (measured: each of 40 movements of a
/// finger), so it flickers, seems to be in two places and stays on the pad in the end. Windows makes no mouse input
/// of a pointer message that the window answers itself.
/// </remarks>
internal sealed class TouchpadPanel : Grid, IMouseSink
{
    private readonly InputSender _sender;
    private readonly TouchpadSettings _padSettings = new();
    private readonly TouchpadGestureEngine _gestures;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Border _surface;
    private readonly HoldButton _left;
    private readonly HoldButton _right;
    private readonly Func<Int32Rect> _ownBounds;

    /// <summary>Where the pointer was seen off the keyboard while the pad was idle (or where the pad left it there).</summary>
    private POINT? _home;

    /// <summary>
    /// Where the pad itself last put the pointer, also over the keyboard (on its way across to the
    /// taskbar below a docked keyboard, say), and whether that was over the keyboard at the time.
    /// </summary>
    private POINT? _padPoint;
    private bool _padPointOnKeyboard;
    private double _speed = 1.0;

    /// <summary>The fingers that came down on the pad, with what each one is on; null once it no longer counts.</summary>
    private readonly Dictionary<uint, FrameworkElement?> _contacts = [];

    /// <param name="sender">Injects the mouse input.</param>
    /// <param name="ownBounds">The keyboard window's rectangle in screen pixels.</param>
    public TouchpadPanel(InputSender sender, Func<Int32Rect> ownBounds)
    {
        _sender = sender;
        _ownBounds = ownBounds;
        _gestures = new TouchpadGestureEngine(this, _padSettings);
        Focusable = false;

        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(0.24, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition());

        _surface = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3),
            Focusable = false,
            Child = new TextBlock
            {
                Text = "Mouse pad",
                FontSize = 13,
                Opacity = 0.45,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        _surface.SetResourceReference(Border.BackgroundProperty, Theme.PanelBg);
        _surface.SetResourceReference(Border.BorderBrushProperty, Theme.KeyBorder);
        ((TextBlock)_surface.Child).SetResourceReference(TextBlock.ForegroundProperty, Theme.KeyText);
        SetColumnSpan(_surface, 2);
        Children.Add(_surface);

        _left = new HoldButton("Left", down => PressButton(PadButton.Left, down));
        _right = new HoldButton("Right", down => PressButton(PadButton.Right, down));
        SetRow(_left, 1);
        SetRow(_right, 1);
        SetColumn(_right, 1);
        Children.Add(_left);
        Children.Add(_right);

        // Lets time-based gestures (a touch that stays still stops being a tap) happen without movement.
        _timer = new DispatcherTimer(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(15) };
        _timer.Tick += (_, _) => OnTimer();

        IsVisibleChanged += (_, _) =>
        {
            if (!IsVisible)
            {
                Cancel();
            }
        };
    }

    /// <summary>The user did something with the mouse pad that may have moved the text caret (a click).</summary>
    public event Action? Clicked;

    public FrameworkElement Surface => _surface;

    public FrameworkElement LeftButton => _left;

    public FrameworkElement RightButton => _right;

    /// <summary>Pointer speed multiplier from the settings (1 = finger and pointer travel about the same).</summary>
    public double Speed
    {
        get => _speed;
        set
        {
            _speed = value;
            UpdateSpeed();
        }
    }

    /// <summary>True while a finger is on the surface or on one of the buttons.</summary>
    public bool IsInUse => _gestures.ContactCount > 0 || _left.IsDown || _right.IsDown;

    /// <summary>
    /// Remembers where the pointer is while the pad is idle. A touch on the keyboard can drag the
    /// hidden system pointer onto the keyboard; the next pad movement then starts from here again.
    /// </summary>
    public void NotePointer()
    {
        if (!IsInUse && GetCursorPos(out POINT p) && !IsOverKeyboard(p))
        {
            // The pointer is somewhere else now (the mouse, or a finger outside the keyboard): the pad
            // carries on from there.
            _home = p;
            if (_padPoint is not { } pad || pad.X != p.X || pad.Y != p.Y)
            {
                _padPoint = null;
            }
        }
    }

    /// <summary>Lets go of everything: fingers, buttons, a drag in progress.</summary>
    public void Cancel()
    {
        _timer.Stop();
        _gestures.Cancel();
        _left.Release();
        _right.Release();

        // Fingers still down stay the pad's until they lift, but do nothing any more.
        foreach (uint id in _contacts.Keys.ToList())
        {
            _contacts[id] = null;
        }
    }

    /// <summary>
    /// Takes the messages of fingers that came down on the pad. Returns true when the message was the pad's: the
    /// window then answers it, and neither WPF nor Windows' default handling sees it.
    /// </summary>
    public bool HandlePointerMessage(int message, nint wParam, nint lParam)
    {
        if (message is not (WM_POINTERDOWN or WM_POINTERUPDATE or WM_POINTERUP or WM_POINTERCAPTURECHANGED))
        {
            return false;
        }

        uint id = (uint)((long)wParam & 0xFFFF);
        if (message == WM_POINTERDOWN)
        {
            return PointerDown(id, lParam);
        }

        if (!_contacts.TryGetValue(id, out FrameworkElement? target))
        {
            return false;
        }

        if (message != WM_POINTERUPDATE)
        {
            _contacts.Remove(id);
        }

        if (target is HoldButton button)
        {
            if (message != WM_POINTERUPDATE)
            {
                button.Release();
            }
        }
        else if (target is not null && message == WM_POINTERCAPTURECHANGED)
        {
            // Taken away (the window went, or Windows took the finger): no tap, no click.
            _gestures.Cancel();
            foreach (uint other in _contacts.Where(contact => ReferenceEquals(contact.Value, _surface)).Select(contact => contact.Key).ToList())
            {
                _contacts[other] = null;
            }
        }
        else if (target is not null && PresentationSource.FromVisual(_surface) is not null)
        {
            Point p = _surface.PointFromScreen(PointOf(lParam));
            if (message == WM_POINTERUPDATE)
            {
                _gestures.ContactMove((int)id, p.X, p.Y, Now);
            }
            else
            {
                _gestures.ContactUp((int)id, p.X, p.Y, Now);
            }
        }

        return true;
    }

    private bool PointerDown(uint id, nint lParam)
    {
        if (!IsVisible || PresentationSource.FromVisual(this) is null || !GetPointerType(id, out int type) || type != PT_TOUCH)
        {
            return false;
        }

        Point screen = PointOf(lParam);
        if (TargetAt(screen) is not { } target)
        {
            return false;
        }

        _contacts[id] = target;
        ShowPointer();
        if (target is HoldButton button)
        {
            if (!button.Press())
            {
                // A second finger on a button that is already held does nothing.
                _contacts[id] = null;
            }

            return true;
        }

        UpdateSpeed();
        Point p = _surface.PointFromScreen(screen);
        _gestures.ContactDown((int)id, p.X, p.Y, Now);
        _timer.Start();
        return true;
    }

    /// <summary>The part of the pad at a place on the screen; the narrow gaps between its parts belong to the nearest one.</summary>
    private FrameworkElement? TargetAt(Point screen)
    {
        Point p = PointFromScreen(screen);
        if (p.X < 0 || p.Y < 0 || p.X >= ActualWidth || p.Y >= ActualHeight)
        {
            return null;
        }

        return p.Y < RowDefinitions[0].ActualHeight ? _surface
            : p.X < ColumnDefinitions[0].ActualWidth ? _left
            : _right;
    }

    private static Point PointOf(nint lParam) => new((short)((long)lParam & 0xFFFF), (short)(((long)lParam >> 16) & 0xFFFF));

    /// <summary>
    /// Windows hides the pointer while the screen is touched, until the mouse moves. The smallest movement there is
    /// and back shows it as soon as a finger is on the pad, so the user sees where it is before moving it.
    /// </summary>
    private void ShowPointer()
    {
        BringPointerHome();
        if (GetCursorPos(out POINT at))
        {
            _sender.MouseMove(1, 0);
            _sender.MouseMove(-1, 0);
            SetCursorPos(at.X, at.Y);
        }
    }

    void IMouseSink.Move(int dx, int dy)
    {
        BringPointerHome();
        _sender.MouseMove(dx, dy);
        if (GetCursorPos(out POINT p))
        {
            _padPoint = p;
            _padPointOnKeyboard = IsOverKeyboard(p);
            if (!_padPointOnKeyboard)
            {
                _home = p;
            }
        }
    }

    void IMouseSink.ButtonDown(PadButton button) => SendButton(button, down: true);

    void IMouseSink.ButtonUp(PadButton button) => SendButton(button, down: false);

    void IMouseSink.Wheel(int delta, bool horizontal)
    {
        BringPointerHome();
        _sender.MouseWheel(delta, horizontal);
    }

    private long Now => _clock.ElapsedMilliseconds;

    private void UpdateSpeed()
    {
        // The gesture engine works in device-independent pixels; the pointer moves in screen pixels.
        _padSettings.Speed = _speed * VisualTreeHelper.GetDpi(this).DpiScaleX;
    }

    private void OnTimer()
    {
        _gestures.Tick(Now);
        if (_gestures.ContactCount == 0 && _gestures.NextTickTimeMs is null)
        {
            _timer.Stop();
        }
    }

    private void PressButton(PadButton button, bool down)
    {
        SendButton(button, down);
    }

    private void SendButton(PadButton button, bool down)
    {
        if (down)
        {
            BringPointerHome();
        }

        uint flag = (button, down) switch
        {
            (PadButton.Left, true) => MOUSEEVENTF_LEFTDOWN,
            (PadButton.Left, false) => MOUSEEVENTF_LEFTUP,
            (PadButton.Right, true) => MOUSEEVENTF_RIGHTDOWN,
            (PadButton.Right, false) => MOUSEEVENTF_RIGHTUP,
            (_, true) => MOUSEEVENTF_MIDDLEDOWN,
            _ => MOUSEEVENTF_MIDDLEUP,
        };
        _sender.MouseButton(flag);
        if (!down)
        {
            Clicked?.Invoke();
        }
    }

    /// <summary>
    /// If touching the pad pulled the system pointer onto the keyboard, puts it back where the
    /// pad last left it, so the pointer never jumps under the finger. A click only lands on the
    /// keyboard itself when the pad took the pointer there.
    /// </summary>
    private void BringPointerHome()
    {
        if (!GetCursorPos(out POINT p) || !IsOverKeyboard(p))
        {
            return;
        }

        // Where the pad left it, it carries on, over the keyboard too: so it can cross the keyboard.
        // Not when the keyboard has since moved or grown over a place the pad left off the keyboard.
        if (_padPoint is { } pad && (_padPointOnKeyboard || !IsOverKeyboard(pad)))
        {
            if (pad.X != p.X || pad.Y != p.Y)
            {
                SetCursorPos(pad.X, pad.Y);
            }

            return;
        }

        _padPoint = null;

        // The keyboard may have moved or grown over the place the pointer was left at since then.
        if (_home is { } home && IsOverKeyboard(home))
        {
            _home = null;
        }

        POINT target = _home ?? DefaultHome();
        if (!IsOverKeyboard(target))
        {
            SetCursorPos(target.X, target.Y);
        }
    }

    /// <summary>
    /// Where the pointer goes when the pad has not moved it yet: in the middle of the free part of
    /// the keyboard's monitor, above the keyboard if there is room there, else below or beside it.
    /// </summary>
    private POINT DefaultHome()
    {
        Int32Rect own = _ownBounds();
        Int32Rect work = WindowInterop.GetScreen(0, own).Work;
        int ownRight = own.X + own.Width;
        int ownBottom = own.Y + own.Height;
        int workRight = work.X + work.Width;
        int workBottom = work.Y + work.Height;

        int centreX = Math.Clamp(own.X + (own.Width / 2), work.X, Math.Max(work.X, workRight - 1));
        int above = own.Y - work.Y;
        int below = workBottom - ownBottom;
        if (above > 0 && above >= below)
        {
            return new POINT { X = centreX, Y = work.Y + (above / 2) };
        }

        if (below > 0)
        {
            return new POINT { X = centreX, Y = ownBottom + (below / 2) };
        }

        // The keyboard is as tall as the screen: beside it.
        int left = own.X - work.X;
        int right = workRight - ownRight;
        int centreY = Math.Clamp(own.Y + (own.Height / 2), work.Y, Math.Max(work.Y, workBottom - 1));
        return left >= right
            ? new POINT { X = work.X + (left / 2), Y = centreY }
            : new POINT { X = ownRight + (right / 2), Y = centreY };
    }

    private bool IsOverKeyboard(POINT p)
    {
        Int32Rect own = _ownBounds();
        return p.X >= own.X && p.X < own.X + own.Width && p.Y >= own.Y && p.Y < own.Y + own.Height;
    }

    /// <summary>
    /// A mouse button that is down exactly as long as a finger holds it. It reacts to touch only:
    /// someone who clicks it with a real mouse already has the real buttons.
    /// </summary>
    private sealed class HoldButton : Border
    {
        private readonly Action<bool> _changed;
        public HoldButton(string text, Action<bool> changed)
        {
            _changed = changed;
            Focusable = false;
            CornerRadius = new CornerRadius(8);
            BorderThickness = new Thickness(1);
            Margin = new Thickness(3);
            Child = new TextBlock
            {
                Text = text,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                IsHitTestVisible = false,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            SetResourceReference(BorderBrushProperty, Theme.KeyBorder);
            Paint();
        }

        public bool IsDown { get; private set; }

        /// <summary>A finger came down on the button; false when another one already holds it.</summary>
        public bool Press()
        {
            if (IsDown)
            {
                return false;
            }

            IsDown = true;
            Changed(true);
            return true;
        }

        /// <summary>The finger that held the button is gone.</summary>
        public void Release()
        {
            if (IsDown)
            {
                IsDown = false;
                Changed(false);
            }
        }

        private void Changed(bool down)
        {
            Paint();
            _changed(down);
        }

        private void Paint()
        {
            SetResourceReference(BackgroundProperty, IsDown ? Theme.KeyPressedBg : Theme.KeyAltBg);
            ((TextBlock)Child).SetResourceReference(TextBlock.ForegroundProperty, IsDown ? Theme.KeyPressedText : Theme.KeyText);
        }
    }
}
