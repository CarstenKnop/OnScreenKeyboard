using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>The arrangement of the bottom-right corner for when the navigation block is hidden.</summary>
public class CompactArrowsTests
{
    private static readonly string[] WideKeys = ["ShiftRight", "MetaRight", "ContextMenu", "ControlRight"];

    private static readonly string[] CompactKeys = ["ShiftRight", "ArrowUp", "Delete", "ControlRight", "ArrowLeft", "ArrowDown", "ArrowRight"];

    public static TheoryData<string> Ids => ["da-DK", "en-GB", "en-US"];

    public static TheoryData<string> InvolvedKeys =>
        ["ShiftRight", "MetaRight", "ContextMenu", "ControlRight", "ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight", "Delete"];

    [Theory]
    [MemberData(nameof(Ids))]
    public void It_adds_seven_keys_that_are_shown_only_without_the_navigation_block(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        Assert.Equal(layout.Keys.Count + 7, compact.Keys.Count);
        Assert.Equal(CompactKeys, compact.Keys.Where(k => k.When == KeyCondition.NavHidden).Select(k => k.Id));
        Assert.Equal(WideKeys, compact.Keys.Where(k => k.When == KeyCondition.NavShown).Select(k => k.Id));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_wide_right_hand_keys_stay_where_they_were_for_when_the_navigation_block_is_shown(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        foreach (string keyId in WideKeys)
        {
            KeyDefinition original = layout.Find(keyId)!;
            KeyDefinition wide = compact.Keys.Single(k => k.Id == keyId && k.When == KeyCondition.NavShown);
            Assert.Equal((KeyBlock.Main, original.Row, original.X, original.Width, 1.0), (wide.Block, wide.Row, wide.X, wide.Width, wide.Height));
            AssertSendsAndShowsTheSame(original, wide);
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Without_the_navigation_block_row_3_ends_with_a_narrower_Shift_then_Up_and_Delete(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);
        KeyDefinition shift = layout.Find("ShiftRight")!;

        KeyboardLayout compact = CompactArrows.Apply(layout);

        Assert.Equal((3, shift.X, 14 - shift.X), Place(compact, "ShiftRight"));
        Assert.True(14 - shift.X < shift.Width, "the compact Shift must be narrower than the wide one");
        Assert.Equal((3, 14.0, 1.0), Place(compact, "ArrowUp"));
        Assert.Equal((3, 15.0, 1.0), Place(compact, "Delete"));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Without_the_navigation_block_row_4_ends_with_Ctrl_and_the_three_arrows(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);
        double start = layout.Find("MetaRight")!.X;

        KeyboardLayout compact = CompactArrows.Apply(layout);

        Assert.Equal((4, start, 13 - start), Place(compact, "ControlRight"));
        Assert.Equal((4, 13.0, 1.0), Place(compact, "ArrowLeft"));
        Assert.Equal((4, 14.0, 1.0), Place(compact, "ArrowDown"));
        Assert.Equal((4, 15.0, 1.0), Place(compact, "ArrowRight"));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_moved_keys_sit_in_the_main_block_and_send_and_show_the_same_as_the_originals(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        foreach (KeyDefinition moved in compact.Keys.Where(k => k.When == KeyCondition.NavHidden))
        {
            Assert.Equal(KeyBlock.Main, moved.Block);
            Assert.Equal(1, moved.Height);
            AssertSendsAndShowsTheSame(layout.Find(moved.Id)!, moved);
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void All_other_keys_are_kept_as_they_were_and_in_their_order(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        Assert.Equal(
            layout.Keys.Where(k => !WideKeys.Contains(k.Id)),
            compact.Keys.Where(k => k.When == KeyCondition.Always));
        Assert.Equal(layout.Keys.Select(k => k.Id), compact.Keys.Take(layout.Keys.Count).Select(k => k.Id));
        Assert.All(["ArrowUp", "ArrowLeft", "ArrowDown", "ArrowRight", "Delete"], keyId => Assert.Same(layout.Find(keyId), compact.Find(keyId)));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_layout_description_is_kept(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        Assert.Equal(
            (layout.Id, layout.Name, layout.ShortName, layout.Klid, layout.Geometry, layout.HasAltGr, layout.DeviceId),
            (compact.Id, compact.Name, compact.ShortName, compact.Klid, compact.Geometry, compact.HasAltGr, compact.DeviceId));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void With_the_navigation_block_shown_the_main_rows_tile_from_0_to_16(string id)
    {
        KeyboardLayout compact = CompactArrows.Apply(ShippedLayouts.Load(id));

        List<KeyDefinition> main = LayoutGeometry.MainKeys(compact, navShown: true);

        Assert.Empty(LayoutGeometry.TilingProblems(main, 16, LayoutGeometry.TiledRows));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void With_the_navigation_block_hidden_the_main_rows_tile_from_0_to_16(string id)
    {
        KeyboardLayout compact = CompactArrows.Apply(ShippedLayouts.Load(id));

        List<KeyDefinition> main = LayoutGeometry.MainKeys(compact, navShown: false);

        Assert.Empty(LayoutGeometry.TilingProblems(main, 16, LayoutGeometry.TiledRows));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void With_the_navigation_block_shown_the_keyboard_is_the_one_in_the_file(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        Assert.Equal(
            layout.Keys.Select(Describe),
            compact.Keys.Where(k => LayoutGeometry.IsShown(k, navShown: true)).Select(Describe));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void With_the_navigation_block_hidden_every_main_key_is_shown_once_and_the_arrows_and_Delete_join_it(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        KeyboardLayout compact = CompactArrows.Apply(layout);

        List<string> hiddenNav = LayoutGeometry.MainKeys(compact, navShown: false).Select(k => k.Id).ToList();
        IEnumerable<string> expected = layout.Keys
            .Where(k => k.Block == KeyBlock.Main && k.Id is not ("MetaRight" or "ContextMenu"))
            .Select(k => k.Id)
            .Concat(["ArrowUp", "Delete", "ArrowLeft", "ArrowDown", "ArrowRight"]);
        Assert.Equal(expected.Order(StringComparer.Ordinal), hiddenNav.Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Find_returns_the_variant_that_is_listed_first(string id)
    {
        KeyboardLayout compact = CompactArrows.Apply(ShippedLayouts.Load(id));

        KeyDefinition shift = compact.Find("ShiftRight")!;
        Assert.Equal(KeyCondition.NavShown, shift.When);
        Assert.Equal(3.75, shift.Width);

        KeyDefinition up = compact.Find("ArrowUp")!;
        Assert.Equal(KeyCondition.Always, up.When);
        Assert.Equal(KeyBlock.Nav, up.Block);

        Assert.Equal(2, compact.Keys.Count(k => k.Id == "ShiftRight"));
        Assert.Equal(2, compact.Keys.Count(k => k.Id == "ArrowUp"));
        Assert.Single(compact.Keys, k => k.Id == "MetaRight");
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Applying_it_twice_changes_nothing_more(string id)
    {
        KeyboardLayout once = CompactArrows.Apply(ShippedLayouts.Load(id));

        Assert.Same(once, CompactArrows.Apply(once));
    }

    [Theory]
    [MemberData(nameof(InvolvedKeys))]
    public void A_layout_without_one_of_the_keys_involved_is_returned_unchanged(string missing)
    {
        KeyboardLayout layout = Changed(ShippedLayouts.Load("en-US"), keys => keys.Where(k => k.Id != missing));

        Assert.Same(layout, CompactArrows.Apply(layout));
    }

    [Fact]
    public void A_layout_that_already_has_conditional_keys_is_returned_unchanged()
    {
        KeyboardLayout layout = Changed(
            ShippedLayouts.Load("en-US"),
            keys => keys.Select(k => k.Id == "Pause" ? k.MovedTo(KeyCondition.NavShown, k.Block, k.Row, k.X, k.Width) : k));

        Assert.Same(layout, CompactArrows.Apply(layout));
    }

    [Fact]
    public void A_layout_whose_arrows_are_not_in_the_navigation_block_is_returned_unchanged()
    {
        KeyboardLayout layout = Changed(
            ShippedLayouts.Load("en-US"),
            keys => keys.Select(k => k.Id == "ArrowUp" ? k.MovedTo(KeyCondition.Always, KeyBlock.Main, 3, 14, 1) : k));

        Assert.Same(layout, CompactArrows.Apply(layout));
    }

    [Fact]
    public void A_layout_whose_right_Shift_leaves_no_room_for_a_Shift_of_one_unit_is_returned_unchanged()
    {
        KeyboardLayout layout = Changed(
            ShippedLayouts.Load("en-US"),
            keys => keys.Select(k => k.Id == "ShiftRight" ? k.MovedTo(KeyCondition.Always, KeyBlock.Main, 3, 13.25, 2.75) : k));

        Assert.Same(layout, CompactArrows.Apply(layout));
    }

    [Fact]
    public void A_layout_with_less_than_one_unit_for_Ctrl_beside_the_arrows_is_returned_unchanged()
    {
        KeyboardLayout layout = Changed(
            ShippedLayouts.Load("en-US"),
            keys => keys.Select(k => k.Id switch
            {
                "MetaRight" => k.MovedTo(KeyCondition.Always, KeyBlock.Main, 4, 12.5, 1),
                "ContextMenu" => k.MovedTo(KeyCondition.Always, KeyBlock.Main, 4, 13.5, 1),
                "ControlRight" => k.MovedTo(KeyCondition.Always, KeyBlock.Main, 4, 14.5, 1.5),
                _ => k,
            }));

        Assert.Same(layout, CompactArrows.Apply(layout));
    }

    [Fact]
    public void Null_is_rejected()
    {
        Assert.Throws<ArgumentNullException>(() => CompactArrows.Apply(null!));
    }

    [Fact]
    public void The_tiling_check_notices_a_gap_an_overlap_and_a_short_row()
    {
        KeyboardLayout layout = ShippedLayouts.Load("en-US");
        List<KeyDefinition> withGap = LayoutGeometry.MainKeys(Changed(layout, keys => keys.Where(k => k.Id != "KeyQ")), navShown: true);
        List<KeyDefinition> withOverlap = LayoutGeometry.MainKeys(
            Changed(layout, keys => keys.Select(k => k.Id == "KeyQ" ? k.MovedTo(KeyCondition.Always, KeyBlock.Main, 1, 1.5, 1.5) : k)),
            navShown: true);
        List<KeyDefinition> shortRow = LayoutGeometry.MainKeys(Changed(layout, keys => keys.Where(k => k.Id != "Backspace")), navShown: true);

        Assert.Equal(["row 1: gap of 1 between Tab and KeyW"], LayoutGeometry.TilingProblems(withGap, 16, [1]));
        Assert.Equal(["row 1: KeyW overlaps KeyQ by 0.5"], LayoutGeometry.TilingProblems(withOverlap, 16, [1]));
        Assert.Equal(["row 0: the keys end at 14, not at 16"], LayoutGeometry.TilingProblems(shortRow, 16, [0]));
        Assert.Equal(["row 1: KeyW overlaps KeyQ"], LayoutGeometry.Overlaps(withOverlap));
    }

    private static (int Row, double X, double Width) Place(KeyboardLayout layout, string id)
    {
        KeyDefinition key = layout.Keys.Single(k => k.Id == id && k.When == KeyCondition.NavHidden);
        return (key.Row, key.X, key.Width);
    }

    private static void AssertSendsAndShowsTheSame(KeyDefinition expected, KeyDefinition actual)
    {
        Assert.Equal(
            (expected.Id, expected.ScanCode, expected.Extended, expected.VirtualKey, expected.Type, expected.Modifier, expected.Toggle),
            (actual.Id, actual.ScanCode, actual.Extended, actual.VirtualKey, actual.Type, actual.Modifier, actual.Toggle));
        Assert.Equal(
            (expected.Label, expected.Shift, expected.AltGr, expected.Sub, expected.Dead, expected.Lockable, expected.Repeat),
            (actual.Label, actual.Shift, actual.AltGr, actual.Sub, actual.Dead, actual.Lockable, actual.Repeat));
    }

    private static string Describe(KeyDefinition k) => $"{k.Id} {k.Block} row {k.Row} x {k.X} w {k.Width} h {k.Height}";

    private static KeyboardLayout Changed(KeyboardLayout layout, Func<IEnumerable<KeyDefinition>, IEnumerable<KeyDefinition>> change) =>
        new(layout.Id, layout.Name, layout.ShortName, layout.Klid, layout.Geometry, layout.HasAltGr, change(layout.Keys).ToList());
}
