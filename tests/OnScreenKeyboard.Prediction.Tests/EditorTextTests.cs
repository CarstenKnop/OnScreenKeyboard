namespace OnScreenKeyboard.Prediction.Tests;

/// <summary>Words and sentence starts as the text editor sees them. The bar marks the caret.</summary>
public class EditorTextTests
{
    [Theory]
    [InlineData("hej med|", "med")]
    [InlineData("hej m|ed", "m")]
    [InlineData("hej |", "")]
    [InlineData("|", "")]
    [InlineData("don't|", "don't")]
    [InlineData("e-mail|", "e-mail")]
    [InlineData("slut-|", "")]
    [InlineData("(hej|", "hej")]
    public void The_word_before_the_caret(string marked, string expected)
    {
        (string text, int caret) = Split(marked);
        (int start, int length) = EditorText.WordBefore(text, caret);
        Assert.Equal(expected, text.Substring(start, length));
    }

    [Theory]
    [InlineData("hej m|ed dig", "med")]
    [InlineData("hej |med dig", "med")]
    [InlineData("hej med| dig", "med")]
    [InlineData("hej  |  dig", "")]
    public void The_word_around_the_caret(string marked, string expected)
    {
        (string text, int caret) = Split(marked);
        (int start, int length) = EditorText.WordAt(text, caret);
        Assert.Equal(expected, text.Substring(start, length));
    }

    [Theory]
    [InlineData("|", true)]
    [InlineData("Hej. |", true)]
    [InlineData("Hej! |", true)]
    [InlineData("Hej? \"|", true)]
    [InlineData("Hej\n|", true)]
    [InlineData("Hej |", false)]
    [InlineData("Hej, |", false)]
    [InlineData("www.|", false)]
    [InlineData("Det er f.eks. |", false)]
    [InlineData("Vi ses kl. |", false)]
    [InlineData("Den 3. |", false)]
    [InlineData("Tja ... |", false)]
    public void Sentence_starts(string marked, bool expected)
    {
        (string text, int caret) = Split(marked);
        Assert.Equal(expected, EditorText.IsSentenceStart(text, caret));
    }

    [Theory]
    [InlineData("hej", true)]
    [InlineData("Hej", true)]
    [InlineData("NATO", false)]
    [InlineData("iPhone", true)]
    [InlineData("x64", false)]
    public void Plain_words(string word, bool expected) => Assert.Equal(expected, EditorText.IsPlainWord(word, 0, word.Length));

    [Theory]
    [InlineData("skriv til per@example.dk nu", new[] { "skriv", "til", "nu" })]
    [InlineData("se www.example.dk.", new[] { "se" })]
    [InlineData("ja. nej", new[] { "ja", "nej" })]
    [InlineData("ja: nej", new[] { "ja", "nej" })]
    public void Addresses_are_no_words(string text, string[] expected) =>
        Assert.Equal(expected, EditorText.Words(text, 0, text.Length).Where(w => EditorText.IsPlainWord(text, w.Start, w.Length)).Select(w => text.Substring(w.Start, w.Length)));

    private static (string Text, int Caret) Split(string marked)
    {
        int caret = marked.IndexOf('|', StringComparison.Ordinal);
        return (marked.Remove(caret, 1), caret);
    }
}
