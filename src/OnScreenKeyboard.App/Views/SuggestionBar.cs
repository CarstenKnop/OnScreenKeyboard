using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OnScreenKeyboard.Prediction;

namespace OnScreenKeyboard.App.Views;

/// <summary>The row of suggested words. A tap replaces the word being typed with the suggestion.</summary>
internal sealed class SuggestionBar : UniformGrid
{
    public const int Slots = 4;

    private readonly Button[] _buttons = new Button[Slots];
    private readonly Suggestion?[] _shown = new Suggestion?[Slots];

    public SuggestionBar()
    {
        Rows = 1;
        Columns = Slots;
        Focusable = false;
        VerticalAlignment = VerticalAlignment.Center;

        for (int i = 0; i < Slots; i++)
        {
            int slot = i;
            // Takes every finger: a suggestion tapped while a finger still rests on a key is not lost.
            var button = new TouchButton
            {
                Style = Ui.Style("SuggestionButton"),
                Visibility = Visibility.Hidden,
            };
            button.Click += (_, _) =>
            {
                if (_shown[slot] is { } suggestion)
                {
                    Picked?.Invoke(suggestion);
                }
            };
            _buttons[i] = button;
            Children.Add(button);
        }
    }

    public event Action<Suggestion>? Picked;

    /// <summary>The suggestions on screen, with their buttons (for the test-state dump).</summary>
    public IEnumerable<(int Index, FrameworkElement Element, string Text)> Items
    {
        get
        {
            for (int i = 0; i < Slots; i++)
            {
                if (_shown[i] is { } suggestion)
                {
                    yield return (i, _buttons[i], suggestion.Text);
                }
            }
        }
    }

    public void Show(IReadOnlyList<Suggestion> suggestions)
    {
        for (int i = 0; i < Slots; i++)
        {
            Suggestion? suggestion = i < suggestions.Count ? suggestions[i] : null;
            _shown[i] = suggestion;
            _buttons[i].Content = suggestion?.Text;
            _buttons[i].Visibility = suggestion is null ? Visibility.Hidden : Visibility.Visible;

            // A correction replaces what was typed, a completion extends it: show the difference.
            _buttons[i].FontStyle = suggestion?.Kind == SuggestionKind.Correction ? FontStyles.Italic : FontStyles.Normal;
        }
    }
}
