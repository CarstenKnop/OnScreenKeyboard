using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace OnScreenKeyboard.App.Views;

/// <summary>Small factory helpers, so the views build their controls the same way everywhere.</summary>
internal static class Ui
{
    // Segoe Fluent Icons / Segoe MDL2 Assets code points.
    public const string GlyphSettings = "";
    public const string GlyphEmoji = "";
    public const string GlyphMouse = "";
    public const string GlyphClose = "";
    public const string GlyphHide = "";
    public const string GlyphMove = "";
    public const string GlyphTheme = "";
    public const string GlyphBackspace = "";
    public const string GlyphEnter = "";
    public const string GlyphRecent = "";
    public const string GlyphResize = "";
    public const string GlyphKeyboard = "";

    public const string GlyphEdit = "\uE70F";
    public const string GlyphDictionary = "\uE82D";
    public const string GlyphClipboard = "\uE77F";

    public static FontFamily IconFont => (FontFamily)Application.Current.FindResource("IconFont");

    public static FontFamily TextFont => (FontFamily)Application.Current.FindResource("UiFont");

    public static Style Style(string key) => (Style)Application.Current.FindResource(key);

    /// <summary>A glyph from the Windows icon font.</summary>
    public static TextBlock Icon(string glyph, double size = 16) => new()
    {
        Text = glyph,
        FontFamily = IconFont,
        FontSize = size,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static TextBlock Text(string text, double size, string brushKey, FontWeight? weight = null)
    {
        var block = new TextBlock
        {
            Text = text,
            FontFamily = TextFont,
            FontSize = size,
            FontWeight = weight ?? FontWeights.Normal,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
        return block;
    }

    /// <summary>A button that reacts to every finger (see <see cref="TouchButton"/>), the mouse and the pen.</summary>
    public static Button Button(object content, Action click, string style = "ToolButton")
    {
        var button = new TouchButton { Content = content, Style = Style(style) };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>A toggle whose state is owned by the caller: a tap only reports the wanted state.</summary>
    public static ToggleButton Toggle(object content, Action<bool> changed)
    {
        var toggle = new TouchToggleButton { Content = content, Style = Style("ToolToggle") };
        toggle.Click += (_, _) => changed(toggle.IsChecked == true);
        return toggle;
    }

    /// <summary>True when <paramref name="source"/> lies inside a button below <paramref name="root"/>.</summary>
    public static bool IsInsideButton(object source, DependencyObject root)
    {
        for (DependencyObject? node = source as DependencyObject; node is not null && !ReferenceEquals(node, root); node = Parent(node))
        {
            if (node is ButtonBase)
            {
                return true;
            }
        }

        return false;
    }

    private static DependencyObject? Parent(DependencyObject node) =>
        node is Visual or System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(node)
            : LogicalTreeHelper.GetParent(node);
}
