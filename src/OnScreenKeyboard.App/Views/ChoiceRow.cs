using System.Windows;
using System.Windows.Controls;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// A row of the settings page: the label on the left and its buttons on the right when both fit,
/// otherwise the label above its buttons, which then wrap. A narrow keyboard never cuts options off.
/// </summary>
internal sealed class ChoiceRow : Panel
{
    private const double MinLabelWidth = 160;
    private const double Gap = 16;
    private const double StackGap = 4;

    private bool _stacked;

    /// <param name="label">The text that says what the row is about.</param>
    /// <param name="buttons">The choices; a <see cref="WrapPanel"/> lets them wrap when the row is narrow.</param>
    public ChoiceRow(UIElement label, UIElement buttons)
    {
        Children.Add(label);
        Children.Add(buttons);
        Margin = new Thickness(0, 3, 0, 3);
    }

    private UIElement Label => Children[0];

    private UIElement Buttons => Children[1];

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width;
        Buttons.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double buttonsWidth = Buttons.DesiredSize.Width;

        _stacked = !double.IsInfinity(width) && MinLabelWidth + Gap + buttonsWidth > width;
        if (_stacked)
        {
            Label.Measure(new Size(width, double.PositiveInfinity));
            Buttons.Measure(new Size(width, double.PositiveInfinity));
            return new Size(
                Math.Min(width, Math.Max(Label.DesiredSize.Width, Buttons.DesiredSize.Width)),
                Label.DesiredSize.Height + StackGap + Buttons.DesiredSize.Height);
        }

        double labelWidth = double.IsInfinity(width) ? double.PositiveInfinity : width - Gap - buttonsWidth;
        Label.Measure(new Size(labelWidth, double.PositiveInfinity));
        double desiredWidth = double.IsInfinity(width) ? Label.DesiredSize.Width + Gap + buttonsWidth : width;
        return new Size(desiredWidth, Math.Max(Label.DesiredSize.Height, Buttons.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_stacked)
        {
            double labelHeight = Label.DesiredSize.Height;
            Label.Arrange(new Rect(0, 0, finalSize.Width, labelHeight));
            Buttons.Arrange(new Rect(0, labelHeight + StackGap, finalSize.Width, Buttons.DesiredSize.Height));
            return finalSize;
        }

        double buttonsWidth = Math.Min(Buttons.DesiredSize.Width, finalSize.Width);
        double labelWidth = Math.Max(0, finalSize.Width - Gap - buttonsWidth);
        double height = finalSize.Height;
        Label.Arrange(new Rect(0, (height - Label.DesiredSize.Height) / 2, labelWidth, Label.DesiredSize.Height));
        Buttons.Arrange(new Rect(finalSize.Width - buttonsWidth, (height - Buttons.DesiredSize.Height) / 2, buttonsWidth, Buttons.DesiredSize.Height));
        return finalSize;
    }
}
