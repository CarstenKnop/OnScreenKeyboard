using System.Windows;
using System.Windows.Media;

namespace OnScreenKeyboard.App;

/// <summary>
/// The colour palettes. Every brush lives in the application resources under a fixed key and
/// is referenced dynamically, so switching theme repaints everything without rebuilding it.
/// </summary>
internal static class Theme
{
    public const string WindowBg = nameof(WindowBg);
    public const string WindowBorder = nameof(WindowBorder);
    public const string PanelBg = nameof(PanelBg);
    public const string KeyBg = nameof(KeyBg);
    public const string KeyAltBg = nameof(KeyAltBg);
    public const string KeyPressedBg = nameof(KeyPressedBg);
    public const string KeyLatchedBg = nameof(KeyLatchedBg);
    public const string KeyBorder = nameof(KeyBorder);
    public const string KeyText = nameof(KeyText);
    public const string KeyTextDim = nameof(KeyTextDim);
    public const string KeyPressedText = nameof(KeyPressedText);
    public const string DeadText = nameof(DeadText);
    public const string Accent = nameof(Accent);
    public const string AccentText = nameof(AccentText);
    public const string Led = nameof(Led);
    public const string LedOff = nameof(LedOff);
    public const string Warn = nameof(Warn);
    public const string HoverBg = nameof(HoverBg);

    private static readonly Dictionary<string, string> Dark = new()
    {
        [WindowBg] = "#17181C",
        [WindowBorder] = "#3A3E47",
        [PanelBg] = "#1F2126",
        [KeyBg] = "#30343C",
        [KeyAltBg] = "#23262C",
        [KeyPressedBg] = "#4C8DFF",
        [KeyLatchedBg] = "#2B3F63",
        [KeyBorder] = "#3C4049",
        [KeyText] = "#F2F3F5",
        [KeyTextDim] = "#8D94A1",
        [KeyPressedText] = "#FFFFFF",
        [DeadText] = "#F0B45A",
        [Accent] = "#4C8DFF",
        [AccentText] = "#FFFFFF",
        [Led] = "#5BE37D",
        [LedOff] = "#4A4F59",
        [Warn] = "#FFB020",
        [HoverBg] = "#2A2D34",
    };

    private static readonly Dictionary<string, string> Light = new()
    {
        [WindowBg] = "#E6E9EE",
        [WindowBorder] = "#B9BFCA",
        [PanelBg] = "#F3F5F8",
        [KeyBg] = "#FFFFFF",
        [KeyAltBg] = "#D3D8E0",
        [KeyPressedBg] = "#2563EB",
        [KeyLatchedBg] = "#C7DAFB",
        [KeyBorder] = "#C1C7D1",
        [KeyText] = "#15171A",
        [KeyTextDim] = "#6B7280",
        [KeyPressedText] = "#FFFFFF",
        [DeadText] = "#B45309",
        [Accent] = "#2563EB",
        [AccentText] = "#FFFFFF",
        [Led] = "#16A34A",
        [LedOff] = "#AEB4BF",
        [Warn] = "#B45309",
        [HoverBg] = "#DADFE7",
    };

    public static bool IsDark { get; private set; } = true;

    /// <summary>Raised after the palette changed.</summary>
    public static event Action? Changed;

    public static void Apply(bool dark)
    {
        IsDark = dark;
        ResourceDictionary resources = Application.Current.Resources;
        foreach ((string key, string hex) in dark ? Dark : Light)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            resources[key] = brush;
        }

        Changed?.Invoke();
    }

    public static Brush Brush(string key) => (Brush)Application.Current.Resources[key];
}
