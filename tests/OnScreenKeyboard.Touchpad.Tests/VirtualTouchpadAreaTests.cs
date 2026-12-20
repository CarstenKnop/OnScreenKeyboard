namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>Where a finger on the screen is on the virtual touchpad, and how large that touchpad claims to be.</summary>
public class VirtualTouchpadAreaTests
{
    [Fact]
    public void The_touchpad_reaches_one_pad_size_beyond_the_drawn_pad_on_every_side()
    {
        VirtualTouchpadArea area = VirtualTouchpadArea.Around(3000, 1600, 600, 400);

        Assert.Equal(new VirtualTouchpadArea(2400, 1200, 1800, 1200), area);
    }

    [Fact]
    public void A_finger_on_the_drawn_pad_is_in_the_middle_third()
    {
        VirtualTouchpadArea area = VirtualTouchpadArea.Around(3000, 1600, 600, 400);

        Assert.Equal((600, 400), (area.X(3000), area.Y(1600)));
        Assert.Equal((900, 600), (area.X(3300), area.Y(1800)));
        Assert.Equal((1200, 800), (area.X(3600), area.Y(2000)));
    }

    [Fact]
    public void One_pixel_is_one_count()
    {
        VirtualTouchpadArea area = VirtualTouchpadArea.Around(100, 100, 500, 500);

        Assert.Equal(1, area.X(201) - area.X(200));
        Assert.Equal(7, area.Y(160) - area.Y(153));
        Assert.Equal(area.X(120), area.X(120.4));
        Assert.Equal(area.X(121), area.X(120.6));
    }

    [Fact]
    public void A_finger_beyond_the_touchpad_is_at_its_edge()
    {
        VirtualTouchpadArea area = VirtualTouchpadArea.Around(1000, 1000, 100, 100);

        Assert.Equal(0, area.X(-5000));
        Assert.Equal(0, area.Y(899));
        Assert.Equal(300, area.X(1200));
        Assert.Equal(300, area.X(99999));
        Assert.Equal(300, area.Y(double.PositiveInfinity));
        Assert.Equal(0, area.Y(double.NaN));
    }

    [Fact]
    public void A_pad_of_no_size_still_gives_a_touchpad()
    {
        VirtualTouchpadArea area = VirtualTouchpadArea.Around(10, 20, 0, -3);

        Assert.Equal(new VirtualTouchpadArea(9, 19, 3, 3), area);
    }

    [Theory]
    [InlineData(400, 1.0, 1.0, 525)] // Windows' own pad at 100 %
    [InlineData(800, 2.0, 1.0, 525)] // the same pad at 200 %: twice the pixels, the same claim
    [InlineData(600, 1.5, 1.0, 525)]
    [InlineData(1800, 2.0, 1.0, 1181)]
    [InlineData(800, 2.0, 1.6, 840)] // "Fast": a larger claim, a faster pointer
    [InlineData(800, 2.0, 0.6, 315)] // "Slow"
    public void The_claimed_size_is_that_of_Windows_own_pad_times_the_speed(int pixels, double pixelsPerDip, double speed, int expected)
    {
        Assert.Equal(expected, VirtualTouchpadArea.HundredthsOfInch(pixels, pixelsPerDip, speed));
    }

    [Theory]
    [InlineData(400, 0.0, 1.0, 525)] // no scaling known: 100 %
    [InlineData(400, double.NaN, 1.0, 525)]
    [InlineData(400, 1.0, double.NaN, 525)]
    [InlineData(400, 1.0, -2.0, 525)]
    [InlineData(400, 1.0, 100.0, 2100)] // at most four times
    [InlineData(400, 1.0, 0.01, 131)] // at least a quarter
    [InlineData(0, 1.0, 1.0, 1)]
    [InlineData(-50, 2.0, 1.0, 1)]
    public void Nonsense_gives_a_usable_claim(int pixels, double pixelsPerDip, double speed, int expected)
    {
        Assert.Equal(expected, VirtualTouchpadArea.HundredthsOfInch(pixels, pixelsPerDip, speed));
    }
}
