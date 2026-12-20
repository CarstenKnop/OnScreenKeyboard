using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using OnScreenKeyboard.App.Native;
using OnScreenKeyboard.App.Services;
using OnScreenKeyboard.Touchpad;
using static OnScreenKeyboard.App.Native.NativeMethods;
using PadButton = OnScreenKeyboard.Touchpad.MouseButton;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The mouse pad: a surface that moves the real mouse pointer like a laptop touchpad (tap to
/// click, tap-and-drag, two-finger scroll, two-finger tap for a right click) and two buttons
/// that can be held down.
/// </summary>
/// <remarks>
/// <para>
/// Who works the pointer is the user's choice (<see cref="ByWindows"/>). By default it is Windows itself: the pad
/// reports its fingers to a touchpad that exists for Windows only (<see cref="VirtualTouchpadDevice"/>), exactly
/// as Windows' own on-screen touchpad does, and Windows' touchpad engine moves the pointer, clicks and scrolls
/// with the user's touchpad settings. The pad then sends no mouse input of its own, so nothing competes for the
/// pointer. Where Windows cannot do that, or with the setting off, the pad's own
/// <see cref="TouchpadGestureEngine"/> works out the gestures and the pad places the pointer itself.
/// </para>
/// <para>
/// The pad takes its fingers straight from the window's pointer messages (<see cref="HandlePointerMessage"/>), not
/// from WPF's touch events. A touch that reaches WPF also reaches Windows' default handling, which makes mouse input
/// of it: the pointer is thrown to the finger and back for every movement (measured: each of 40 movements of a
/// finger), so it flickers, seems to be in two places and stays on the pad in the end. Windows makes no mouse input
/// of a pointer message that the window answers itself.
/// </para>
/// <para>
/// With its own engine the pad places the pointer at an exact pixel (<see cref="InputSender.MouseMoveTo"/>). Movement sent as
/// mouse counts goes through the user's mouse speed and "enhance pointer precision", which speeds a quick stroke
/// up a second time on top of the pad's own curve: measured with a real finger, a fingertip rolling off the glass
/// threw the pointer 650 pixels.
/// </para>
/// <para>
/// Its own engine measures finger travel in real distance (1/96 inch, see <see cref="PadGeometry"/>), from the size the
/// monitor reports: on a small dense screen a device-independent pixel is far smaller than that, and a tap that
/// wobbled 1.2 mm counted as a movement.
/// </para>
/// </remarks>
internal sealed class TouchpadPanel : Grid, IMouseSink
{
    private readonly InputSender _sender;
    private readonly PadTrace _trace;
    private readonly TouchpadSettings _padSettings = new()
    {
        // In units of 1/96 inch: a tap may wobble 2.6 mm, and up to 4.2 mm while none of it has shown yet.
        TapMaxTravel = 10,
        TapForgivenTravel = 16,
    };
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

    /// <summary>
    /// How far the pointer travels for a slow finger at speed 1: one and a half times the finger's own travel. The
    /// pad is a small part of the screen; with the curve of <see cref="PointerAcceleration"/> on top (up to 4), one
    /// quick stroke across a 50 mm pad crosses a 13 inch screen.
    /// </summary>
    private const double BaseGain = 1.5;

    /// <summary>Engine units (1/96 inch of finger travel) in one screen pixel.</summary>
    private double _unitsPerPixel = 1.0;

    /// <summary>The fingers that came down on the pad, with what each one is on; null once it no longer counts.</summary>
    private readonly Dictionary<uint, FrameworkElement?> _contacts = [];

    /// <summary>Without news from the screen, a frame goes to Windows this often while something is down, as a touchpad reports a resting finger.</summary>
    private const int KeepAliveMs = 30;

    /// <summary>
    /// A finger that is taken away from the pad (the keyboard hid under it, Windows took it for a gesture of its
    /// own) is reported as lifted only when it has been down this long: lifted sooner, Windows would count it as
    /// a tap, and click.
    /// </summary>
    private const int CancelHoldMs = 500;

    /// <summary>
    /// How long Windows' engine may still be at work after the last frame: it lets go of the button of a tap 0.2 s
    /// after the finger lifted, and scrolling runs on. The touchpad is not taken away from it before that.
    /// </summary>
    private const int SettleMs = 1000;

    /// <summary>The click Windows makes of a tap is over this long after the finger lifted.</summary>
    private const int ClickMs = 400;

    /// <summary>
    /// A frame that comes from no measurement (a resting finger reported again, a finger taken away) is timed this
    /// far back, in units of 100 microseconds: then it never seems to come after a frame the screen measured a
    /// moment ago and that is still on its way to the keyboard.
    /// </summary>
    private const long UnmeasuredLag = 150;

    /// <summary>A finger that went this far (1/96 inch: about 12 mm) from where it landed, this long ago, must have moved the pointer.</summary>
    private const double ProofTravelUnits = 45;
    private const int ProofMs = 400;

    /// <summary>
    /// The frame of the screen that the pointer message in hand belongs to: its pointers, its number and when the
    /// screen measured it (as a touchpad's scan time). Outside such a message there is none.
    /// </summary>
    private readonly POINTER_INFO[] _frameInfo = new POINTER_INFO[32];
    private int _frameCount;
    private uint? _frameId;
    private long? _frameTime;

    /// <summary>The fingers Windows' touchpad engine has been told of.</summary>
    private readonly Dictionary<uint, PadFinger> _fingers = [];
    private VirtualTouchpadFrames _frames = new();
    private VirtualTouchpadDevice? _device;
    private (int Width, int Height, int PhysicalWidth, int PhysicalHeight, nint Monitor) _deviceKey;
    private VirtualTouchpadArea _area;

    /// <summary>Windows' engine works the gesture in progress; settled when its first finger lands, for all of it.</summary>
    private bool _windowsGesture;

    /// <summary>This Windows cannot do it, or did not react: the pad's own engine for the rest of the run.</summary>
    private bool _windowsUnusable;
    private int _sendFailures;

    /// <summary>The frame of the screen the last frame for Windows came from, null when from none.</summary>
    private uint? _sentFrameId;
    private long _lastSendMs = long.MinValue / 2;
    private long _lastUseMs = long.MinValue / 2;

    /// <summary>Watching whether the pointer reacts to a stroke: where it was when the finger landed, and how often it did not.</summary>
    private bool _proving;
    private POINT _proofCursor;
    private long _proofSince;
    private int _strokesWithoutEffect;

    /// <summary>A mouse button was down when the pad last looked (see <see cref="TrackButtons"/>).</summary>
    private bool _buttonSeenDown;
    private bool _byWindows = true;

    /// <summary>Windows is being got ready for the touchpad on another thread (see <see cref="PrepareDevice"/>).</summary>
    private bool _preparing;

    /// <summary>Windows has been got ready since the pad came into sight.</summary>
    private bool _prepared;
    private string _reportedEngine = "";

    /// <summary>The window told to keep the pointer showing under a finger (see <see cref="KeepPointer"/>), or 0.</summary>
    private nint _pointerKeptOn;

    /// <param name="sender">Injects the mouse input.</param>
    /// <param name="ownBounds">The keyboard window's rectangle in screen pixels.</param>
    /// <param name="trace">Keeps the last moments of what the pad saw and did, for a report.</param>
    public TouchpadPanel(InputSender sender, Func<Int32Rect> ownBounds, PadTrace trace)
    {
        _sender = sender;
        _ownBounds = ownBounds;
        _trace = trace;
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
            if (IsVisible)
            {
                PrepareDevice();
                KeepPointer(true);
            }
            else
            {
                _prepared = false;
                Cancel();
                KeepPointer(false);
            }
        };
    }

    /// <summary>
    /// While the pad is in sight, a finger on the keyboard window does not hide the mouse pointer, as on Windows' own
    /// on-screen touchpad. Without it every frame of a finger resting on the pad hid the pointer (it showed again only
    /// when the pad moved it), and a moving finger made it flicker.
    /// </summary>
    private void KeepPointer(bool keep)
    {
        nint window = keep && PresentationSource.FromVisual(this) is HwndSource source ? source.Handle : 0;
        if (_pointerKeptOn != 0 && _pointerKeptOn != window)
        {
            WindowInterop.KeepPointerOnTouch(_pointerKeptOn, false);
            _pointerKeptOn = 0;
        }

        if (window != 0 && _pointerKeptOn == 0)
        {
            WindowInterop.KeepPointerOnTouch(window, true);
            _pointerKeptOn = window;
        }
    }

    /// <summary>The user did something with the mouse pad that may have moved the text caret (a click).</summary>
    public event Action? Clicked;

    /// <summary><see cref="Engine"/> changed.</summary>
    public event Action? EngineChanged;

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

    /// <summary>
    /// Let Windows' own touchpad engine work the pointer, as it does for its own on-screen touchpad (the setting).
    /// Takes effect with the next finger that lands on an idle pad.
    /// </summary>
    public bool ByWindows
    {
        get => _byWindows;
        set
        {
            if (_byWindows != value)
            {
                _byWindows = value;
                if (value)
                {
                    PrepareDevice();
                }

                ReportEngine();
            }
        }
    }

    /// <summary>
    /// Who works the pointer for the next gesture: "windows" (its touchpad engine, and the touchpad is there),
    /// "windows-preparing" (Windows is being got ready; until then the pad does it), or "own".
    /// </summary>
    public string Engine => !ByWindows || _windowsUnusable ? "own" : _device is not null ? "windows" : "windows-preparing";

    /// <summary>True while a finger is on the surface or on one of the buttons.</summary>
    public bool IsInUse => _gestures.ContactCount > 0 || _left.IsDown || _right.IsDown || _fingers.Count > 0;

    /// <summary>True while the pad is in use and for <paramref name="milliseconds"/> after its last finger.</summary>
    public bool UsedWithin(int milliseconds) => IsInUse || Now - _lastUseMs < milliseconds;

    /// <summary>The user went on to something else: from now on the pad counts as used only while a finger is on it.</summary>
    public void Leave() => _lastUseMs = long.MinValue / 2;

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

    /// <summary>The pad as it lies on the screen and what Windows was told of it, for the report.</summary>
    public string Describe()
    {
        if (PresentationSource.FromVisual(this) is null)
        {
            return "the pad is not on screen";
        }

        Point topLeft = _surface.PointToScreen(new Point(0, 0));
        Point bottomRight = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight));
        UpdateSpeed();
        return FormattableString.Invariant(
            $"pad surface at {topLeft.X:0},{topLeft.Y:0}, {bottomRight.X - topLeft.X:0} x {bottomRight.Y - topLeft.Y:0} px; scale {VisualTreeHelper.GetDpi(this).DpiScaleX:0.##}; {1 / _unitsPerPixel:0.#} px per 1/96 inch of glass; speed {_speed:0.##}; engine {Engine}")
            + (_device is null
                ? "; no touchpad registered"
                : FormattableString.Invariant(
                    $"; touchpad {_deviceKey.Width} x {_deviceKey.Height} counts = {_deviceKey.PhysicalWidth / 100.0:0.00} x {_deviceKey.PhysicalHeight / 100.0:0.00} inch, scan time {(_device.HasScanTime ? "yes" : "no")}"));
    }

    /// <summary>Lets go of everything: fingers, buttons, a drag in progress.</summary>
    public void Cancel()
    {
        if (IsInUse)
        {
            _trace.Add(PadEvent.Cancel);
        }

        _gestures.Cancel();
        _left.Release();
        _right.Release();

        // Fingers still down stay the pad's until they lift, but do nothing any more.
        bool owed = false;
        foreach (uint id in _contacts.Keys.ToList())
        {
            owed |= CancelFinger(id);
            _contacts[id] = null;
        }

        if (owed)
        {
            SendFrame();
        }

        if (WindowsBusy)
        {
            // Windows hears of the other fingers a little later (see CancelHoldMs), and may be at work on a click.
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            ReleaseDeviceIfIdle();
        }
    }

    /// <summary>
    /// The pad goes away for good (the keyboard closes): lets go of everything and takes the touchpad away from
    /// Windows.
    /// </summary>
    public void Close()
    {
        Cancel();
        _timer.Stop();
        if (_device is null)
        {
            return;
        }

        // Windows may be in the middle of the click of a tap. It lets go of the button by itself, but only while
        // the touchpad is there.
        long wait = ClickMs - (Now - _lastSendMs);
        if (wait > 0)
        {
            Thread.Sleep((int)wait);
        }

        // A finger that is still on the pad goes with the touchpad: reported as lifted, it could count as a tap.
        DisposeDevice();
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
        try
        {
            bool taken = message == WM_POINTERDOWN ? PointerDown(id, lParam) : PointerChanged(id, message, lParam);
            if (taken)
            {
                _trace.NoteCursor();
            }

            return taken;
        }
        finally
        {
            // What the pad does from here on comes from no message.
            _frameCount = 0;
            _frameId = null;
            _frameTime = null;
        }
    }

    private bool PointerChanged(uint id, int message, nint lParam)
    {
        if (!_contacts.TryGetValue(id, out FrameworkElement? target))
        {
            return false;
        }

        if (message != WM_POINTERUPDATE)
        {
            _contacts.Remove(id);
        }

        // A capture change comes with the window that takes the finger, not with a place.
        Point where = message == WM_POINTERCAPTURECHANGED ? default : PointOf(lParam);
        _trace.Add(
            message switch
            {
                WM_POINTERUPDATE => PadEvent.FingerMove,
                WM_POINTERUP => PadEvent.FingerUp,
                _ => PadEvent.FingerTaken,
            },
            (int)id,
            (int)where.X,
            (int)where.Y,
            target is null ? 1 : 0);

        if (target is null)
        {
            // The pad's finger, but it no longer counts.
            return true;
        }

        _lastUseMs = Now;
        if (_windowsGesture && (message != WM_POINTERUPDATE || target is not HoldButton))
        {
            ReadFrame(id);
        }

        if (target is HoldButton button)
        {
            if (message != WM_POINTERUPDATE)
            {
                button.Release();
            }
        }
        else if (_windowsGesture)
        {
            WindowsPointer(id, message, lParam);
        }
        else if (message == WM_POINTERCAPTURECHANGED)
        {
            // Taken away (the window went, or Windows took the finger): no tap, no click.
            _gestures.Cancel();
            foreach (uint other in _contacts.Where(contact => ReferenceEquals(contact.Value, _surface)).Select(contact => contact.Key).ToList())
            {
                _contacts[other] = null;
            }
        }
        else
        {
            Point p = PadPoint(PointOf(lParam));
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
        if (!IsVisible || PresentationSource.FromVisual(this) is null)
        {
            return false;
        }

        Point screen = PointOf(lParam);
        if (TargetAt(screen) is not { } target)
        {
            return false;
        }

        if (!GetPointerType(id, out int type) || type != PT_TOUCH)
        {
            // A pen, or something Windows cannot name: WPF's.
            _trace.Add(PadEvent.NotTaken, (int)id, (int)screen.X, (int)screen.Y, type);
            return false;
        }

        UpdateSpeed();
        bool idle = !IsInUse;
        if (idle)
        {
            // A new gesture: who works the pointer is settled for all of it.
            _windowsGesture = ByWindows && !_windowsUnusable && EnsureDevice();
        }

        _contacts[id] = target;
        _lastUseMs = Now;
        _trace.NoteCursor();
        _trace.Add(
            PadEvent.FingerDown,
            (int)id,
            (int)screen.X,
            (int)screen.Y,
            (ReferenceEquals(target, _surface) ? 0 : ReferenceEquals(target, _left) ? 1 : 2) | (_windowsGesture ? PadTrace.ForWindows : 0));
        if (_windowsGesture)
        {
            ReadFrame(id);
        }

        // While Windows moves the pointer for another finger, it is where it belongs.
        ShowPointer(home: idle || !_windowsGesture);
        if (target is HoldButton button)
        {
            if (!button.Press())
            {
                // A second finger on a button that is already held does nothing.
                _contacts[id] = null;
            }

            return true;
        }

        if (_windowsGesture)
        {
            if (!WindowsFingerDown(id, screen))
            {
                _contacts[id] = null;
            }

            return true;
        }

        Point p = PadPoint(screen);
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

    /// <summary>A screen position in the engine's units of real finger travel.</summary>
    private Point PadPoint(Point screen) => new(screen.X * _unitsPerPixel, screen.Y * _unitsPerPixel);

    private static Point PointOf(nint lParam) => new((short)((long)lParam & 0xFFFF), (short)(((long)lParam >> 16) & 0xFFFF));

    /// <summary>
    /// Windows hides the pointer when a finger touches the screen, until the mouse moves. The smallest movement
    /// there is and back shows it as soon as a finger is on the pad, so the user sees where it is before moving it.
    /// </summary>
    /// <param name="home">First take the pointer back from the keyboard, if a touch on a key threw it there.</param>
    private void ShowPointer(bool home)
    {
        if (home)
        {
            BringPointerHome();
        }

        if (GetCursorPos(out POINT at))
        {
            _sender.MouseMove(1, 0);
            _sender.MouseMove(-1, 0);
            SetCursorPos(at.X, at.Y);
        }
    }

    void IMouseSink.Move(int dx, int dy)
    {
        _trace.Add(PadEvent.OwnMove, dx, dy);
        BringPointerHome();
        if (GetCursorPos(out POINT from))
        {
            // To an exact pixel: Windows would speed counts up by its own mouse settings.
            _sender.MouseMoveTo(from.X + dx, from.Y + dy);
        }
        else
        {
            _sender.MouseMove(dx, dy);
        }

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
        _trace.Add(PadEvent.OwnWheel, delta, horizontal ? 1 : 0);
        BringPointerHome();
        _sender.MouseWheel(delta, horizontal);
    }

    private long Now => _clock.ElapsedMilliseconds;

    private void UpdateSpeed()
    {
        // The gesture engine works in real finger travel; the pointer moves in screen pixels.
        double effectiveDpi = VisualTreeHelper.GetDpi(this).PixelsPerInchX;
        double physicalDpi = 0;
        if (PresentationSource.FromVisual(this) is HwndSource source
            && MonitorFromWindow(source.Handle, MONITOR_DEFAULTTONEAREST) is var monitor and not 0
            && GetDpiForMonitor(monitor, MDT_RAW_DPI, out uint rawDpi, out _) == 0)
        {
            physicalDpi = rawDpi;
        }

        _unitsPerPixel = PadGeometry.UnitsPerPixel(physicalDpi, effectiveDpi);
        _padSettings.Speed = _speed * BaseGain / _unitsPerPixel;
    }

    private void OnTimer()
    {
        _gestures.Tick(Now);
        WindowsTick();
        _trace.NoteCursor();
        if (_gestures.ContactCount == 0 && _gestures.NextTickTimeMs is null && !WindowsBusy)
        {
            _timer.Stop();
            ReleaseDeviceIfIdle();
        }
    }

    private void PressButton(PadButton button, bool down)
    {
        _lastUseMs = Now;
        if (!_windowsGesture)
        {
            SendButton(button, down);
            return;
        }

        // The pad's own buttons are the buttons of the touchpad: Windows presses and lets go of the mouse button,
        // and knows that it is held while a finger drags.
        if (button == PadButton.Left)
        {
            _frames.LeftButton = down;
        }
        else
        {
            _frames.RightButton = down;
        }

        _proving = false;
        SendFrame();
    }

    // ----- Windows' touchpad engine -----

    /// <summary>The time of the performance counter in the unit of a touchpad's scan time, 100 microseconds.</summary>
    private static long ScanTime(long ticks) => (long)(ticks * (10_000.0 / Stopwatch.Frequency));

    /// <summary>
    /// True while Windows' engine still has something of the pad's: a finger, a button, or work left over from the
    /// last frame (see <see cref="SettleMs"/>).
    /// </summary>
    private bool WindowsBusy => _device is not null
        && (_frames.AnythingDown || _frames.LiftPending || _fingers.Count > 0 || Now - _lastSendMs < SettleMs);

    /// <summary>
    /// Makes sure Windows has a touchpad that fits the pad as it lies on the screen now. False when Windows cannot
    /// have one: the pad's own engine then does the work.
    /// </summary>
    private bool EnsureDevice()
    {
        if (PresentationSource.FromVisual(this) is not HwndSource source)
        {
            return false;
        }

        if (_device is null && (_preparing || !_prepared))
        {
            // Windows is not ready for the touchpad yet. This gesture is the pad's own; the next is Windows'.
            PrepareDevice();
            return false;
        }

        if (_surface.ActualWidth < 8 || _surface.ActualHeight < 8)
        {
            // Not laid out yet, or squeezed to nothing: no touchpad of that size, and no verdict on Windows.
            return false;
        }

        Point topLeft = _surface.PointToScreen(new Point(0, 0));
        Point bottomRight = _surface.PointToScreen(new Point(_surface.ActualWidth, _surface.ActualHeight));
        VirtualTouchpadArea area = VirtualTouchpadArea.Around(
            (int)Math.Round(topLeft.X),
            (int)Math.Round(topLeft.Y),
            (int)Math.Round(bottomRight.X - topLeft.X),
            (int)Math.Round(bottomRight.Y - topLeft.Y));

        // The size the touchpad claims sets the speed: Windows' engine works in real distances.
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        int physicalWidth = VirtualTouchpadArea.HundredthsOfInch(area.Width, scale, _speed);
        int physicalHeight = VirtualTouchpadArea.HundredthsOfInch(area.Height, scale, _speed);
        nint monitor = MonitorFromWindow(source.Handle, MONITOR_DEFAULTTONEAREST);
        var key = (area.Width, area.Height, physicalWidth, physicalHeight, monitor);
        if (_device is not null && key == _deviceKey)
        {
            _area = area;
            return true;
        }

        if (_device is not null && Now - _lastSendMs < ClickMs)
        {
            // The pad changed a moment after a tap. Windows may still hold the button of that click, and lets go
            // of it only while the touchpad is there: this gesture goes to the touchpad as it was.
            return true;
        }

        DisposeDevice();
        _device = VirtualTouchpadDevice.TryCreate(area.Width, area.Height, physicalWidth, physicalHeight, monitor);
        if (_device is null)
        {
            _windowsUnusable = true;
            ReportEngine();
            return false;
        }

        _frames = new VirtualTouchpadFrames(_device.HasScanTime);
        _deviceKey = key;
        _area = area;
        _trace.Add(PadEvent.Device, area.Width, area.Height, physicalWidth, physicalHeight);
        ReportEngine();
        return true;
    }

    /// <summary>
    /// Gets Windows ready for the touchpad before a finger lands. The first registration can take Windows half
    /// a second, which would hold up the first stroke and every key: so a touchpad is registered and taken away
    /// again on another thread, and the pad's own follows when that is done, which then takes a few milliseconds.
    /// </summary>
    private void PrepareDevice()
    {
        if (!ByWindows || _windowsUnusable || _preparing || _device is not null
            || !IsVisible || PresentationSource.FromVisual(this) is not HwndSource source)
        {
            return;
        }

        nint monitor = MonitorFromWindow(source.Handle, MONITOR_DEFAULTTONEAREST);
        _preparing = true;
        Task.Run(() =>
        {
            bool possible = VirtualTouchpadDevice.CanCreate(monitor);
            Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
            {
                _preparing = false;
                if (!possible)
                {
                    _windowsUnusable = true;
                }
                else if (IsVisible)
                {
                    _prepared = true;
                    if (ByWindows && !IsInUse)
                    {
                        EnsureDevice();
                    }
                }

                ReportEngine();
            });
        });
    }

    private void ReportEngine()
    {
        string engine = Engine;
        if (engine != _reportedEngine)
        {
            _reportedEngine = engine;
            _trace.Add(PadEvent.Engine, engine == "own" ? 0 : engine == "windows" ? 1 : 2);
            EngineChanged?.Invoke();
        }
    }

    private void DisposeDevice()
    {
        if (_device is null)
        {
            return;
        }

        // What Windows may still hold down for the touchpad: a button of the pad, or the button of a tap.
        bool clickDue = Now - _lastSendMs < ClickMs;
        bool left = _frames.LeftButton || clickDue;
        bool right = _frames.RightButton || clickDue;

        _device.Dispose();
        _device = null;
        _trace.Add(PadEvent.DeviceGone);
        _frames.Reset();
        _fingers.Clear();
        _sentFrameId = null;
        _proving = false;
        _buttonSeenDown = false;

        // Never on the ordinary ways out, which wait until Windows is done (see Close and WindowsBusy): only when
        // the touchpad had to go in the middle of something. Nothing may stay pressed then.
        if (left && GetAsyncKeyState(VK_LBUTTON) < 0)
        {
            _sender.MouseButton(MOUSEEVENTF_LEFTUP);
        }

        if (right && GetAsyncKeyState(VK_RBUTTON) < 0)
        {
            _sender.MouseButton(MOUSEEVENTF_RIGHTUP);
        }

        ReportEngine();
    }

    /// <summary>
    /// Takes the touchpad away from Windows when the pad works the pointer itself. Not when the pad is only out of
    /// sight: the touchpad stays until the keyboard closes. Every touchpad that comes or goes makes WPF build its
    /// list of touch devices anew, and a finger that is down on the keyboard at that moment never lifts for it:
    /// its tap is lost, or its key stays down. A pad that is closed and opened again keeps its touchpad, and is
    /// ready at once.
    /// </summary>
    private void ReleaseDeviceIfIdle()
    {
        if (_device is not null && !WindowsBusy && (!ByWindows || _windowsUnusable))
        {
            DisposeDevice();
        }
    }

    /// <summary>
    /// Reads the frame the pointer message in hand belongs to: all fingers the screen measured at the same moment,
    /// and when that was.
    /// </summary>
    private void ReadFrame(uint id)
    {
        _frameCount = 0;
        _frameId = null;
        _frameTime = ScanTime(Stopwatch.GetTimestamp());
        uint count = (uint)_frameInfo.Length;
        if (!GetPointerFrameInfo(id, ref count, _frameInfo) || count == 0 || count > _frameInfo.Length)
        {
            return;
        }

        _frameCount = (int)count;
        POINTER_INFO own = _frameInfo[0];
        for (int i = 1; i < _frameCount; i++)
        {
            if (_frameInfo[i].pointerId == id)
            {
                own = _frameInfo[i];
            }
        }

        _frameId = own.frameId;
        if (own.PerformanceCount != 0)
        {
            // When Windows received the frame: frames reach the keyboard unevenly, in twos and threes.
            _frameTime = ScanTime((long)own.PerformanceCount);
        }
    }

    /// <summary>Where the screen measured a finger of the frame in hand (not where Windows expects it to be next), or null.</summary>
    private POINT? MeasuredAt(uint id)
    {
        for (int i = 0; i < _frameCount; i++)
        {
            if (_frameInfo[i].pointerId == id)
            {
                return _frameInfo[i].ptPixelLocationRaw;
            }
        }

        return null;
    }

    /// <summary>Takes the new places of the fingers Windows knows from the frame in hand.</summary>
    private void MoveFingers(uint? except)
    {
        for (int i = 0; i < _frameCount; i++)
        {
            POINTER_INFO info = _frameInfo[i];
            if (info.pointerId != except
                && (info.pointerFlags & POINTER_FLAG_INCONTACT) != 0
                && _fingers.TryGetValue(info.pointerId, out PadFinger? finger)
                && !finger.Cancelled)
            {
                MoveFinger(info.pointerId, finger, info.ptPixelLocationRaw.X, info.ptPixelLocationRaw.Y);
            }
        }
    }

    private void MoveFinger(uint id, PadFinger finger, int x, int y)
    {
        finger.Travel = Math.Max(finger.Travel, double.Hypot(x - finger.DownX, y - finger.DownY));
        _frames.ContactMove((int)id, _area.X(x), _area.Y(y));
    }

    /// <summary>A finger came down on the surface. False when the touchpad has no room for it.</summary>
    private bool WindowsFingerDown(uint id, Point screen)
    {
        if (_fingers.ContainsKey(id))
        {
            // Windows gave the number of a finger that still waits to be reported as lifted to a new finger.
            LiftFinger(id);
        }

        MoveFingers(except: id);
        POINT at = MeasuredAt(id) ?? new POINT { X = (int)screen.X, Y = (int)screen.Y };
        if (!_frames.ContactDown((int)id, _area.X(at.X), _area.Y(at.Y)))
        {
            return false;
        }

        _fingers[id] = new PadFinger { DownMs = Now, DownX = at.X, DownY = at.Y };

        // One finger alone moves the pointer: watch whether it does.
        _proving = _fingers.Count == 1 && !_frames.LeftButton && !_frames.RightButton && GetCursorPos(out _proofCursor);
        _proofSince = Now;
        SendFrame();
        return true;
    }

    private void WindowsPointer(uint id, int message, nint lParam)
    {
        if (message == WM_POINTERUPDATE)
        {
            if (_frameId is { } frame && _sentFrameId == frame)
            {
                // Windows heard of this frame with its first message: every finger of it moved then.
                return;
            }

            if (_frameCount > 0)
            {
                MoveFingers(except: null);
            }
            else if (_fingers.TryGetValue(id, out PadFinger? finger) && !finger.Cancelled)
            {
                Point p = PointOf(lParam);
                MoveFinger(id, finger, (int)p.X, (int)p.Y);
            }
        }
        else if (message == WM_POINTERUP && !TakenAway(id))
        {
            // The finger lifts where it last was: what the screen makes of a fingertip that rolls off the glass
            // is no movement.
            MoveFingers(except: id);
            LiftFinger(id);
        }
        else if (!CancelFinger(id))
        {
            return;
        }

        SendFrame();
    }

    /// <summary>True when the frame in hand says that the finger did not lift but was taken away by Windows.</summary>
    private bool TakenAway(uint id)
    {
        for (int i = 0; i < _frameCount; i++)
        {
            if (_frameInfo[i].pointerId == id)
            {
                return (_frameInfo[i].pointerFlags & POINTER_FLAG_CANCELED) != 0;
            }
        }

        return false;
    }

    /// <summary>Reports a finger as lifted with the next frame. Short and still enough, Windows makes a click of it.</summary>
    private void LiftFinger(uint id)
    {
        if (_fingers.Remove(id))
        {
            _frames.ContactUp((int)id);
        }
    }

    /// <summary>
    /// A finger no longer counts (the pad went from under it, or Windows took it away). Windows is told that the
    /// touch was not meant, the way a touchpad reports a resting palm, and that it lifted only once it has been
    /// down too long to be a tap: neither may click. True when a frame is owed, false when Windows knows no such
    /// finger.
    /// </summary>
    private bool CancelFinger(uint id)
    {
        if (!_fingers.TryGetValue(id, out PadFinger? finger))
        {
            return false;
        }

        _frames.ContactCancel((int)id);
        if (Now - finger.DownMs >= CancelHoldMs)
        {
            LiftFinger(id);
        }
        else
        {
            finger.Cancelled = true;
            _timer.Start();
        }

        return true;
    }

    /// <summary>Tells Windows the state as it is now.</summary>
    private void SendFrame()
    {
        if (_device is null)
        {
            return;
        }

        long time = _frameTime ?? (ScanTime(Stopwatch.GetTimestamp()) - UnmeasuredLag);
        PadValue[] frame = _frames.NextFrame(time);
        bool taken = _device.Send(frame);
        _trace.Add(
            PadEvent.Frame,
            frame[0].Value,
            (_frames.LeftButton ? 1 : 0) | (_frames.RightButton ? 2 : 0),
            (int)(time & 0xFFFF),
            taken ? 1 : 0);
        if (!taken)
        {
            // Windows no longer takes the frames (the desktop changed, say). The next gesture starts with a new
            // touchpad; when that fails too, the pad's own engine takes over for the rest of the run.
            DisposeDevice();
            if (++_sendFailures >= 2)
            {
                _windowsUnusable = true;
                ReportEngine();
            }

            foreach (uint id in _contacts.Where(contact => ReferenceEquals(contact.Value, _surface)).Select(contact => contact.Key).ToList())
            {
                _contacts[id] = null;
            }

            return;
        }

        _sendFailures = 0;
        _sentFrameId = _frameId;
        _lastSendMs = Now;
        _timer.Start();
        TrackPointer();
    }

    private void WindowsTick()
    {
        if (_device is null)
        {
            return;
        }

        bool lifted = false;
        foreach ((uint id, PadFinger finger) in _fingers.ToList())
        {
            if (finger.Cancelled && Now - finger.DownMs >= CancelHoldMs)
            {
                LiftFinger(id);
                lifted = true;
            }
        }

        if (lifted || (_frames.AnythingDown && Now - _lastSendMs >= KeepAliveMs && !TouchWaits()))
        {
            SendFrame();
        }
        else
        {
            TrackPointer();
        }

        TrackButtons();
    }

    /// <summary>
    /// True when news from the screen waits to be read (the keyboard was busy for a moment). A resting finger is
    /// not reported again then: that frame would come from now, and the news, which is older, after it.
    /// </summary>
    private static bool TouchWaits() => (GetQueueStatus(QS_TOUCH | QS_POINTER) >> 16 & (QS_TOUCH | QS_POINTER)) != 0;

    /// <summary>
    /// Notices the clicks Windows makes of taps and of the pad's buttons, when a mouse button comes up: they may
    /// have moved the text caret.
    /// </summary>
    private void TrackButtons()
    {
        bool down = GetAsyncKeyState(VK_LBUTTON) < 0 || GetAsyncKeyState(VK_RBUTTON) < 0;
        if (down != _buttonSeenDown)
        {
            _trace.Add(PadEvent.MouseButton, down ? 1 : 0);
        }

        if (_buttonSeenDown && !down)
        {
            Clicked?.Invoke();
        }

        _buttonSeenDown = down;
    }

    /// <summary>
    /// Remembers where Windows' engine has taken the pointer, and notices when it takes it nowhere.
    /// </summary>
    private void TrackPointer()
    {
        if ((!_frames.AnythingDown && Now - _lastSendMs > 150) || !GetCursorPos(out POINT p))
        {
            return;
        }

        bool onKeyboard = IsOverKeyboard(p);
        if (onKeyboard && !(_padPoint is { } last && double.Hypot(p.X - last.X, p.Y - last.Y) < 400))
        {
            // Not the pad's doing: a touch on a key threw the pointer there. While a finger is on the pad it goes
            // back to where the pad had it, and Windows carries on from there.
            if (_fingers.Count > 0)
            {
                BringPointerHome();
            }

            return;
        }

        _padPoint = p;
        _padPointOnKeyboard = onKeyboard;
        if (!onKeyboard)
        {
            _home = p;
        }

        if (!_proving)
        {
            return;
        }

        if (p.X != _proofCursor.X || p.Y != _proofCursor.Y)
        {
            _proving = false;
            _strokesWithoutEffect = 0;
            return;
        }

        if (_fingers.Count != 1 || _frames.LeftButton || _frames.RightButton)
        {
            // Two fingers scroll: the pointer stays where it is.
            _proving = false;
            return;
        }

        PadFinger finger = _fingers.Values.First();
        if (finger.Cancelled || Now - _proofSince < ProofMs || finger.Travel * _unitsPerPixel < ProofTravelUnits)
        {
            return;
        }

        // The finger went 12 mm and the pointer did not move at all.
        _proving = false;
        Int32Rect screen = WindowInterop.GetScreen(0, new Int32Rect(p.X, p.Y, 1, 1)).Monitor;
        bool atEdge = p.X <= screen.X + 1 || p.X >= screen.X + screen.Width - 2 || p.Y <= screen.Y + 1 || p.Y >= screen.Y + screen.Height - 2;
        if (atEdge || (GetClipCursor(out RECT clip) && (clip.Width < screen.Width || clip.Height < screen.Height)))
        {
            // At an edge of its monitor, or held in a part of the screen by a program, it may have had nowhere to go.
            return;
        }

        _trace.Add(PadEvent.NoEffect, _strokesWithoutEffect + 1);
        if (++_strokesWithoutEffect >= 2)
        {
            // Twice in a row: Windows ignores the touchpad (touchpads are switched off in its settings, say).
            // From the next finger on, the pad works the pointer itself.
            _windowsUnusable = true;
            ReportEngine();
        }
    }

    private void SendButton(PadButton button, bool down)
    {
        _trace.Add(PadEvent.OwnButton, (int)button, down ? 1 : 0);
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
                _trace.Add(PadEvent.PointerHome, p.X, p.Y, pad.X, pad.Y);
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
            _trace.Add(PadEvent.PointerHome, p.X, p.Y, target.X, target.Y);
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

    /// <summary>A finger Windows' touchpad engine has been told of.</summary>
    private sealed class PadFinger
    {
        public long DownMs { get; init; }

        /// <summary>Where it landed, in screen pixels.</summary>
        public int DownX { get; init; }

        public int DownY { get; init; }

        /// <summary>The farthest it has been from where it landed, in screen pixels.</summary>
        public double Travel { get; set; }

        /// <summary>It no longer counts, and waits to be reported as lifted.</summary>
        public bool Cancelled { get; set; }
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
