namespace OnScreenKeyboard.Docking;

/// <summary>
/// The screen edge an appbar is anchored to. The values are the <c>ABE_*</c> constants of shellapi.h,
/// so a member can be passed to the shell unchanged.
/// </summary>
internal enum AppBarEdge : uint
{
    /// <summary><c>ABE_TOP</c>: the top edge of the monitor.</summary>
    Top = 1,

    /// <summary><c>ABE_BOTTOM</c>: the bottom edge of the monitor.</summary>
    Bottom = 3,
}
