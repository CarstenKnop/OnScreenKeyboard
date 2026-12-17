using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OnScreenKeyboard.Prediction;

namespace OnScreenKeyboard.App.Views;

/// <summary>Draws a wavy line under the words of a text box that the dictionary does not know.</summary>
internal sealed class UnknownWordMarks : Adorner
{
    private readonly TextBox _box;
    private readonly Func<string, bool> _isKnown;

    public UnknownWordMarks(TextBox box, Func<string, bool> isKnown)
        : base(box)
    {
        _box = box;
        _isKnown = isKnown;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        string text = _box.Text;
        int firstLine = _box.GetFirstVisibleLineIndex();
        int lastLine = _box.GetLastVisibleLineIndex();
        if (text.Length == 0 || firstLine < 0 || lastLine < firstLine)
        {
            return;
        }

        int from = _box.GetCharacterIndexFromLineIndex(firstLine);
        int to = _box.GetCharacterIndexFromLineIndex(lastLine) + _box.GetLineLength(lastLine);
        var pen = new Pen((Brush)FindResource(Theme.Warn), 1.4);
        foreach ((int start, int length) in EditorText.Words(text, from, to))
        {
            // The word being typed is not finished yet.
            bool typing = _box.IsKeyboardFocused && _box.SelectionLength == 0 && _box.CaretIndex == start + length;
            if (typing || length < 2 || !EditorText.IsPlainWord(text, start, length) || _isKnown(text.Substring(start, length)))
            {
                continue;
            }

            Rect first = _box.GetRectFromCharacterIndex(start);
            Rect last = _box.GetRectFromCharacterIndex(start + length - 1, trailingEdge: true);
            if (!first.IsEmpty && !last.IsEmpty && Math.Abs(first.Top - last.Top) < 1 && last.Right > first.Left)
            {
                DrawWave(drawingContext, pen, first.Left, last.Right, first.Bottom - 1);
            }
        }
    }

    private static void DrawWave(DrawingContext drawingContext, Pen pen, double left, double right, double y)
    {
        const double Step = 2.5;
        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(new Point(left, y), isFilled: false, isClosed: false);
            bool down = true;
            for (double x = left + Step; x <= right; x += Step)
            {
                context.LineTo(new Point(x, down ? y + 2 : y), isStroked: true, isSmoothJoin: true);
                down = !down;
            }
        }

        geometry.Freeze();
        drawingContext.DrawGeometry(null, pen, geometry);
    }
}
