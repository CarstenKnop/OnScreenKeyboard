using System.Windows;
using System.Windows.Controls;

namespace OnScreenKeyboard.App.Views;

/// <summary>
/// The sections of the settings page: side by side in two columns when the page is wide enough, otherwise one
/// below the other in the order they were added. A footer runs under all of them. A column never gets wider than
/// <see cref="MaxColumnWidth"/>, so a label stays close to its buttons; on a wide keyboard the sections stay
/// together in the middle of the page.
/// </summary>
internal sealed class SettingsColumns : Panel
{
    /// <summary>Two columns only when each gets this much: narrower ones would put most buttons under their labels.</summary>
    private const double MinColumnWidth = 430;

    private const double MaxColumnWidth = 620;

    /// <summary>The one column of a narrower page does not get wider than this either.</summary>
    private const double MaxSingleWidth = 720;

    private const double Gap = 12;

    private readonly List<(UIElement Section, int Column)> _sections = [];
    private UIElement? _footer;
    private bool _twoColumns;
    private double _columnWidth;

    /// <summary>True while the sections stand in two columns.</summary>
    public bool TwoColumns => _twoColumns;

    /// <param name="section">The section, added after the ones before it.</param>
    /// <param name="column">0 for the left column, 1 for the right one when there are two.</param>
    public void AddSection(UIElement section, int column)
    {
        _sections.Add((section, column == 0 ? 0 : 1));
        Children.Add(section);
    }

    /// <summary>Sets what stands under all the sections, as wide as both columns together.</summary>
    public void SetFooter(UIElement footer)
    {
        if (_footer is not null)
        {
            Children.Remove(_footer);
        }

        _footer = footer;
        Children.Add(footer);
    }

    private double BlockWidth => _twoColumns ? (2 * _columnWidth) + Gap : _columnWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? (2 * MaxColumnWidth) + Gap : Math.Max(0, availableSize.Width);
        _twoColumns = width >= (2 * MinColumnWidth) + Gap;
        _columnWidth = _twoColumns ? Math.Min(MaxColumnWidth, (width - Gap) / 2) : Math.Min(width, MaxSingleWidth);

        var sectionSize = new Size(_columnWidth, double.PositiveInfinity);
        double[] heights = [0, 0];
        foreach ((UIElement section, int column) in _sections)
        {
            section.Measure(sectionSize);
            int into = _twoColumns ? column : 0;
            heights[into] = Stack(heights[into], section);
        }

        double height = Math.Max(heights[0], heights[1]);
        if (_footer is not null)
        {
            _footer.Measure(new Size(BlockWidth, double.PositiveInfinity));
            height = Stack(height, _footer);
        }

        return new Size(double.IsInfinity(availableSize.Width) ? BlockWidth : width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double left = Math.Max(0, (finalSize.Width - BlockWidth) / 2);
        double[] tops = [0, 0];
        foreach ((UIElement section, int column) in _sections)
        {
            int into = _twoColumns ? column : 0;
            double x = left + (into * (_columnWidth + Gap));
            double y = Top(tops[into], section);
            section.Arrange(new Rect(x, y, _columnWidth, section.DesiredSize.Height));
            tops[into] = Stack(tops[into], section);
        }

        if (_footer is not null)
        {
            double y = Top(Math.Max(tops[0], tops[1]), _footer);
            _footer.Arrange(new Rect(left, y, BlockWidth, _footer.DesiredSize.Height));
        }

        return finalSize;
    }

    /// <summary>The height of a column after <paramref name="element"/> is put under what it has; nothing for a collapsed one.</summary>
    private static double Stack(double height, UIElement element) =>
        element.Visibility == Visibility.Collapsed ? height : Top(height, element) + element.DesiredSize.Height;

    /// <summary>Where <paramref name="element"/> starts when it goes under a column of this height.</summary>
    private static double Top(double height, UIElement element) =>
        height > 0 && element.Visibility != Visibility.Collapsed ? height + Gap : height;
}
