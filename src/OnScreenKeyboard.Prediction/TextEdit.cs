namespace OnScreenKeyboard.Prediction;

/// <summary>The key presses that turn the word being typed into an accepted suggestion.</summary>
/// <param name="Backspaces">Number of characters (UTF-16 code units) to delete before inserting.</param>
/// <param name="Insert">The text to type after the deletions; it always ends with one space.</param>
public readonly record struct TextEdit(int Backspaces, string Insert);
