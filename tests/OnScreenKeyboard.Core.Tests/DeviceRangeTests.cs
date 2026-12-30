using OnScreenKeyboard.Core.Input;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="DeviceRange"/>: which values of a pen or touch screen WPF cannot work with.</summary>
public class DeviceRangeTests
{
    [Fact]
    public void A_serial_number_over_the_whole_32_bit_range_breaks_WPF()
    {
        // The pen of a laptop with an AMD Ryzen AI Max+ 395, as Windows reports it.
        Assert.True(DeviceRange.HasNegativeResolution(int.MinValue, int.MaxValue, 0, 65535));
    }

    [Theory]
    [InlineData(0, 17664, 0, 28601)] // pen position
    [InlineData(-9000, 9000, -9000, 9000)] // tilt
    [InlineData(0, 36000, 0, 36000)] // rotation
    [InlineData(1, 65535, 0, 65535)]
    [InlineData(0, 3312, 0, 28601)] // finger position
    [InlineData(0, 255, 0, 255)] // size of the finger
    [InlineData(0, int.MaxValue, 0, 65535)] // the largest size that fits
    public void The_other_values_of_that_laptop_are_fine(int logicalMin, int logicalMax, int physicalMin, int physicalMax)
    {
        Assert.False(DeviceRange.HasNegativeResolution(logicalMin, logicalMax, physicalMin, physicalMax));
    }

    [Theory]
    [InlineData(0, 0)] // no physical size given
    [InlineData(100, 0)]
    [InlineData(int.MinValue, int.MaxValue)] // the physical size does not fit either
    public void Without_a_usable_physical_size_WPF_uses_its_default(int physicalMin, int physicalMax)
    {
        Assert.False(DeviceRange.HasNegativeResolution(int.MinValue, int.MaxValue, physicalMin, physicalMax));
    }
}
