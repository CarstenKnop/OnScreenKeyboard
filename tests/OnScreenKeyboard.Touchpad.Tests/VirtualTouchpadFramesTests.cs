namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>
/// The description and the frames of the virtual touchpad, value for value what Windows' own on-screen touchpad
/// sends (plus the scan time).
/// </summary>
public class VirtualTouchpadFramesTests
{
    private const int Desktop = 0x01;
    private const int Button = 0x09;
    private const int Digitizer = 0x0D;

    [Fact]
    public void The_description_without_scan_time_is_that_of_Windows_own_pad()
    {
        PadUsage[] usages = VirtualTouchpadFrames.Describe(400, 400, 525, 525, scanTime: false);

        Assert.Equal(
            [
                new PadUsage(1, Desktop, 0x30, 400, 0x13, 0x0E, 525),
                new PadUsage(1, Desktop, 0x31, 400, 0x13, 0x0E, 525),
                new PadUsage(1, Digitizer, 0x42, 1, 0, 0, 1),
                new PadUsage(1, Digitizer, 0x32, 1, 0, 0, 1),
                new PadUsage(1, Digitizer, 0x30, 1024),
                new PadUsage(1, Digitizer, 0x47, 1),
                new PadUsage(1, Digitizer, 0x51, 10),
                new PadUsage(0, Button, 1, 1, 0, 0, 1),
                new PadUsage(0, Button, 2, 1, 0, 0, 1),
                new PadUsage(0, Button, 3, 1, 0, 0, 1),
                new PadUsage(0, Digitizer, 0x54, 10),
            ],
            usages);
    }

    [Fact]
    public void The_scan_time_is_one_more_value_at_the_end_of_the_description()
    {
        PadUsage[] usages = VirtualTouchpadFrames.Describe(900, 600, 1181, 787);

        Assert.Equal(12, usages.Length);
        Assert.Equal(new PadUsage(0, Digitizer, 0x56, 65535), usages[^1]);
        Assert.Equal(new PadUsage(1, Desktop, 0x30, 900, 0x13, 0x0E, 1181), usages[0]);
        Assert.Equal(new PadUsage(1, Desktop, 0x31, 600, 0x13, 0x0E, 787), usages[1]);
    }

    [Fact]
    public void A_size_of_nothing_is_described_as_one()
    {
        PadUsage[] usages = VirtualTouchpadFrames.Describe(0, -5, 0, 0);

        Assert.Equal(1, usages[0].LogicalMax);
        Assert.Equal(1, usages[0].PhysicalMax);
        Assert.Equal(1, usages[1].LogicalMax);
        Assert.Equal(1, usages[1].PhysicalMax);
    }

    [Fact]
    public void A_frame_with_no_finger_holds_the_count_the_buttons_and_the_time()
    {
        var pad = new VirtualTouchpadFrames();

        Assert.Equal(
            [
                new PadValue(Digitizer, 0x54, 0, 0),
                new PadValue(Button, 1, 0, 0),
                new PadValue(Button, 2, 0, 0),
                new PadValue(Button, 3, 0, 0),
                new PadValue(Digitizer, 0x56, 1234, 0),
            ],
            pad.NextFrame(1234));
    }

    [Fact]
    public void A_frame_with_one_finger()
    {
        var pad = new VirtualTouchpadFrames();
        Assert.True(pad.ContactDown(7001, 120, 80));

        Assert.Equal(
            [
                new PadValue(Digitizer, 0x54, 1, 0),
                new PadValue(Button, 1, 0, 0),
                new PadValue(Button, 2, 0, 0),
                new PadValue(Button, 3, 0, 0),
                new PadValue(Digitizer, 0x56, 50, 0),
                new PadValue(Desktop, 0x30, 120, 1),
                new PadValue(Desktop, 0x31, 80, 1),
                new PadValue(Digitizer, 0x42, 1, 1),
                new PadValue(Digitizer, 0x32, 1, 1),
                new PadValue(Digitizer, 0x30, 100, 1),
                new PadValue(Digitizer, 0x47, 1, 1),
                new PadValue(Digitizer, 0x51, 0, 1),
            ],
            pad.NextFrame(50));
    }

    [Fact]
    public void Without_scan_time_a_frame_is_exactly_what_Windows_own_pad_sends()
    {
        var pad = new VirtualTouchpadFrames(scanTime: false);
        pad.ContactDown(1, 10, 20);
        pad.ContactDown(2, 30, 40);

        PadValue[] frame = pad.NextFrame(0);

        Assert.Equal(4 + (7 * 2), frame.Length);
        Assert.Equal(new PadValue(Digitizer, 0x54, 2, 0), frame[0]);
        Assert.Equal(new PadValue(Desktop, 0x30, 10, 1), frame[4]);
        Assert.Equal(new PadValue(Desktop, 0x30, 30, 2), frame[11]);
        Assert.DoesNotContain(frame, value => value.Usage == 0x56);
    }

    [Fact]
    public void Every_finger_has_its_own_collection_and_keeps_its_number()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(500, 10, 11);
        pad.ContactDown(501, 20, 21);
        pad.NextFrame(1);
        pad.ContactMove(501, 25, 26);

        PadValue[] frame = pad.NextFrame(2);

        Assert.Equal(2, Value(frame, Digitizer, 0x54, 0));
        Assert.Equal(10, Value(frame, Desktop, 0x30, 1));
        Assert.Equal(11, Value(frame, Desktop, 0x31, 1));
        Assert.Equal(0, Value(frame, Digitizer, 0x51, 1));
        Assert.Equal(25, Value(frame, Desktop, 0x30, 2));
        Assert.Equal(26, Value(frame, Desktop, 0x31, 2));
        Assert.Equal(1, Value(frame, Digitizer, 0x51, 2));
    }

    [Fact]
    public void A_lifted_finger_is_reported_once_as_not_touching_where_it_last_was()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(9, 100, 200);
        pad.NextFrame(1);
        pad.ContactMove(9, 110, 190);
        pad.NextFrame(2);

        Assert.True(pad.ContactUp(9));
        Assert.Equal(0, pad.ContactCount);
        Assert.True(pad.LiftPending);
        PadValue[] lift = pad.NextFrame(3);

        Assert.Equal(1, Value(lift, Digitizer, 0x54, 0));
        Assert.Equal(110, Value(lift, Desktop, 0x30, 1));
        Assert.Equal(190, Value(lift, Desktop, 0x31, 1));
        Assert.Equal(0, Value(lift, Digitizer, 0x42, 1));
        Assert.Equal(0, Value(lift, Digitizer, 0x32, 1));
        Assert.Equal(0, Value(lift, Digitizer, 0x51, 1));

        Assert.False(pad.LiftPending);
        PadValue[] after = pad.NextFrame(4);
        Assert.Equal(0, Value(after, Digitizer, 0x54, 0));
        Assert.Equal(5, after.Length);
    }

    [Fact]
    public void When_the_first_of_two_fingers_lifts_the_other_moves_up_to_the_first_collection_with_its_own_number()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(1, 10, 10);
        pad.ContactDown(2, 20, 20);
        pad.NextFrame(1);
        pad.ContactUp(1);
        PadValue[] lift = pad.NextFrame(2);

        Assert.Equal(2, Value(lift, Digitizer, 0x54, 0));
        Assert.Equal(0, Value(lift, Digitizer, 0x42, 1));
        Assert.Equal(1, Value(lift, Digitizer, 0x42, 2));

        PadValue[] after = pad.NextFrame(3);

        Assert.Equal(1, Value(after, Digitizer, 0x54, 0));
        Assert.Equal(20, Value(after, Desktop, 0x30, 1));
        Assert.Equal(1, Value(after, Digitizer, 0x51, 1));
    }

    [Fact]
    public void A_new_finger_takes_the_smallest_number_that_is_free()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(1, 0, 0);
        pad.ContactDown(2, 0, 0);
        pad.ContactDown(3, 0, 0);
        pad.NextFrame(1);
        pad.ContactUp(2);
        pad.NextFrame(2);

        pad.ContactDown(4, 5, 5);
        PadValue[] frame = pad.NextFrame(3);

        Assert.Equal([0, 2, 1], Numbers(frame));
    }

    [Fact]
    public void A_number_is_not_given_out_again_before_its_lift_was_reported()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(1, 0, 0);
        pad.NextFrame(1);
        pad.ContactUp(1);
        pad.ContactDown(2, 9, 9);

        PadValue[] frame = pad.NextFrame(2);

        Assert.Equal([0, 1], Numbers(frame));
        Assert.Equal(0, Value(frame, Digitizer, 0x42, 1));
        Assert.Equal(1, Value(frame, Digitizer, 0x42, 2));
    }

    [Fact]
    public void A_finger_that_lifts_before_any_frame_told_of_it_is_never_reported()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(1, 3, 4);

        Assert.True(pad.ContactUp(1));

        Assert.False(pad.LiftPending);
        Assert.Equal(5, pad.NextFrame(1).Length);
    }

    [Fact]
    public void A_finger_that_no_longer_counts_is_reported_as_not_meant_until_it_has_lifted()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(1, 10, 10);
        pad.ContactDown(2, 20, 20);
        pad.NextFrame(1);

        Assert.True(pad.ContactCancel(1));
        PadValue[] held = pad.NextFrame(2);
        pad.ContactUp(1);
        PadValue[] lift = pad.NextFrame(3);
        PadValue[] after = pad.NextFrame(4);

        Assert.Equal((1, 0), (Value(held, Digitizer, 0x42, 1), Value(held, Digitizer, 0x47, 1)));
        Assert.Equal((1, 1), (Value(held, Digitizer, 0x42, 2), Value(held, Digitizer, 0x47, 2)));
        Assert.Equal((0, 0), (Value(lift, Digitizer, 0x42, 1), Value(lift, Digitizer, 0x47, 1)));
        Assert.Equal(1, Value(after, Digitizer, 0x54, 0));
        Assert.Equal(1, Value(after, Digitizer, 0x47, 1));
        Assert.False(pad.ContactCancel(1));
        Assert.False(pad.ContactCancel(77));
    }

    [Fact]
    public void The_buttons_are_the_second_and_the_third_button()
    {
        var pad = new VirtualTouchpadFrames { LeftButton = true };

        PadValue[] left = pad.NextFrame(1);
        pad.LeftButton = false;
        pad.RightButton = true;
        PadValue[] right = pad.NextFrame(2);

        Assert.Equal((0, 1, 0), (Value(left, Button, 1, 0), Value(left, Button, 2, 0), Value(left, Button, 3, 0)));
        Assert.Equal((0, 0, 1), (Value(right, Button, 1, 0), Value(right, Button, 2, 0), Value(right, Button, 3, 0)));
        Assert.True(pad.AnythingDown);
    }

    [Fact]
    public void A_finger_that_is_not_down_cannot_move_or_lift()
    {
        var pad = new VirtualTouchpadFrames();
        pad.ContactDown(1, 0, 0);

        Assert.False(pad.ContactMove(2, 5, 5));
        Assert.False(pad.ContactUp(2));
        Assert.False(pad.ContactDown(1, 9, 9));
        Assert.Equal(1, pad.ContactCount);
        Assert.Equal(0, Value(pad.NextFrame(1), Desktop, 0x30, 1));
    }

    [Fact]
    public void An_eleventh_finger_is_turned_away()
    {
        var pad = new VirtualTouchpadFrames();
        for (int id = 0; id < VirtualTouchpadFrames.MaxContacts; id++)
        {
            Assert.True(pad.ContactDown(id, id, id));
        }

        Assert.False(pad.ContactDown(99, 1, 1));
        PadValue[] frame = pad.NextFrame(1);

        Assert.Equal(10, Value(frame, Digitizer, 0x54, 0));
        Assert.Equal(5 + (7 * 10), frame.Length);
        Assert.Equal(Enumerable.Range(0, 10), Numbers(frame));
    }

    [Fact]
    public void Releasing_everything_lifts_all_fingers_and_both_buttons_in_one_frame()
    {
        var pad = new VirtualTouchpadFrames { LeftButton = true, RightButton = true };
        pad.ContactDown(1, 1, 1);
        pad.ContactDown(2, 2, 2);
        pad.NextFrame(1);

        pad.ReleaseAll();
        PadValue[] frame = pad.NextFrame(2);

        Assert.False(pad.AnythingDown);
        Assert.Equal(0, Value(frame, Button, 2, 0));
        Assert.Equal(0, Value(frame, Button, 3, 0));
        Assert.Equal(2, Value(frame, Digitizer, 0x54, 0));
        Assert.Equal(0, Value(frame, Digitizer, 0x42, 1));
        Assert.Equal(0, Value(frame, Digitizer, 0x42, 2));
        Assert.Equal(5, pad.NextFrame(3).Length);
    }

    [Fact]
    public void Time_never_stands_still_or_runs_backwards()
    {
        var pad = new VirtualTouchpadFrames();

        int[] times = [.. new long[] { 100, 100, 90, 95, 250, 250 }.Select(time => Value(pad.NextFrame(time), Digitizer, 0x56, 0))];

        Assert.Equal([100, 101, 102, 107, 262, 263], times);
    }

    [Fact]
    public void Frames_after_one_that_came_too_early_keep_their_distance_in_time()
    {
        // A frame timed "now" went out before three frames the screen measured earlier, 82 units apart.
        var pad = new VirtualTouchpadFrames();
        pad.NextFrame(1000);
        pad.NextFrame(1500);

        int[] times = [.. new long[] { 1082, 1164, 1246 }.Select(time => Value(pad.NextFrame(time), Digitizer, 0x56, 0))];

        Assert.Equal([1501, 1583, 1665], times);
    }

    [Fact]
    public void Two_frames_of_the_same_moment_do_not_bring_the_next_one_closer()
    {
        var pad = new VirtualTouchpadFrames();
        pad.NextFrame(1000);
        pad.NextFrame(1082);
        pad.NextFrame(1082);

        Assert.Equal(1083 + 82, Value(pad.NextFrame(1164), Digitizer, 0x56, 0));
    }

    [Fact]
    public void The_scan_time_wraps_at_sixteen_bits()
    {
        var pad = new VirtualTouchpadFrames();

        Assert.Equal(65535, Value(pad.NextFrame(65535), Digitizer, 0x56, 0));
        Assert.Equal(0, Value(pad.NextFrame(65536), Digitizer, 0x56, 0));
        Assert.Equal(4464, Value(pad.NextFrame(70000), Digitizer, 0x56, 0));
        Assert.Equal(0xFFFF, Value(new VirtualTouchpadFrames().NextFrame(-1), Digitizer, 0x56, 0));
    }

    [Fact]
    public void After_a_reset_nothing_is_down_and_time_starts_afresh()
    {
        var pad = new VirtualTouchpadFrames { LeftButton = true };
        pad.ContactDown(1, 1, 1);
        pad.NextFrame(5000);

        pad.Reset();
        PadValue[] frame = pad.NextFrame(10);

        Assert.False(pad.AnythingDown);
        Assert.Equal(5, frame.Length);
        Assert.Equal(10, Value(frame, Digitizer, 0x56, 0));
    }

    private static int Value(PadValue[] frame, int page, int usage, int collection) =>
        frame.Single(value => value.UsagePage == page && value.Usage == usage && value.Collection == collection).Value;

    private static IEnumerable<int> Numbers(PadValue[] frame) =>
        frame.Where(value => value.UsagePage == Digitizer && value.Usage == 0x51).Select(value => value.Value);
}
