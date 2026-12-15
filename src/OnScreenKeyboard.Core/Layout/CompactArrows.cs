namespace OnScreenKeyboard.Core.Layout;

/// <summary>
/// Gives a layout a second arrangement of its bottom-right corner for when the navigation block is
/// hidden: the arrow keys and Delete move into the main block, the way the Windows touch keyboard
/// has them. The layout files stay plain; the variant is derived here, so it works for any
/// layout the generator produces.
/// </summary>
/// <remarks>
/// With the navigation block hidden:
/// <code>
/// row 3:  ... [ Shift      ] [ ↑ ] [Del]
/// row 4:  ... [AltGr] [Ctrl] [ ← ] [ ↓ ] [ → ]
/// </code>
/// With it shown the rows are as in the file (wide right Shift, right Win, Menu, right Ctrl).
/// </remarks>
public static class CompactArrows
{
    private const double MainUnits = 16;

    /// <summary>
    /// Returns the layout with the extra arrangement, or the layout unchanged when it lacks one of
    /// the keys involved.
    /// </summary>
    public static KeyboardLayout Apply(KeyboardLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        KeyDefinition? shift = Main(layout, "ShiftRight");
        KeyDefinition? win = Main(layout, "MetaRight");
        KeyDefinition? menu = Main(layout, "ContextMenu");
        KeyDefinition? ctrl = Main(layout, "ControlRight");
        KeyDefinition? up = Nav(layout, "ArrowUp");
        KeyDefinition? left = Nav(layout, "ArrowLeft");
        KeyDefinition? down = Nav(layout, "ArrowDown");
        KeyDefinition? right = Nav(layout, "ArrowRight");
        KeyDefinition? delete = Nav(layout, "Delete");

        if (shift is null || win is null || menu is null || ctrl is null
            || up is null || left is null || down is null || right is null || delete is null
            || layout.Keys.Any(k => k.When != KeyCondition.Always))
        {
            return layout;
        }

        // Row with right Shift: the last two units become Up and Delete.
        double shiftWidth = MainUnits - 2 - shift.X;

        // Space row: everything from right Win to the edge becomes Ctrl plus three arrows.
        double start = Math.Min(win.X, Math.Min(menu.X, ctrl.X));
        double ctrlWidth = MainUnits - 3 - start;
        if (shiftWidth < 1 || ctrlWidth < 1)
        {
            return layout;
        }

        var keys = new List<KeyDefinition>(layout.Keys.Count + 7);
        foreach (KeyDefinition key in layout.Keys)
        {
            if (ReferenceEquals(key, shift) || ReferenceEquals(key, win) || ReferenceEquals(key, menu) || ReferenceEquals(key, ctrl))
            {
                keys.Add(key.MovedTo(KeyCondition.NavShown, key.Block, key.Row, key.X, key.Width));
            }
            else
            {
                keys.Add(key);
            }
        }

        const KeyCondition Compact = KeyCondition.NavHidden;
        keys.Add(shift.MovedTo(Compact, KeyBlock.Main, shift.Row, shift.X, shiftWidth));
        keys.Add(up.MovedTo(Compact, KeyBlock.Main, shift.Row, MainUnits - 2, 1));
        keys.Add(delete.MovedTo(Compact, KeyBlock.Main, shift.Row, MainUnits - 1, 1));
        keys.Add(ctrl.MovedTo(Compact, KeyBlock.Main, ctrl.Row, start, ctrlWidth));
        keys.Add(left.MovedTo(Compact, KeyBlock.Main, ctrl.Row, MainUnits - 3, 1));
        keys.Add(down.MovedTo(Compact, KeyBlock.Main, ctrl.Row, MainUnits - 2, 1));
        keys.Add(right.MovedTo(Compact, KeyBlock.Main, ctrl.Row, MainUnits - 1, 1));

        return new KeyboardLayout(layout.Id, layout.Name, layout.ShortName, layout.Klid, layout.Geometry, layout.HasAltGr, keys);
    }

    private static KeyDefinition? Main(KeyboardLayout layout, string id) =>
        layout.Keys.FirstOrDefault(k => k.Id == id && k.Block == KeyBlock.Main && k.Height == 1);

    private static KeyDefinition? Nav(KeyboardLayout layout, string id) =>
        layout.Keys.FirstOrDefault(k => k.Id == id && k.Block == KeyBlock.Nav);
}
