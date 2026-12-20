using OnScreenKeyboard.Core.Input;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="MouseCopy"/>: which mouse messages are the copy Windows makes of a finger.</summary>
public class MouseCopyTests
{
    /// <summary>The extra information of a mouse message made from a finger of the device with this number.</summary>
    private static long Finger(int deviceNumber) => MouseCopy.Signature | MouseCopy.TouchBit | ((uint)deviceNumber & MouseCopy.DeviceNumberMask);

    /// <summary>The extra information of a mouse message made from a pen with this number.</summary>
    private static long Pen(int deviceNumber) => MouseCopy.Signature | ((uint)deviceNumber & MouseCopy.DeviceNumberMask);

    [Theory]
    [InlineData(0x04u, MessageDevice.Touch)]
    [InlineData(0x08u, MessageDevice.Pen)]
    [InlineData(0x10u, MessageDevice.Touchpad)]
    [InlineData(0x02u, MessageDevice.Mouse)]
    [InlineData(0x01u, MessageDevice.Keyboard)]
    [InlineData(0x00u, MessageDevice.Unknown)]
    [InlineData(0x40u, MessageDevice.Unknown)] // a type this program does not know
    [InlineData(0x06u, MessageDevice.Touch)] // a finger wins over the mouse it was turned into
    public void The_device_type_Windows_reports(uint deviceType, MessageDevice expected)
    {
        Assert.Equal(expected, MouseCopy.FromDeviceType(deviceType));
    }

    [Fact]
    public void What_Windows_says_about_a_finger_needs_nothing_else()
    {
        // The case that made taps count twice: WPF names no device, because the number is beyond 127.
        Assert.True(MouseCopy.IsFromFinger(MessageDevice.Touch, extraInformation: 0, wpfSaysFinger: false));
        Assert.True(MouseCopy.IsFromFinger(MessageDevice.Touch, Finger(24), wpfSaysFinger: false));
        Assert.True(MouseCopy.IsFromFinger(MessageDevice.Touch, Finger(2), wpfSaysFinger: true));
    }

    [Fact]
    public void A_pen_is_no_finger_even_when_WPF_names_a_touch_screen()
    {
        // A pen with the number 130: its lower 7 bits are 2, the first finger of the built-in touch screen.
        Assert.False(MouseCopy.IsFromFinger(MessageDevice.Pen, Pen(130), wpfSaysFinger: true));
        Assert.False(MouseCopy.IsFromFinger(MessageDevice.Pen, extraInformation: 0, wpfSaysFinger: true));
    }

    [Fact]
    public void A_touchpad_is_no_finger_whatever_else_is_said()
    {
        // The keyboard's own mouse pad is a touchpad to Windows. Its click on a key is a click, also while the
        // finger that made it is on the keyboard.
        Assert.False(MouseCopy.IsFromFinger(MessageDevice.Touchpad, extraInformation: 0, wpfSaysFinger: false));
        Assert.False(MouseCopy.IsFromFinger(MessageDevice.Touchpad, extraInformation: 0, wpfSaysFinger: true));
        Assert.False(MouseCopy.IsFromFinger(MessageDevice.Touchpad, Finger(2), wpfSaysFinger: true));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Touchpad, Finger(2), wpfSaysFinger: true, fingerSeen: true));
    }

    [Theory]
    [InlineData(MessageDevice.Unknown)]
    [InlineData(MessageDevice.Mouse)]
    [InlineData(MessageDevice.Keyboard)]
    public void Without_a_finger_or_pen_from_Windows_the_signature_decides(MessageDevice windowsSays)
    {
        Assert.True(MouseCopy.IsFromFinger(windowsSays, Finger(2), wpfSaysFinger: false));
        Assert.True(MouseCopy.IsFromFinger(windowsSays, Finger(152), wpfSaysFinger: false));
        Assert.False(MouseCopy.IsFromFinger(windowsSays, Pen(12), wpfSaysFinger: false));

        // The signature says pen: WPF's device is the wrong one.
        Assert.False(MouseCopy.IsFromFinger(windowsSays, Pen(130), wpfSaysFinger: true));
    }

    [Theory]
    [InlineData(MessageDevice.Unknown)]
    [InlineData(MessageDevice.Mouse)]
    public void Without_a_signature_WPFs_word_counts(MessageDevice windowsSays)
    {
        Assert.False(MouseCopy.IsFromFinger(windowsSays, extraInformation: 0, wpfSaysFinger: false));
        Assert.True(MouseCopy.IsFromFinger(windowsSays, extraInformation: 0, wpfSaysFinger: true));

        // Extra information of a program's own (not Windows' signature) changes nothing.
        Assert.False(MouseCopy.IsFromFinger(windowsSays, extraInformation: 0x12345678, wpfSaysFinger: false));
        Assert.False(MouseCopy.IsFromFinger(windowsSays, extraInformation: 0xFF515800, wpfSaysFinger: false));
    }

    [Fact]
    public void The_extra_information_may_arrive_sign_extended()
    {
        long signExtended = unchecked((long)0xFFFFFFFFFF515782UL);
        Assert.True(MouseCopy.HasSignature(signExtended));
        Assert.Equal(2, MouseCopy.DeviceNumber(signExtended));
        Assert.True(MouseCopy.IsFromFinger(MessageDevice.Unknown, signExtended, wpfSaysFinger: false));
    }

    [Fact]
    public void The_device_number_is_only_seven_bits_wide()
    {
        Assert.Equal(24, MouseCopy.DeviceNumber(Finger(24)));
        Assert.Equal(24, MouseCopy.DeviceNumber(Finger(152))); // 152 = 128 + 24: Windows has no room for more
        Assert.Equal(12, MouseCopy.DeviceNumber(Pen(12)));
        Assert.Equal(-1, MouseCopy.DeviceNumber(0));
        Assert.Equal(-1, MouseCopy.DeviceNumber(0x12345678));
    }

    [Fact]
    public void Every_number_a_finger_can_have_is_recognised()
    {
        for (int number = 0; number < 1024; number++)
        {
            Assert.True(MouseCopy.IsFromFinger(MessageDevice.Touch, Finger(number), wpfSaysFinger: false));
            Assert.True(MouseCopy.IsFromFinger(MessageDevice.Unknown, Finger(number), wpfSaysFinger: false));
            Assert.False(MouseCopy.IsFromFinger(MessageDevice.Unknown, Pen(number), wpfSaysFinger: true));
        }
    }

    [Fact]
    public void The_copy_of_a_finger_the_keyboard_has_as_touch_is_ignored()
    {
        // The touch screen the PC started with: WPF knows the device.
        Assert.True(MouseCopy.IsCopy(MessageDevice.Touch, Finger(2), wpfSaysFinger: true, fingerSeen: true));

        // A device with a number beyond 127: WPF names none, Windows says finger, and the finger arrived as touch.
        Assert.True(MouseCopy.IsCopy(MessageDevice.Touch, Finger(168), wpfSaysFinger: false, fingerSeen: true));

        // The same when Windows gives no answer and only the signature tells.
        Assert.True(MouseCopy.IsCopy(MessageDevice.Unknown, Finger(168), wpfSaysFinger: false, fingerSeen: true));
        Assert.True(MouseCopy.IsCopy(MessageDevice.Mouse, Finger(168), wpfSaysFinger: false, fingerSeen: true));
    }

    [Fact]
    public void WPFs_own_word_needs_no_finger_seen()
    {
        // As before the change: however late the copy comes, what WPF marks as a finger's is ignored.
        Assert.True(MouseCopy.IsCopy(MessageDevice.Touch, Finger(2), wpfSaysFinger: true, fingerSeen: false));
        Assert.True(MouseCopy.IsCopy(MessageDevice.Unknown, extraInformation: 0, wpfSaysFinger: true, fingerSeen: false));
    }

    [Fact]
    public void A_finger_that_arrives_as_mouse_messages_only_keeps_working()
    {
        // No touch reached the keyboard for it: the mouse messages are all there is of the tap.
        Assert.False(MouseCopy.IsCopy(MessageDevice.Touch, Finger(40), wpfSaysFinger: false, fingerSeen: false));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Unknown, Finger(40), wpfSaysFinger: false, fingerSeen: false));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Touch, extraInformation: 0, wpfSaysFinger: false, fingerSeen: false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_mouse_a_touchpad_and_a_pen_are_never_a_copy(bool fingerSeen)
    {
        // A real mouse click while a finger rests on the keyboard is still a mouse click.
        Assert.False(MouseCopy.IsCopy(MessageDevice.Mouse, extraInformation: 0, wpfSaysFinger: false, fingerSeen));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Touchpad, extraInformation: 0, wpfSaysFinger: false, fingerSeen));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Unknown, extraInformation: 0, wpfSaysFinger: false, fingerSeen));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Pen, Pen(12), wpfSaysFinger: false, fingerSeen));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Pen, Pen(130), wpfSaysFinger: true, fingerSeen));
        Assert.False(MouseCopy.IsCopy(MessageDevice.Unknown, Pen(12), wpfSaysFinger: false, fingerSeen));
    }

    [Fact]
    public void A_finger_on_the_keyboard_is_seen_whatever_the_times()
    {
        Assert.True(MouseCopy.FingerSeen(fingerDown: true, messageTime: 0, lastTouchTime: null));
        Assert.True(MouseCopy.FingerSeen(fingerDown: true, messageTime: 500000, lastTouchTime: 1000));
    }

    [Fact]
    public void Without_any_touch_so_far_no_finger_is_seen()
    {
        Assert.False(MouseCopy.FingerSeen(fingerDown: false, messageTime: 0, lastTouchTime: null));
        Assert.False(MouseCopy.FingerSeen(fingerDown: false, messageTime: 123456, lastTouchTime: null));
    }

    [Theory]
    [InlineData(0, true)] // made in the same millisecond as the lift
    [InlineData(5, true)]
    [InlineData(MouseCopy.AfterLiftMs - 1, true)]
    [InlineData(MouseCopy.AfterLiftMs, false)]
    [InlineData(60000, false)] // a minute later: a tap of its own
    [InlineData(-300, true)] // made before the keyboard got round to the lift
    [InlineData(-MouseCopy.BeforeLiftMs + 1, true)]
    [InlineData(-MouseCopy.BeforeLiftMs, false)]
    [InlineData(-3600000, false)]
    public void A_lifted_finger_is_seen_for_a_moment(int laterMs, bool expected)
    {
        const int lift = 5000000;
        Assert.Equal(expected, MouseCopy.FingerSeen(fingerDown: false, messageTime: lift + laterMs, lastTouchTime: lift));
    }

    [Theory]
    [InlineData(int.MaxValue - 3, 10, true)] // the counter went from its highest value to its lowest in between
    [InlineData(int.MaxValue - 3, 3000, false)]
    [InlineData(int.MinValue + 5, -20, true)] // and the other way round: the message is the older one
    public void The_times_may_wrap_around(int lift, int laterMs, bool expected)
    {
        int messageTime = unchecked(lift + laterMs);
        Assert.Equal(expected, MouseCopy.FingerSeen(fingerDown: false, messageTime, lift));
    }
}
