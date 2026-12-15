namespace OnScreenKeyboard.Docking;

/// <summary>
/// Where a keyboard across the bottom of a monitor goes, and how much of it to reserve (see
/// <see cref="TaskbarCover.Place"/> and <see cref="TaskbarCover.Docked"/>). All rectangles are physical screen pixels.
/// </summary>
/// <param name="Window">
/// The window's rectangle. From <see cref="TaskbarCover.Place"/>: where it lies on top of the screen ("On top",
/// and "Push up" before it is docked or when it cannot dock). From <see cref="TaskbarCover.Docked"/>: where it
/// goes over the strip the shell granted.
/// </param>
/// <param name="ReserveHeight">
/// "Push up" only: the height of the strip, which is the part of the keyboard above the taskbar it covers (the
/// whole keyboard when it covers none). The dock works that out itself while it asks the shell (see
/// <see cref="AppBarDock.ReachBeyondStrip"/>); the owner compares it with the strip the dock holds. 0 when there
/// is nothing to reserve, because the keyboard is not taller than the taskbar it covers. Always 0 for "On top".
/// </param>
/// <param name="Taskbar">The taskbar the keyboard lies over; empty when it covers none.</param>
public readonly record struct BottomLayout(PixelRect Window, int ReserveHeight, PixelRect Taskbar)
{
    /// <summary><see langword="true"/> when the keyboard lies over a taskbar.</summary>
    public bool CoversTaskbar => !Taskbar.IsEmpty;
}
