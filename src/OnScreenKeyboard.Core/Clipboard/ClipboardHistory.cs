namespace OnScreenKeyboard.Core.Clipboard;

/// <summary>
/// The texts the user copied lately, newest first, and the ones the user chose to keep. A text is in one of the two
/// lists at most: copying a kept text again leaves it where it is, and copying a recent one again moves it to the top.
/// Only the newest <see cref="MaxRecent"/> recent texts stay; kept texts stay until the user lets them go.
/// </summary>
public sealed class ClipboardHistory
{
    /// <summary>How many texts the recent list holds.</summary>
    public const int MaxRecent = 10;

    /// <summary>How many texts can be kept.</summary>
    public const int MaxKept = 50;

    /// <summary>Longer texts are not remembered (a whole document copied is no snippet to paste again).</summary>
    public const int MaxLength = 100_000;

    private readonly List<string> _recent = [];
    private readonly List<string> _kept = [];

    /// <summary>One of the lists changed.</summary>
    public event Action? Changed;

    /// <summary>The texts copied lately, newest first.</summary>
    public IReadOnlyList<string> Recent => _recent;

    /// <summary>The texts the user keeps, the one kept last first.</summary>
    public IReadOnlyList<string> Kept => _kept;

    /// <summary>True when there is nothing to show.</summary>
    public bool IsEmpty => _recent.Count == 0 && _kept.Count == 0;

    /// <summary>A text worth remembering: not empty, not only blanks, not huge.</summary>
    public static bool IsWorthRemembering(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Length <= MaxLength;

    /// <summary>
    /// A short one-line view of a text: runs of blanks and line breaks become one space (a line break shows as
    /// <c>↵</c>), and a long text is cut with an ellipsis.
    /// </summary>
    public static string Preview(string text, int maxLength = 160)
    {
        ArgumentNullException.ThrowIfNull(text);
        var preview = new System.Text.StringBuilder(Math.Min(text.Length, maxLength + 1));
        bool blank = false;
        bool lineBreak = false;
        foreach (char c in text.AsSpan().Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                blank = true;
                lineBreak |= c is '\n' or '\r';
                continue;
            }

            if (blank && preview.Length > 0)
            {
                preview.Append(lineBreak ? " ↵ " : " ");
            }

            blank = false;
            lineBreak = false;
            preview.Append(c);
            if (preview.Length > maxLength)
            {
                break;
            }
        }

        return preview.Length > maxLength ? preview.ToString(0, maxLength).TrimEnd() + "…" : preview.ToString();
    }

    /// <summary>The user copied a text. Returns true when the lists changed.</summary>
    public bool Add(string? text)
    {
        if (!IsWorthRemembering(text) || _kept.Contains(text!))
        {
            return false;
        }

        int at = _recent.IndexOf(text!);
        if (at == 0)
        {
            return false;
        }

        if (at > 0)
        {
            _recent.RemoveAt(at);
        }

        _recent.Insert(0, text!);
        Trim();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Keeps a text until <see cref="LetGo"/>. Returns false when it is kept already or no more can be kept.</summary>
    public bool Keep(string text)
    {
        if (!IsWorthRemembering(text) || _kept.Contains(text) || _kept.Count >= MaxKept)
        {
            return false;
        }

        _recent.Remove(text);
        _kept.Insert(0, text);
        Changed?.Invoke();
        return true;
    }

    /// <summary>Stops keeping a text: it goes back to the top of the recent list, so it does not vanish at once.</summary>
    public bool LetGo(string text)
    {
        if (!_kept.Remove(text))
        {
            return false;
        }

        _recent.Insert(0, text);
        Trim();
        Changed?.Invoke();
        return true;
    }

    /// <summary>Forgets a text, kept or recent.</summary>
    public bool Remove(string text)
    {
        bool removed = _recent.Remove(text) | _kept.Remove(text);
        if (removed)
        {
            Changed?.Invoke();
        }

        return removed;
    }

    /// <summary>Forgets the recent texts; the kept ones stay.</summary>
    public void ClearRecent()
    {
        if (_recent.Count > 0)
        {
            _recent.Clear();
            Changed?.Invoke();
        }
    }

    /// <summary>Puts back the texts kept in an earlier session (the one kept last first), replacing the kept list.</summary>
    public void RestoreKept(IEnumerable<string> kept)
    {
        ArgumentNullException.ThrowIfNull(kept);
        _kept.Clear();
        foreach (string text in kept)
        {
            if (IsWorthRemembering(text) && !_kept.Contains(text) && _kept.Count < MaxKept)
            {
                _kept.Add(text);
                _recent.Remove(text);
            }
        }

        Changed?.Invoke();
    }

    private void Trim()
    {
        if (_recent.Count > MaxRecent)
        {
            _recent.RemoveRange(MaxRecent, _recent.Count - MaxRecent);
        }
    }
}
