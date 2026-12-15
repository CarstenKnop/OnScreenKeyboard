using OnScreenKeyboard.Core.Layout;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="KeyNames"/>: the readable names UI Automation gives the keys of the shipped layouts.</summary>
public class KeyNamesTests
{
    public static TheoryData<string, string, string> Names => new()
    {
        { "da-DK", "KeyQ", "q" },
        { "da-DK", "Semicolon", "\u00e6" },
        { "da-DK", "Enter", "Enter" },
        { "da-DK", "Space", "Space" },
        { "da-DK", "Backspace", "Backspace" },
        { "da-DK", "ShiftLeft", "Shift" },
        { "da-DK", "AltRight", "Alt Gr" },
        { "da-DK", "MetaLeft", "Windows" },
        { "da-DK", "ArrowUp", "Up arrow" },
        { "da-DK", "PageDown", "Page Down" },
        { "da-DK", "Digit1", "1" },
        { "en-US", "KeyA", "a" },
        { "en-US", "Enter", "Enter" },
        { "en-US", "Space", "Space" },
        { "en-US", "Escape", "Escape" },
        { "en-US", "NumLock", "Num Lock" },
        { "en-US", "NumpadEnter", "Enter" },
        { "en-GB", "ArrowLeft", "Left arrow" },
        { "en-GB", "PrintScreen", "Print Screen" },
    };

    [Theory]
    [MemberData(nameof(Names))]
    public void Keys_are_named_by_their_legend_or_by_a_name_of_their_own(string layout, string id, string name)
    {
        KeyDefinition key = ShippedLayouts.Load(layout).Keys.First(k => k.Id == id);

        Assert.Equal(name, KeyNames.Of(key));
    }

    [Theory]
    [MemberData(nameof(ShippedLayoutTests.Ids), MemberType = typeof(ShippedLayoutTests))]
    public void Every_key_of_a_shipped_layout_has_a_readable_name(string layout)
    {
        foreach (KeyDefinition key in CompactArrows.Apply(ShippedLayouts.Load(layout)).Keys)
        {
            string name = KeyNames.Of(key);

            Assert.False(string.IsNullOrWhiteSpace(name), key.Id);
            Assert.DoesNotContain(name, c => char.IsControl(c) || (c >= '\u2190' && c <= '\u21ff'));
        }
    }

    [Theory]
    [InlineData("Backspace", "Backspace")]
    [InlineData("Space", "Space")]
    [InlineData("Enter", "Enter")]
    public void A_key_known_only_by_its_id_is_named_by_its_own_name_or_its_id(string id, string name)
    {
        // The keys beside the emoji picker have an id but no legend of the layout.
        Assert.Equal(name, KeyNames.Of(id, null));
        Assert.Equal(name, KeyNames.Of(id, ""));
    }

    [Fact]
    public void A_name_of_its_own_wins_over_the_legend()
    {
        Assert.Equal("Up arrow", KeyNames.Of("ArrowUp", "\u2191"));
        Assert.Equal("Insert", KeyNames.Of("Insert", "Ins"));
    }
}
