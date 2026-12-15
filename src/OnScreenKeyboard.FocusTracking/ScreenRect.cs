namespace OnScreenKeyboard.FocusTracking;

/// <summary>A rectangle on the virtual screen, in physical pixels.</summary>
/// <param name="X">Left edge.</param>
/// <param name="Y">Top edge.</param>
/// <param name="Width">Width in physical pixels.</param>
/// <param name="Height">Height in physical pixels.</param>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    /// <summary>The right edge (exclusive).</summary>
    public int Right => X + Width;

    /// <summary>The bottom edge (exclusive).</summary>
    public int Bottom => Y + Height;

    /// <summary>True when the rectangle has no area.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>Tests whether a point lies inside the rectangle grown by <paramref name="margin"/> pixels on every side.</summary>
    /// <param name="x">Horizontal position in physical pixels.</param>
    /// <param name="y">Vertical position in physical pixels.</param>
    /// <param name="margin">Extra pixels accepted around the rectangle.</param>
    public bool Contains(int x, int y, int margin = 0) =>
        x >= X - margin && x < Right + margin && y >= Y - margin && y < Bottom + margin;
}
