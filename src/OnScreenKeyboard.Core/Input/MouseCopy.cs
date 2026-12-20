namespace OnScreenKeyboard.Core.Input;

/// <summary>What Windows says an input message was made from (the device types of GetCurrentInputMessageSource).</summary>
public enum MessageDevice
{
    /// <summary>Windows does not say: no input message is being handled, or the question could not be asked.</summary>
    Unknown,

    /// <summary>A keyboard.</summary>
    Keyboard,

    /// <summary>A mouse, or a program that sends mouse input.</summary>
    Mouse,

    /// <summary>A finger on a touch screen.</summary>
    Touch,

    /// <summary>A pen.</summary>
    Pen,

    /// <summary>A touchpad.</summary>
    Touchpad,
}

/// <summary>
/// Tells the mouse messages that Windows makes out of a finger from real mouse input.
/// </summary>
/// <remarks>
/// Windows hands the first finger on a window to the program twice: as touch, and once more as mouse messages
/// (a move, the left button down and up) for programs that know no touch. WPF passes both on. The keyboard acts on
/// the touch, so it has to ignore the mouse copy, or every tap would count twice: a key typed twice, a switch
/// flipped there and back.
/// <para>
/// WPF marks such a mouse event with the device it came from, but it finds that device by a number of which
/// Windows passes only the lower 7 bits along with the message. Windows hands these numbers out counting up and
/// never a second time: every program that registers for touch injection takes new ones, a virtual touchpad a
/// dozen each time it is registered. On a PC that has been running for a while, a touch device that arrives late
/// (a test tool, a touch screen plugged in or switched on again) has numbers beyond 127, and WPF then names no
/// device for its mouse copies, or the wrong one. So Windows is asked what the message was made from; WPF's own
/// answer counts only where Windows gives none.
/// </para>
/// <para>
/// A mouse message made from a finger is ignored only when that finger also reached the keyboard as touch
/// (<see cref="FingerSeen"/>), or WPF says so itself. Where a touch device reaches a program as mouse messages
/// only, they are all the keyboard gets of a tap, and they stay in use.
/// </para>
/// </remarks>
public static class MouseCopy
{
    /// <summary>What Windows puts into the upper 24 bits of the extra information of a mouse message it made from a finger or a pen.</summary>
    public const uint Signature = 0xFF515700;

    /// <summary>The bits of the extra information that hold <see cref="Signature"/>.</summary>
    public const uint SignatureMask = 0xFFFFFF00;

    /// <summary>Set in the extra information when the message was made from a finger, clear when from a pen.</summary>
    public const uint TouchBit = 0x80;

    /// <summary>The bits of the extra information that hold the device number: only 7 of them.</summary>
    public const uint DeviceNumberMask = 0x7F;

    /// <summary>
    /// How long after a finger left the keyboard a mouse message made from a finger still counts as that finger's
    /// copy, measured from the moment the keyboard had dealt with the lift to the time Windows made the message
    /// (not to the time the keyboard got round to it). Windows makes the copy when the keyboard has dealt with
    /// the lift, so it is a matter of milliseconds.
    /// </summary>
    public const int AfterLiftMs = 1000;

    /// <summary>
    /// How much older than the last finger a mouse message may be and still count as a finger's copy: it waited
    /// in the queue, or it carries the time of the finger while the keyboard was still busy with that finger.
    /// </summary>
    public const int BeforeLiftMs = 10000;

    // INPUT_MESSAGE_DEVICE_TYPE
    private const uint IMDT_KEYBOARD = 0x01;
    private const uint IMDT_MOUSE = 0x02;
    private const uint IMDT_TOUCH = 0x04;
    private const uint IMDT_PEN = 0x08;
    private const uint IMDT_TOUCHPAD = 0x10;

    /// <summary>Translates the device type that GetCurrentInputMessageSource reports.</summary>
    public static MessageDevice FromDeviceType(uint deviceType) =>
        (deviceType & IMDT_TOUCH) != 0 ? MessageDevice.Touch
        : (deviceType & IMDT_PEN) != 0 ? MessageDevice.Pen
        : (deviceType & IMDT_TOUCHPAD) != 0 ? MessageDevice.Touchpad
        : (deviceType & IMDT_MOUSE) != 0 ? MessageDevice.Mouse
        : (deviceType & IMDT_KEYBOARD) != 0 ? MessageDevice.Keyboard
        : MessageDevice.Unknown;

    /// <summary>True when the extra information of a mouse message says that Windows made it from a finger or a pen.</summary>
    public static bool HasSignature(long extraInformation) => (Low(extraInformation) & SignatureMask) == Signature;

    /// <summary>
    /// The lower 7 bits of the number of the device a mouse message was made from, or -1 when the extra
    /// information carries no <see cref="Signature"/>.
    /// </summary>
    public static int DeviceNumber(long extraInformation) =>
        HasSignature(extraInformation) ? (int)(Low(extraInformation) & DeviceNumberMask) : -1;

    /// <summary>
    /// True when a mouse message was made from a finger.
    /// </summary>
    /// <param name="windowsSays">What Windows says the message that is being handled was made from.</param>
    /// <param name="extraInformation">The extra information of that message (GetMessageExtraInfo).</param>
    /// <param name="wpfSaysFinger">True when WPF marks the mouse event as coming from a touch device.</param>
    public static bool IsFromFinger(MessageDevice windowsSays, long extraInformation, bool wpfSaysFinger)
    {
        switch (windowsSays)
        {
            case MessageDevice.Touch:
                return true;

            case MessageDevice.Pen:
                // WPF may have looked the number up and found a touch screen that has nothing to do with it.
                return false;

            case MessageDevice.Touchpad:
                // A click made with a touchpad is a click whatever else is said. The keyboard's own mouse pad
                // is a touchpad to Windows: the finger that works it is on the keyboard while it clicks.
                return false;
        }

        if (HasSignature(extraInformation))
        {
            return (Low(extraInformation) & TouchBit) != 0;
        }

        // No message of Windows' to go by (WPF raised the event later by itself): WPF's own word.
        return wpfSaysFinger;
    }

    /// <summary>
    /// True when a mouse message is the copy of a finger that the keyboard has as touch: the message is to be
    /// ignored, the touch does the work.
    /// </summary>
    /// <param name="windowsSays">What Windows says the message that is being handled was made from.</param>
    /// <param name="extraInformation">The extra information of that message (GetMessageExtraInfo).</param>
    /// <param name="wpfSaysFinger">True when WPF marks the mouse event as coming from a touch device.</param>
    /// <param name="fingerSeen">True when a finger reached the keyboard as touch and is still down, or left a moment ago (<see cref="FingerSeen"/>).</param>
    public static bool IsCopy(MessageDevice windowsSays, long extraInformation, bool wpfSaysFinger, bool fingerSeen) =>
        IsFromFinger(windowsSays, extraInformation, wpfSaysFinger) && (wpfSaysFinger || fingerSeen);

    /// <summary>
    /// True when a finger that reached the keyboard as touch can be what a mouse message was made from: one is
    /// down, or one was there within <see cref="AfterLiftMs"/> before Windows made the message.
    /// </summary>
    /// <param name="fingerDown">True while a finger that arrived as touch is on the keyboard.</param>
    /// <param name="messageTime">When Windows made the mouse message (milliseconds, a counter that wraps around).</param>
    /// <param name="lastTouchTime">When touch last arrived (the same counter), or null when none has yet.</param>
    public static bool FingerSeen(bool fingerDown, int messageTime, int? lastTouchTime)
    {
        if (fingerDown)
        {
            return true;
        }

        if (lastTouchTime is not { } last)
        {
            return false;
        }

        // The counter wraps around every 49.7 days; the difference of two close times stays right across that.
        int later = unchecked(messageTime - last);
        return later is > -BeforeLiftMs and < AfterLiftMs;
    }

    /// <summary>The lower 32 bits: the extra information is a pointer-sized value that may arrive sign-extended.</summary>
    private static uint Low(long extraInformation) => unchecked((uint)extraInformation);
}
