namespace OnScreenKeyboard.Prediction;

/// <summary>Says why a word is being suggested.</summary>
public enum SuggestionKind
{
    /// <summary>A dictionary word that starts with the typed characters.</summary>
    Completion,

    /// <summary>
    /// A word that does not start with the typed characters: either a dictionary word one typing error away,
    /// or (Danish) the word that results from reading <c>ae</c>, <c>oe</c>, <c>aa</c> as <c>æ</c>, <c>ø</c>, <c>å</c>.
    /// </summary>
    Correction,

    /// <summary>A word that starts with the typed characters and was learned from the user during this session.</summary>
    Learned,
}

/// <summary>One word offered to the user.</summary>
/// <param name="Text">The complete word, in the casing it should be inserted with.</param>
/// <param name="Kind">Why the word is suggested.</param>
/// <param name="Score">
/// Relative confidence; higher is better and a result list is ordered by descending score.
/// Completions and learned words score above 1, corrections below 1 unless they precede the completions.
/// Scores are only comparable
/// between suggestions produced by the same <see cref="PredictionEngine"/>.
/// </param>
public sealed record Suggestion(string Text, SuggestionKind Kind, double Score);
