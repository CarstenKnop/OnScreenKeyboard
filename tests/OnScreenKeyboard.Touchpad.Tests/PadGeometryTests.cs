namespace OnScreenKeyboard.Touchpad.Tests;

/// <summary>Pixels to finger travel, and pixels to the scale of absolute mouse input.</summary>
public class PadGeometryTests
{
    [Theory]
    [InlineData(96, 96, 1.0)] // a desktop monitor at 100 %
    [InlineData(336, 192, 96.0 / 336)] // 13 inches, 3840 pixels wide, shown at 200 %
    [InlineData(0, 192, 0.5)] // the monitor reports no size
    [InlineData(1200, 96, 1.0)] // a made-up size
    [InlineData(20, 96, 1.0)] // a projector
    [InlineData(double.NaN, 144, 96.0 / 144)]
    [InlineData(100, 0, 96.0 / 100)] // no scaling known: 100 %
    public void One_pixel_of_finger_travel_in_units(double physicalDpi, double effectiveDpi, double expected)
    {
        Assert.Equal(expected, PadGeometry.UnitsPerPixel(physicalDpi, effectiveDpi), 9);
    }

    [Theory]
    [InlineData(0, 3840)]
    [InlineData(0, 1920)]
    [InlineData(-1920, 5760)] // a second monitor to the left
    [InlineData(-1080, 3240)]
    [InlineData(0, 1366)]
    [InlineData(0, 7)]
    public void Every_pixel_maps_back_to_itself(int origin, int size)
    {
        for (int pixel = origin; pixel < origin + size; pixel++)
        {
            int scaled = PadGeometry.ToAbsolute(pixel, origin, size);
            Assert.InRange(scaled, 0, 65535);

            // What Windows does with the scaled value.
            long back = origin + ((long)scaled * size / 65536);
            Assert.Equal(pixel, back);
        }
    }

    [Fact]
    public void A_pixel_outside_the_desktop_gives_the_nearest_edge()
    {
        Assert.Equal(PadGeometry.ToAbsolute(0, 0, 3840), PadGeometry.ToAbsolute(-50, 0, 3840));
        Assert.Equal(PadGeometry.ToAbsolute(3839, 0, 3840), PadGeometry.ToAbsolute(9000, 0, 3840));
        Assert.Equal(0, PadGeometry.ToAbsolute(10, 0, 0));
    }
}
