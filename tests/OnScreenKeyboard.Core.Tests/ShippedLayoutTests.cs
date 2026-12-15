using OnScreenKeyboard.Core.Engine;
using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary>The three layout files the app ships, loaded with <see cref="LayoutLoader"/>.</summary>
public class ShippedLayoutTests
{
    public static TheoryData<string> Ids => ["da-DK", "en-GB", "en-US"];

    public static TheoryData<string, int> KeyCounts => new()
    {
        { "da-DK", 105 },
        { "en-GB", 105 },
        { "en-US", 104 },
    };

    public static TheoryData<string, string, string, string, string, bool, int> Descriptions => new()
    {
        { "da-DK", "Dansk", "DA", "00000406", "iso", true, 0x0406 },
        { "en-GB", "English (UK)", "UK", "00000809", "iso", true, 0x0809 },
        { "en-US", "English (US)", "US", "00000409", "ansi", false, 0x0409 },
    };

    [Fact]
    public void The_layout_folder_holds_the_three_shipped_layouts_sorted_by_id()
    {
        IReadOnlyList<KeyboardLayout> layouts = LayoutLoader.LoadDirectory(ShippedLayouts.Folder);

        Assert.Equal(["da-DK", "en-GB", "en-US"], layouts.Select(l => l.Id));
    }

    [Theory]
    [MemberData(nameof(KeyCounts))]
    public void Each_layout_has_the_expected_number_of_keys(string id, int count)
    {
        Assert.Equal(count, ShippedLayouts.Load(id).Keys.Count);
    }

    [Theory]
    [MemberData(nameof(Descriptions))]
    public void Each_layout_describes_the_Windows_layout_it_mirrors(
        string id, string name, string shortName, string klid, string geometry, bool hasAltGr, int deviceId)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        Assert.Equal(id, layout.Id);
        Assert.Equal(name, layout.Name);
        Assert.Equal(shortName, layout.ShortName);
        Assert.Equal(klid, layout.Klid);
        Assert.Equal(geometry, layout.Geometry);
        Assert.Equal(hasAltGr, layout.HasAltGr);
        Assert.Equal(deviceId, layout.DeviceId);
        Assert.Equal(id, layout.ToString());
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Every_text_key_has_a_label_and_a_shift_legend(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);
        List<KeyDefinition> textKeys = layout.Keys.Where(k => k.Type == KeyType.Char).ToList();

        // ISO keyboards have one text key more than ANSI ones: IntlBackslash, beside the left Shift.
        Assert.Equal(layout.Geometry == "iso" ? 48 : 47, textKeys.Count);
        Assert.All(textKeys, key =>
        {
            Assert.False(string.IsNullOrEmpty(key.Label), $"{key.Id} has no label");
            Assert.False(string.IsNullOrEmpty(key.Shift), $"{key.Id} has no shift legend");
        });
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Every_key_is_listed_once_and_always_part_of_the_keyboard(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        Assert.Equal(layout.Keys.Count, layout.Keys.Select(k => k.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.All(layout.Keys, key => Assert.Equal(KeyCondition.Always, key.When));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Every_key_sends_a_scan_code_of_its_own(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        Assert.All(layout.Keys, key => Assert.InRange(key.ScanCode, (ushort)0x01, (ushort)0x7F));
        Assert.Equal(
            layout.Keys.Count,
            layout.Keys.Select(k => (k.ScanCode, k.Extended, k.VirtualKey)).Distinct().Count());
        Assert.Equal(0x13, layout.Find("Pause")!.VirtualKey);
        Assert.All(layout.Keys.Where(k => k.Id != "Pause"), key => Assert.Equal(0, key.VirtualKey));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Every_key_stays_inside_its_block(string id)
    {
        Assert.All(ShippedLayouts.Load(id).Keys, key =>
        {
            Assert.True(key.X >= 0, $"{key.Id} starts left of its block");
            Assert.True(key.X + key.Width <= LayoutGeometry.WidthOf(key.Block), $"{key.Id} ends right of its block");
            Assert.InRange(key.Row, KeyDefinition.FunctionRow, 4);
            Assert.True(key.Row + key.Height - 1 <= 4, $"{key.Id} reaches below the space row");
        });
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_main_block_rows_0_to_4_are_covered_from_0_to_16_without_gaps_or_overlaps(string id)
    {
        List<KeyDefinition> main = LayoutGeometry.MainKeys(ShippedLayouts.Load(id), navShown: true);

        Assert.Empty(LayoutGeometry.TilingProblems(main, 16, LayoutGeometry.TiledRows));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void No_two_keys_cover_the_same_spot_in_any_block(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        foreach (KeyBlock block in Enum.GetValues<KeyBlock>())
        {
            Assert.Empty(LayoutGeometry.Overlaps(layout.Keys.Where(k => k.Block == block).ToList()));
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Escape_sits_in_the_number_row_so_it_stays_reachable_without_the_function_row(string id)
    {
        KeyDefinition escape = ShippedLayouts.Load(id).Find("Escape")!;

        Assert.Equal(KeyBlock.Main, escape.Block);
        Assert.Equal(0, escape.Row);
        Assert.Equal(0, escape.X);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void The_Enter_key_spans_two_rows_exactly_on_ISO_layouts(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);
        KeyDefinition enter = layout.Find("Enter")!;

        Assert.Equal(layout.Geometry == "iso" ? 2 : 1, enter.Height);
        Assert.Equal(layout.Geometry == "iso", layout.Find("IntlBackslash") is not null);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Modifiers_and_locks_never_repeat_and_only_the_Win_keys_cannot_lock(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);
        string[] neverRepeat = ["Escape", "CapsLock", "NumLock", "ScrollLock", "PrintScreen", "Pause", "ContextMenu"];

        Assert.All(layout.Keys.Where(k => k.Type == KeyType.Modifier), key =>
        {
            Assert.False(key.Repeat, $"{key.Id} repeats");
            Assert.Equal(key.Modifier != ModifierKind.Win, key.Lockable);
        });
        Assert.All(neverRepeat, keyId => Assert.False(layout.Find(keyId)!.Repeat, $"{keyId} repeats"));
        Assert.All(layout.Keys.Where(k => k.Type == KeyType.Char), key => Assert.True(key.Repeat, $"{key.Id} does not repeat"));
        Assert.All(["Backspace", "Space", "Enter", "Delete", "ArrowLeft", "ArrowUp"], keyId => Assert.True(layout.Find(keyId)!.Repeat));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Right_Alt_is_AltGr_exactly_on_layouts_with_AltGr(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        Assert.Equal(layout.HasAltGr ? ModifierKind.AltGr : ModifierKind.Alt, layout.Find("AltRight")!.Modifier);
        Assert.Equal(layout.HasAltGr, layout.Keys.Any(k => k.AltGr is not null));
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void Find_returns_every_key_by_its_exact_id(string id)
    {
        KeyboardLayout layout = ShippedLayouts.Load(id);

        Assert.All(layout.Keys, key => Assert.Same(key, layout.Find(key.Id)));
        Assert.Equal("q", layout.Find("KeyQ")!.Label);
        Assert.Equal("Q", layout.Find("KeyQ")!.Shift);
        Assert.Equal(KeyType.Toggle, layout.Find("CapsLock")!.Type);
        Assert.Null(layout.Find("keyq"));
        Assert.Null(layout.Find("NoSuchKey"));
        Assert.Null(layout.Find(""));
    }

    [Theory]
    [InlineData("en-US", "KeyQ", true)]
    [InlineData("en-US", "Digit1", false)]
    [InlineData("en-US", "Space", false)]
    [InlineData("da-DK", "Semicolon", true)]
    [InlineData("da-DK", "BracketLeft", true)]
    [InlineData("da-DK", "Backquote", false)]
    [InlineData("da-DK", "Equal", false)]
    public void IsLetter_is_true_for_text_keys_whose_shift_level_is_the_capital_letter(string id, string keyId, bool isLetter)
    {
        Assert.Equal(isLetter, ShippedLayouts.Load(id).Find(keyId)!.IsLetter);
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void With_the_engine_every_shipped_modifier_latches_and_only_the_Win_keys_release_on_the_second_tap(string id)
    {
        foreach (KeyDefinition modifier in ShippedLayouts.Load(id).Keys.Where(k => k.Type == KeyType.Modifier))
        {
            var kb = new TestKeyboard();

            kb.Tap(modifier);
            Assert.Equal(ModifierState.Latched, kb.StateOf(modifier));
            kb.Tap(modifier);

            Assert.Equal(modifier.Modifier == ModifierKind.Win ? ModifierState.Up : ModifierState.Locked, kb.StateOf(modifier));
        }
    }

    [Theory]
    [MemberData(nameof(Ids))]
    public void With_the_engine_exactly_the_repeating_keys_of_a_shipped_layout_become_the_repeat_key(string id)
    {
        foreach (KeyDefinition key in ShippedLayouts.Load(id).Keys)
        {
            var kb = new TestKeyboard();

            kb.Press(1, key);

            bool repeats = key.Type != KeyType.Modifier && key.Repeat;
            Assert.Equal(repeats ? key : null, kb.Engine.RepeatKey);
            Assert.Equal(key.Type == KeyType.Modifier ? 0 : 1, kb.Typed.Count);
        }
    }
}
