using System.Windows;
using System.Windows.Input;
using OnScreenKeyboard.Core.Input;
using static OnScreenKeyboard.App.Native.NativeMethods;

namespace OnScreenKeyboard.App.Views;

/// <summary>What <see cref="MouseOrigin"/> found out about a mouse button message.</summary>
/// <param name="Down">True for a button going down, false for one coming up.</param>
/// <param name="Asked">True when Windows answered what the message was made from.</param>
/// <param name="DeviceType">Windows' answer: 1 keyboard, 2 mouse, 4 touch, 8 pen, 16 touchpad, 0 unknown.</param>
/// <param name="OriginId">Windows' answer: 1 a device, 2 a program that sends input, 4 Windows itself, 0 unknown.</param>
/// <param name="ExtraInformation">The lower 32 bits of the extra information of the message.</param>
/// <param name="WpfDevice">The number of the device WPF names for the event, or -1 when it names none.</param>
/// <param name="WpfSaysFinger">True when WPF marks the event as a finger's.</param>
/// <param name="FingerSeen">True when a finger that arrived as touch is on the keyboard, or left a moment ago.</param>
/// <param name="Copy">The outcome: true when the message is ignored as the copy of a finger.</param>
/// <param name="AfterTouchMs">How long after the last touch Windows made the message (negative: before it), or null when no touch has arrived yet.</param>
/// <param name="AsItsPress">True when a release got the outcome of its press, which is not what it would have got by itself.</param>
internal readonly record struct MouseButtonNote(
    bool Down,
    bool Asked,
    uint DeviceType,
    uint OriginId,
    uint ExtraInformation,
    int WpfDevice,
    bool WpfSaysFinger,
    bool FingerSeen,
    bool Copy,
    int? AfterTouchMs,
    bool AsItsPress);

/// <summary>
/// Tells the mouse events that Windows makes of a finger from real mouse input, for the keys and buttons that take
/// fingers as touch and the mouse as mouse (see <see cref="MouseCopy"/> for the why). It follows the fingers that
/// arrive as touch anywhere in the program, so that a mouse event made from a finger is only ignored when the
/// finger itself is being handled.
/// </summary>
internal static class MouseOrigin
{
    /// <summary>
    /// How long a finger counts as being on a window after the last that was heard of it. A finger at rest sends
    /// nothing; neither does one whose lift never arrives, because WPF made a new object for it in the meantime.
    /// That one must not count for ever.
    /// </summary>
    private const int FingerRestsMs = 30000;

    /// <summary>The fingers that arrived as touch and are on a window of the program.</summary>
    private static readonly List<Finger> Fingers = [];

    /// <summary>The open presses of each mouse button, in the order <see cref="MouseButton"/> counts them.</summary>
    private static readonly MousePresses[] Presses = [new(), new(), new(), new(), new()];

    /// <summary>When touch last arrived or was dealt with (Environment.TickCount), or null when none has yet.</summary>
    private static int? _lastTouchTime;
    private static bool _watching;

    /// <summary>
    /// The mouse button message judged last, and its outcome. Several keys and buttons ask about one message on its
    /// way through the window: they all get the same answer, and the message is noted once.
    /// </summary>
    private static (int Time, MouseButton Button, bool Down, bool Copy)? _judged;

    /// <summary>Told about every mouse button message that a key or button asked about (for the mouse pad's record).</summary>
    public static Action<MouseButtonNote>? Noted { get; set; }

    /// <summary>
    /// Starts following the fingers that arrive as touch. Call once, on the thread that owns the windows, before
    /// the first window is shown.
    /// </summary>
    public static void Watch()
    {
        if (_watching)
        {
            return;
        }

        _watching = true;
        InputManager.Current.PreNotifyInput += OnTouchArrives;
        InputManager.Current.PostNotifyInput += OnTouchDealtWith;
    }

    /// <summary>
    /// True when a mouse event is the copy Windows made of a finger that is handled as touch: the event is to be
    /// ignored. False for a mouse, a touchpad and a pen, and for a finger that reaches the program as mouse input
    /// only. The release of a button gets the answer its press got, so that nothing stays pressed.
    /// </summary>
    public static bool IsFingerCopy(MouseEventArgs e)
    {
        var button = e as MouseButtonEventArgs;
        bool? downOrUp = button is null ? null : DownOrUp(e.RoutedEvent);
        if (button is not null && downOrUp is { } sameWay && _judged is { } judged
            && judged.Time == e.Timestamp && judged.Button == button.ChangedButton && judged.Down == sameWay)
        {
            // The same message, asked about by the next key or button on its way.
            return judged.Copy;
        }

        bool wpfSaysFinger = e.StylusDevice is { } stylus && (stylus.TabletDevice is null || stylus.TabletDevice.Type == TabletDeviceType.Touch);
        bool asked = GetCurrentInputMessageSource(out INPUT_MESSAGE_SOURCE source);
        MessageDevice windowsSays = asked ? MouseCopy.FromDeviceType(source.deviceType) : MessageDevice.Unknown;
        long extraInformation = GetMessageExtraInfo();
        bool fingerSeen = MouseCopy.FingerSeen(AnyFingerDown(Environment.TickCount), e.Timestamp, _lastTouchTime);
        bool alone = MouseCopy.IsCopy(windowsSays, extraInformation, wpfSaysFinger, fingerSeen);
        if (button is null || downOrUp is not { } down)
        {
            return alone;
        }

        int number = (int)button.ChangedButton;
        bool copy = (uint)number >= (uint)Presses.Length ? alone
            : down ? Presses[number].Press(alone)
            : Presses[number].Release(alone);
        _judged = (e.Timestamp, button.ChangedButton, down, copy);
        Noted?.Invoke(new MouseButtonNote(
            down,
            asked,
            source.deviceType,
            source.originId,
            unchecked((uint)extraInformation),
            e.StylusDevice?.Id ?? -1,
            wpfSaysFinger,
            fingerSeen,
            copy,
            _lastTouchTime is { } last ? unchecked(e.Timestamp - last) : null,
            copy != alone));
        return copy;
    }

    /// <summary>True for the event of a mouse button going down, false for one coming up, null for any other.</summary>
    private static bool? DownOrUp(RoutedEvent kind)
    {
        if (kind == Mouse.PreviewMouseDownEvent || kind == Mouse.MouseDownEvent
            || kind == UIElement.PreviewMouseLeftButtonDownEvent || kind == UIElement.MouseLeftButtonDownEvent
            || kind == UIElement.PreviewMouseRightButtonDownEvent || kind == UIElement.MouseRightButtonDownEvent)
        {
            return true;
        }

        if (kind == Mouse.PreviewMouseUpEvent || kind == Mouse.MouseUpEvent
            || kind == UIElement.PreviewMouseLeftButtonUpEvent || kind == UIElement.MouseLeftButtonUpEvent
            || kind == UIElement.PreviewMouseRightButtonUpEvent || kind == UIElement.MouseRightButtonUpEvent)
        {
            return false;
        }

        return null;
    }

    /// <summary>A finger arrives as touch, before any key or button hears of it.</summary>
    private static void OnTouchArrives(object sender, NotifyInputEventArgs e)
    {
        if (e.StagingItem.Input is not TouchEventArgs touch)
        {
            return;
        }

        RoutedEvent kind = touch.RoutedEvent;
        TouchDevice device = touch.TouchDevice;
        int now = Environment.TickCount;
        if (kind == UIElement.PreviewTouchUpEvent)
        {
            Forget(device.Id);
            _lastTouchTime = now;
        }
        else if (kind == UIElement.PreviewTouchDownEvent)
        {
            // By number: WPF may have made a new object for a finger it knew already.
            Forget(device.Id);
            Fingers.Add(new Finger(device, now));
            _lastTouchTime = now;
        }
        else if (kind == UIElement.PreviewTouchMoveEvent)
        {
            if (Known(device) is { } finger)
            {
                finger.Heard = now;
            }
            else
            {
                // A finger that had left the windows and came back, or one that was at rest for long.
                Forget(device.Id);
                Fingers.Add(new Finger(device, now));
                _lastTouchTime = now;
            }
        }
    }

    /// <summary>
    /// The keys and buttons have done their work with a finger that came down or lifted. Windows makes its mouse
    /// copy only after that, and the work can have taken a while (a panel was built): the time counts from here.
    /// </summary>
    private static void OnTouchDealtWith(object sender, NotifyInputEventArgs e)
    {
        if (e.StagingItem.Input is not TouchEventArgs touch)
        {
            return;
        }

        RoutedEvent kind = touch.RoutedEvent;
        if (kind == UIElement.PreviewTouchUpEvent || kind == UIElement.TouchUpEvent
            || kind == UIElement.PreviewTouchDownEvent || kind == UIElement.TouchDownEvent)
        {
            _lastTouchTime = Environment.TickCount;
        }
    }

    private static Finger? Known(TouchDevice device)
    {
        foreach (Finger finger in Fingers)
        {
            if (ReferenceEquals(finger.Device, device))
            {
                return finger;
            }
        }

        return null;
    }

    private static void Forget(int number)
    {
        for (int i = Fingers.Count - 1; i >= 0; i--)
        {
            if (Fingers[i].Device.Id == number)
            {
                Fingers.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// True while a finger that arrived as touch is on a window of the program. A finger that left the windows
    /// with nothing holding on to it is forgotten: its lift never arrives. So is one that nothing was heard of
    /// for <see cref="FingerRestsMs"/>.
    /// </summary>
    private static bool AnyFingerDown(int now)
    {
        for (int i = Fingers.Count - 1; i >= 0; i--)
        {
            Finger finger = Fingers[i];
            if (!finger.Device.IsActive || finger.Device.DirectlyOver is null || unchecked(now - finger.Heard) > FingerRestsMs)
            {
                Fingers.RemoveAt(i);
            }
        }

        return Fingers.Count > 0;
    }

    /// <summary>A finger that arrived as touch.</summary>
    private sealed class Finger(TouchDevice device, int heard)
    {
        public TouchDevice Device { get; } = device;

        /// <summary>When the finger was last heard of (Environment.TickCount).</summary>
        public int Heard { get; set; } = heard;
    }
}
