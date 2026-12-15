namespace OnScreenKeyboard.Docking;

/// <summary>
/// A rectangle in physical screen pixels, in virtual-screen coordinates (the origin is the top-left
/// corner of the primary monitor, so <see cref="X"/> and <see cref="Y"/> can be negative on other monitors).
/// </summary>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
/// <param name="Width">The width in pixels.</param>
/// <param name="Height">The height in pixels.</param>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    /// <summary>The right edge (exclusive): <see cref="X"/> + <see cref="Width"/>.</summary>
    public int Right => X + Width;

    /// <summary>The bottom edge (exclusive): <see cref="Y"/> + <see cref="Height"/>.</summary>
    public int Bottom => Y + Height;

    /// <summary><see langword="true"/> when the rectangle covers no pixels.</summary>
    public bool IsEmpty => Width <= 0 || Height <= 0;
}
