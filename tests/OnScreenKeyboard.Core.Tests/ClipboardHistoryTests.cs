using OnScreenKeyboard.Core.Clipboard;

namespace OnScreenKeyboard.Core.Tests;

/// <summary><see cref="ClipboardHistory"/>: the recent copies, newest first, and the kept ones.</summary>
public class ClipboardHistoryTests
{
    [Fact]
    public void Copies_come_newest_first()
    {
        var history = new ClipboardHistory();
        history.Add("one");
        history.Add("two");
        Assert.Equal(["two", "one"], history.Recent);
    }

    [Fact]
    public void Copying_a_recent_text_again_moves_it_to_the_top()
    {
        var history = new ClipboardHistory();
        history.Add("one");
        history.Add("two");
        Assert.True(history.Add("one"));
        Assert.Equal(["one", "two"], history.Recent);
        Assert.False(history.Add("one"));
    }

    [Fact]
    public void Only_the_newest_ten_recent_texts_stay()
    {
        var history = new ClipboardHistory();
        for (int i = 0; i < 15; i++)
        {
            history.Add($"text {i}");
        }

        Assert.Equal(ClipboardHistory.MaxRecent, history.Recent.Count);
        Assert.Equal("text 14", history.Recent[0]);
        Assert.Equal("text 5", history.Recent[^1]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\r\n\t")]
    public void Empty_or_blank_texts_are_not_remembered(string? text)
    {
        var history = new ClipboardHistory();
        Assert.False(history.Add(text));
        Assert.True(history.IsEmpty);
    }

    [Fact]
    public void A_huge_text_is_not_remembered()
    {
        var history = new ClipboardHistory();
        Assert.False(history.Add(new string('x', ClipboardHistory.MaxLength + 1)));
        Assert.True(history.Add(new string('x', ClipboardHistory.MaxLength)));
    }

    [Fact]
    public void A_kept_text_leaves_the_recent_list_and_stays()
    {
        var history = new ClipboardHistory();
        history.Add("address");
        Assert.True(history.Keep("address"));
        Assert.Empty(history.Recent);
        Assert.Equal(["address"], history.Kept);

        for (int i = 0; i < 20; i++)
        {
            history.Add($"text {i}");
        }

        Assert.Equal(["address"], history.Kept);
    }

    [Fact]
    public void Copying_a_kept_text_again_does_not_put_it_in_the_recent_list()
    {
        var history = new ClipboardHistory();
        history.Add("address");
        history.Keep("address");
        Assert.False(history.Add("address"));
        Assert.Empty(history.Recent);
    }

    [Fact]
    public void The_text_kept_last_comes_first()
    {
        var history = new ClipboardHistory();
        history.Keep("first");
        history.Keep("second");
        Assert.Equal(["second", "first"], history.Kept);
        Assert.False(history.Keep("first"));
    }

    [Fact]
    public void A_text_let_go_goes_back_to_the_top_of_the_recent_list()
    {
        var history = new ClipboardHistory();
        history.Add("one");
        history.Keep("kept");
        Assert.True(history.LetGo("kept"));
        Assert.Empty(history.Kept);
        Assert.Equal(["kept", "one"], history.Recent);
        Assert.False(history.LetGo("kept"));
    }

    [Fact]
    public void No_more_than_fifty_texts_can_be_kept()
    {
        var history = new ClipboardHistory();
        for (int i = 0; i < ClipboardHistory.MaxKept; i++)
        {
            Assert.True(history.Keep($"text {i}"));
        }

        Assert.False(history.Keep("one more"));
        Assert.Equal(ClipboardHistory.MaxKept, history.Kept.Count);
    }

    [Fact]
    public void Remove_forgets_kept_and_recent_texts()
    {
        var history = new ClipboardHistory();
        history.Add("recent");
        history.Keep("kept");
        Assert.True(history.Remove("recent"));
        Assert.True(history.Remove("kept"));
        Assert.False(history.Remove("never there"));
        Assert.True(history.IsEmpty);
    }

    [Fact]
    public void Clearing_the_recent_texts_leaves_the_kept_ones()
    {
        var history = new ClipboardHistory();
        history.Add("recent");
        history.Keep("kept");
        history.ClearRecent();
        Assert.Empty(history.Recent);
        Assert.Equal(["kept"], history.Kept);
    }

    [Fact]
    public void Restoring_drops_blank_and_doubled_texts_and_takes_them_out_of_the_recent_list()
    {
        var history = new ClipboardHistory();
        history.Add("b");
        history.RestoreKept(["a", "", "b", "a", "  "]);
        Assert.Equal(["a", "b"], history.Kept);
        Assert.Empty(history.Recent);
    }

    [Fact]
    public void Changed_is_raised_only_when_something_changed()
    {
        var history = new ClipboardHistory();
        int changes = 0;
        history.Changed += () => changes++;
        history.Add("one");
        history.Add("one");
        history.Add(" ");
        history.Keep("one");
        history.Keep("one");
        history.ClearRecent();
        Assert.Equal(2, changes);
    }

    [Theory]
    [InlineData("  hello  ", "hello")]
    [InlineData("a   b\tc", "a b c")]
    [InlineData("line one\r\nline two", "line one ↵ line two")]
    [InlineData("a \n\n  b", "a ↵ b")]
    public void The_preview_is_one_short_line(string text, string preview) =>
        Assert.Equal(preview, ClipboardHistory.Preview(text));

    [Fact]
    public void A_long_preview_is_cut_with_an_ellipsis()
    {
        string preview = ClipboardHistory.Preview(new string('x', 500), 20);
        Assert.Equal(new string('x', 20) + "…", preview);
    }
}
