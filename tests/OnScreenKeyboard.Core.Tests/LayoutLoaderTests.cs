using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using OnScreenKeyboard.Core.Layout;
using static OnScreenKeyboard.Core.Tests.LayoutJson;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="LayoutLoader.Parse"/>: schema 1 as described in docs/layout-format.md.</summary>
public class LayoutLoaderTests
{
    [Fact]
    public void A_minimal_layout_gets_defaults_for_everything_it_leaves_out()
    {
        KeyboardLayout layout = Parse(WithKeys(new JsonObject { ["id"] = "KeyA", ["scan"] = "0x1E", ["row"] = 2, ["x"] = 1.75 }));

        Assert.Equal("xx-XX", layout.Id);
        Assert.Equal("xx-XX", layout.Name);
        Assert.Equal("XX", layout.ShortName);
        Assert.Equal("00000409", layout.Klid);
        Assert.Equal("iso", layout.Geometry);
        Assert.False(layout.HasAltGr);

        KeyDefinition key = Assert.Single(layout.Keys);
        Assert.Equal("KeyA", key.Id);
        Assert.Equal(0x1E, key.ScanCode);
        Assert.False(key.Extended);
        Assert.Equal(0, key.VirtualKey);
        Assert.Equal(KeyBlock.Main, key.Block);
        Assert.Equal(KeyCondition.Always, key.When);
        Assert.Equal(2, key.Row);
        Assert.Equal(1.75, key.X);
        Assert.Equal(1, key.Width);
        Assert.Equal(1, key.Height);
        Assert.Equal(KeyType.Char, key.Type);
        Assert.Equal("", key.Label);
        Assert.Null(key.Shift);
        Assert.Null(key.AltGr);
        Assert.Null(key.Sub);
        Assert.Equal(DeadLevels.None, key.Dead);
        Assert.Equal(ModifierKind.None, key.Modifier);
        Assert.Equal(ToggleKind.None, key.Toggle);
        Assert.True(key.Lockable);
        Assert.True(key.Repeat);
    }

    [Fact]
    public void The_top_level_fields_are_read()
    {
        JsonObject root = Minimal()
            .With("name", "\"Dansk\"")
            .With("shortName", "\"DA\"")
            .With("klid", "\"0000040a\"")
            .With("geometry", "\"ansi\"")
            .With("hasAltGr", "true");

        KeyboardLayout layout = Parse(root);

        Assert.Equal("Dansk", layout.Name);
        Assert.Equal("DA", layout.ShortName);
        Assert.Equal("0000040A", layout.Klid);
        Assert.Equal(0x040A, layout.DeviceId);
        Assert.Equal("ansi", layout.Geometry);
        Assert.True(layout.HasAltGr);
    }

    [Fact]
    public void Every_field_of_a_key_is_read()
    {
        var json = new JsonObject
        {
            ["id"] = "Equal",
            ["scan"] = "0x0d",
            ["ext"] = true,
            ["vk"] = "0x13",
            ["block"] = "numpad",
            ["when"] = "no-nav",
            ["row"] = 1,
            ["x"] = 13.75,
            ["w"] = 2.25,
            ["h"] = 2,
            ["type"] = "char",
            ["label"] = "´",
            ["shift"] = "`",
            ["altgr"] = "|",
            ["sub"] = "Del",
            ["dead"] = new JsonArray("label", "shift", "altgr"),
            ["lockable"] = false,
            ["repeat"] = false,
        };

        KeyDefinition key = Assert.Single(Parse(WithKeys(json)).Keys);

        Assert.Equal("Equal", key.Id);
        Assert.Equal(0x0D, key.ScanCode);
        Assert.True(key.Extended);
        Assert.Equal(0x13, key.VirtualKey);
        Assert.Equal(KeyBlock.Numpad, key.Block);
        Assert.Equal(KeyCondition.NavHidden, key.When);
        Assert.Equal(1, key.Row);
        Assert.Equal(13.75, key.X);
        Assert.Equal(2.25, key.Width);
        Assert.Equal(2, key.Height);
        Assert.Equal(KeyType.Char, key.Type);
        Assert.Equal("´", key.Label);
        Assert.Equal("`", key.Shift);
        Assert.Equal("|", key.AltGr);
        Assert.Equal("Del", key.Sub);
        Assert.Equal(DeadLevels.Label | DeadLevels.Shift | DeadLevels.AltGr, key.Dead);
        Assert.False(key.Lockable);
        Assert.False(key.Repeat);
    }

    [Theory]
    [InlineData(null, KeyType.Char)]
    [InlineData("char", KeyType.Char)]
    [InlineData("key", KeyType.Key)]
    public void Key_types_are_read(string? type, KeyType expected)
    {
        Assert.Equal(expected, Assert.Single(Parse(WithKeys(TextKey().With("type", Quoted(type)))).Keys).Type);
    }

    [Theory]
    [InlineData("shift", ModifierKind.Shift)]
    [InlineData("ctrl", ModifierKind.Ctrl)]
    [InlineData("alt", ModifierKind.Alt)]
    [InlineData("altgr", ModifierKind.AltGr)]
    [InlineData("win", ModifierKind.Win)]
    public void Modifier_kinds_are_read(string modifier, ModifierKind expected)
    {
        KeyDefinition key = Assert.Single(Parse(WithKeys(ModifierKey().With("modifier", Quoted(modifier)))).Keys);

        Assert.Equal(KeyType.Modifier, key.Type);
        Assert.Equal(expected, key.Modifier);
    }

    [Theory]
    [InlineData("caps", ToggleKind.Caps)]
    [InlineData("num", ToggleKind.Num)]
    [InlineData("scroll", ToggleKind.Scroll)]
    public void Toggle_kinds_are_read(string toggle, ToggleKind expected)
    {
        KeyDefinition key = Assert.Single(Parse(WithKeys(ToggleKey().With("toggle", Quoted(toggle)))).Keys);

        Assert.Equal(KeyType.Toggle, key.Type);
        Assert.Equal(expected, key.Toggle);
    }

    [Theory]
    [InlineData(null, KeyBlock.Main)]
    [InlineData("main", KeyBlock.Main)]
    [InlineData("nav", KeyBlock.Nav)]
    [InlineData("numpad", KeyBlock.Numpad)]
    public void Blocks_are_read(string? block, KeyBlock expected)
    {
        Assert.Equal(expected, Assert.Single(Parse(WithKeys(TextKey().With("block", Quoted(block)))).Keys).Block);
    }

    [Theory]
    [InlineData(null, KeyCondition.Always)]
    [InlineData("always", KeyCondition.Always)]
    [InlineData("nav", KeyCondition.NavShown)]
    [InlineData("no-nav", KeyCondition.NavHidden)]
    public void When_conditions_are_read(string? when, KeyCondition expected)
    {
        Assert.Equal(expected, Assert.Single(Parse(WithKeys(TextKey().With("when", Quoted(when)))).Keys).When);
    }

    [Theory]
    [InlineData("0x1E", 0x1E)]
    [InlineData("0x1e", 0x1E)]
    [InlineData("0x01", 0x01)]
    [InlineData("0x7F", 0x7F)]
    public void Scan_codes_are_hex_strings_from_0x01_to_0x7F(string scan, int expected)
    {
        Assert.Equal(expected, Assert.Single(Parse(WithKeys(TextKey().With("scan", Quoted(scan)))).Keys).ScanCode);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Rows_from_the_function_row_to_the_space_row_are_accepted(int row)
    {
        Assert.Equal(row, Assert.Single(Parse(WithKeys(TextKey().With("row", row.ToString(CultureInfo.InvariantCulture)))).Keys).Row);
    }

    [Theory]
    [InlineData("char", null, true)]
    [InlineData("key", null, true)]
    [InlineData("modifier", null, false)]
    [InlineData("toggle", null, false)]
    [InlineData("char", "false", false)]
    [InlineData("key", "false", false)]
    [InlineData("modifier", "true", true)]
    public void Text_keys_and_other_keys_repeat_unless_told_not_to_and_modifiers_and_toggles_do_not(string type, string? repeat, bool expected)
    {
        JsonObject key = type switch
        {
            "modifier" => ModifierKey(),
            "toggle" => ToggleKey(),
            _ => TextKey().With("type", Quoted(type)),
        };

        Assert.Equal(expected, Assert.Single(Parse(WithKeys(key.With("repeat", repeat))).Keys).Repeat);
    }

    [Fact]
    public void A_Win_key_marked_not_lockable_is_not_lockable()
    {
        KeyDefinition win = Assert.Single(Parse(WithKeys(ModifierKey().With("modifier", "\"win\"").With("lockable", "false"))).Keys);

        Assert.False(win.Lockable);
    }

    [Theory]
    [InlineData("shift", null, false)]
    [InlineData("altgr", null, true)]
    [InlineData("altgr", "false", false)]
    [InlineData("alt", "true", true)]
    public void HasAltGr_defaults_to_whether_a_key_is_the_AltGr_modifier(string rightAlt, string? hasAltGr, bool expected)
    {
        JsonObject root = WithKeys(TextKey(), ModifierKey().With("id", "\"AltRight\"").With("modifier", Quoted(rightAlt)))
            .With("hasAltGr", hasAltGr);

        Assert.Equal(expected, Parse(root).HasAltGr);
    }

    [Theory]
    [InlineData("nav", "no-nav")]
    [InlineData("no-nav", "nav")]
    public void A_key_id_may_appear_once_with_the_navigation_block_and_once_without(string first, string second)
    {
        JsonObject root = WithKeys(
            TextKey().With("when", Quoted(first)),
            TextKey("KeyB").With("scan", "\"0x30\""),
            TextKey().With("when", Quoted(second)).With("x", "5"));

        KeyboardLayout layout = Parse(root);

        Assert.Equal(["KeyA", "KeyB", "KeyA"], layout.Keys.Select(k => k.Id));
        Assert.Equal(first == "nav" ? KeyCondition.NavShown : KeyCondition.NavHidden, layout.Keys[0].When);
        Assert.Equal(second == "nav" ? KeyCondition.NavShown : KeyCondition.NavHidden, layout.Keys[2].When);
        Assert.Same(layout.Keys[0], layout.Find("KeyA"));
        Assert.Same(layout.Keys[1], layout.Find("KeyB"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("always", null)]
    [InlineData(null, "nav")]
    [InlineData("nav", null)]
    [InlineData(null, "no-nav")]
    [InlineData("no-nav", "always")]
    [InlineData("nav", "nav")]
    [InlineData("no-nav", "no-nav")]
    public void A_key_id_may_not_be_used_twice_for_the_same_condition(string? first, string? second)
    {
        JsonObject root = WithKeys(
            TextKey().With("when", Quoted(first)),
            TextKey().With("when", Quoted(second)).With("x", "5"));

        LayoutFormatException exception = Rejects(root);

        Assert.Equal($"{Source}: key id \"KeyA\" is used twice for the same \"when\" condition", exception.Message);
    }

    [Fact]
    public void Comments_and_trailing_commas_are_allowed()
    {
        const string Json = """
            {
              // Written by hand.
              "schema": 1,
              "id": "xx-XX",
              "klid": "00000409", /* US */
              "keys": [
                { "id": "KeyA", "scan": "0x1E", "row": 2, "x": 1.75, },
              ],
            }
            """;

        KeyboardLayout layout = LayoutLoader.Parse(Json, Source);

        Assert.Equal("KeyA", Assert.Single(layout.Keys).Id);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("{ \"schema\": 1,, }")]
    [InlineData("{ \"schema\": 1 } trailing")]
    [InlineData("{ 'schema': 1 }")]
    public void Text_that_is_not_JSON_is_rejected_with_the_parser_message(string json)
    {
        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => LayoutLoader.Parse(json, Source));

        Assert.StartsWith($"{Source}: not valid JSON (", exception.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<JsonException>(exception.InnerException);
    }

    [Fact]
    public void JSON_nested_deeper_than_the_parser_allows_is_rejected()
    {
        string json = new string('[', 200) + new string(']', 200);

        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => LayoutLoader.Parse(json, Source));

        Assert.StartsWith($"{Source}: not valid JSON (", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{ \"schema\": 1 }]")]
    [InlineData("null")]
    [InlineData("42")]
    [InlineData("\"layout\"")]
    public void JSON_that_is_not_one_object_is_rejected(string json)
    {
        LayoutFormatException exception = Assert.Throws<LayoutFormatException>(() => LayoutLoader.Parse(json, Source));

        Assert.Equal($"{Source}: the file must contain one JSON object", exception.Message);
    }

    [Theory]
    [InlineData("schema", null, "\"schema\" must be 1")]
    [InlineData("schema", "2", "\"schema\" must be 1")]
    [InlineData("schema", "0", "\"schema\" must be 1")]
    [InlineData("schema", "\"1\"", "\"schema\" must be 1")]
    [InlineData("schema", "null", "\"schema\" must be 1")]
    [InlineData("schema", "1.5", "\"schema\" must be 1")]
    [InlineData("schema", "1.0", "\"schema\" must be 1")]
    [InlineData("schema", "4294967297", "\"schema\" must be 1")]
    [InlineData("id", null, "\"id\" is missing or empty")]
    [InlineData("id", "\"\"", "\"id\" is missing or empty")]
    [InlineData("id", "null", "\"id\" is missing or empty")]
    [InlineData("id", "7", "\"id\"")]
    [InlineData("klid", null, "\"klid\" is missing or empty")]
    [InlineData("klid", "\"0409\"", "\"klid\" must be 8 hex digits")]
    [InlineData("klid", "\"000004090\"", "\"klid\" must be 8 hex digits")]
    [InlineData("klid", "\"0000040G\"", "\"klid\" must be 8 hex digits")]
    [InlineData("klid", "\"0x000409\"", "\"klid\" must be 8 hex digits")]
    [InlineData("klid", "\" 0000409\"", "\"klid\" must be 8 hex digits")]
    [InlineData("klid", "\"0000409 \"", "\"klid\" must be 8 hex digits")]
    [InlineData("klid", "1033", "\"klid\"")]
    [InlineData("keys", null, "\"keys\" must be an array")]
    [InlineData("keys", "{}", "\"keys\" must be an array")]
    [InlineData("keys", "\"KeyA\"", "\"keys\" must be an array")]
    [InlineData("keys", "[]", "the layout has no keys")]
    [InlineData("keys", "[1]", "every entry of \"keys\" must be an object")]
    [InlineData("keys", "[null]", "every entry of \"keys\" must be an object")]
    [InlineData("keys", "[[]]", "every entry of \"keys\" must be an object")]
    [InlineData("name", "5", "\"name\" must be a string")]
    [InlineData("shortName", "true", "\"shortName\" must be a string")]
    [InlineData("geometry", "[\"iso\"]", "\"geometry\" must be a string")]
    [InlineData("hasAltGr", "\"true\"", "\"hasAltGr\" must be true or false")]
    [InlineData("hasAltGr", "1", "\"hasAltGr\" must be true or false")]
    public void A_bad_top_level_field_is_rejected_with_a_message_naming_the_file_and_the_field(string field, string? json, string expected)
    {
        LayoutFormatException exception = Rejects(Minimal().With(field, json));

        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("scan", null, "\"scan\" is missing")]
    [InlineData("scan", "\"0x00\"", "\"scan\" must be between 0x01 and 0x7F")]
    [InlineData("scan", "\"0x80\"", "\"scan\" must be between 0x01 and 0x7F")]
    [InlineData("scan", "\"0x1E1E\"", "\"scan\" must be between 0x01 and 0x7F")]
    [InlineData("scan", "\"0x10000\"", "\"scan\" must be a hex string")]
    [InlineData("scan", "\"zz\"", "\"scan\" must be a hex string")]
    [InlineData("scan", "\"0x\"", "\"scan\" must be a hex string")]
    [InlineData("scan", "\"\"", "\"scan\" must be a hex string")]
    [InlineData("scan", "\"-0x1E\"", "\"scan\" must be a hex string")]
    [InlineData("scan", "30", "\"scan\" must be a")]
    [InlineData("vk", "\"0xZZ\"", "\"vk\" must be a hex string")]
    [InlineData("vk", "19", "\"vk\" must be a")]
    [InlineData("ext", "\"true\"", "\"ext\" must be true or false")]
    [InlineData("ext", "1", "\"ext\" must be true or false")]
    [InlineData("block", "\"keypad\"", "unknown block \"keypad\"")]
    [InlineData("block", "2", "\"block\" must be a string")]
    [InlineData("when", "\"sometimes\"", "unknown \"when\" value \"sometimes\"")]
    [InlineData("when", "\"Nav\"", "unknown \"when\" value \"Nav\"")]
    [InlineData("when", "true", "\"when\" must be a string")]
    [InlineData("row", null, "\"row\" must be a whole number")]
    [InlineData("row", "1.5", "\"row\" must be a whole number")]
    [InlineData("row", "\"1\"", "\"row\" must be a whole number")]
    [InlineData("row", "-2", "\"row\" must be between -1 and 4")]
    [InlineData("row", "5", "\"row\" must be between -1 and 4")]
    [InlineData("x", null, "\"x\" is missing")]
    [InlineData("x", "\"0\"", "\"x\" must be a number")]
    [InlineData("x", "null", "\"x\" must be a number")]
    [InlineData("x", "1e400", "\"x\" must be a number")]
    [InlineData("w", "0", "\"w\" and \"h\" must be greater than 0")]
    [InlineData("w", "-1", "\"w\" and \"h\" must be greater than 0")]
    [InlineData("w", "\"2\"", "\"w\" must be a number")]
    [InlineData("w", "1e400", "\"w\" must be a number")]
    [InlineData("h", "0", "\"w\" and \"h\" must be greater than 0")]
    [InlineData("h", "-0.5", "\"w\" and \"h\" must be greater than 0")]
    [InlineData("h", "-1e400", "\"h\" must be a number")]
    [InlineData("type", "\"button\"", "unknown type \"button\"")]
    [InlineData("type", "\"Char\"", "unknown type \"Char\"")]
    [InlineData("type", "3", "\"type\" must be a string")]
    [InlineData("label", "5", "\"label\" must be a string")]
    [InlineData("shift", "[\"A\"]", "\"shift\" must be a string")]
    [InlineData("altgr", "{}", "\"altgr\" must be a string")]
    [InlineData("sub", "false", "\"sub\" must be a string")]
    [InlineData("dead", "\"label\"", "\"dead\" must be an array of level names")]
    [InlineData("dead", "[\"grave\"]", "unknown dead level \"grave\"")]
    [InlineData("dead", "[1]", "\"dead\" entries must be strings")]
    [InlineData("dead", "[true]", "\"dead\" entries must be strings")]
    [InlineData("dead", "[null]", "\"dead\" entries must be strings")]
    [InlineData("lockable", "\"false\"", "\"lockable\" must be true or false")]
    [InlineData("repeat", "0", "\"repeat\" must be true or false")]
    public void A_bad_key_field_is_rejected_with_a_message_naming_the_file_the_key_and_the_field(string field, string? json, string expected)
    {
        LayoutFormatException exception = Rejects(WithKeys(TextKey().With(field, json)));

        Assert.StartsWith($"{Source}: key \"KeyA\": ", exception.Message, StringComparison.Ordinal);
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("\"\"")]
    [InlineData("null")]
    [InlineData("12")]
    public void A_key_without_a_usable_id_is_rejected(string? json)
    {
        LayoutFormatException exception = Rejects(WithKeys(TextKey(), TextKey("KeyB").With("id", json)));

        Assert.Contains("\"id\"", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "a modifier key needs \"modifier\"")]
    [InlineData("\"hyper\"", "unknown modifier \"hyper\"")]
    [InlineData("\"Shift\"", "unknown modifier \"Shift\"")]
    [InlineData("1", "\"modifier\" must be a string")]
    public void A_modifier_key_needs_a_known_modifier(string? json, string expected)
    {
        LayoutFormatException exception = Rejects(WithKeys(ModifierKey().With("modifier", json)));

        Assert.StartsWith($"{Source}: key \"ShiftLeft\": ", exception.Message, StringComparison.Ordinal);
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "a toggle key needs \"toggle\"")]
    [InlineData("\"compose\"", "unknown toggle \"compose\"")]
    [InlineData("[]", "\"toggle\" must be a string")]
    public void A_toggle_key_needs_a_known_toggle(string? json, string expected)
    {
        LayoutFormatException exception = Rejects(WithKeys(ToggleKey().With("toggle", json)));

        Assert.StartsWith($"{Source}: key \"CapsLock\": ", exception.Message, StringComparison.Ordinal);
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_bad_key_after_good_ones_is_named_in_the_message()
    {
        JsonObject root = WithKeys(TextKey(), TextKey("KeyB").With("scan", "\"0x30\""), TextKey("KeyC").With("type", "\"knob\""));

        LayoutFormatException exception = Rejects(root);

        Assert.Equal($"{Source}: key \"KeyC\": unknown type \"knob\"", exception.Message);
    }
}
