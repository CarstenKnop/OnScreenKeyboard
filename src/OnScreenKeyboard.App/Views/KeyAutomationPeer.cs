using System.Windows;
using System.Windows.Automation.Peers;

namespace OnScreenKeyboard.App.Views;

/// <summary>A key as UI Automation sees it (see <see cref="KeyAutomationPeer"/>).</summary>
internal interface IAutomationKey
{
    /// <summary>The id of the key in the keyboard layout (W3C <c>KeyboardEvent.code</c>: "KeyQ", "Enter", "Space").</summary>
    string KeyId { get; }

    /// <summary>The readable name of the key, as it looks now.</summary>
    string AutomationName { get; }

    /// <summary>The rectangle of the key in screen pixels; null for the bounds of the element itself.</summary>
    Rect? ScreenBounds { get; }
}

/// <summary>
/// What UI Automation reports for a key (a <see cref="KeyCap"/> on the keyboard, a <see cref="HoldKey"/> beside the
/// emoji picker): a button named by its legend ("q", "Shift", "Enter", "Space"), with the key's id from the layout as
/// its AutomationId (the same id the test state dump writes for it) and "KeyCap" as its class name. Test tools find
/// the keys, and screen readers name them, by these.
/// </summary>
/// <remarks>
/// A key offers no control pattern, Invoke included: no program may make the keyboard type by asking it through UI
/// Automation (the signed copy types into windows that run as administrator), and a key goes down and up with the
/// finger, which no pattern expresses. It has no children either: its legends are part of its name.
/// </remarks>
internal sealed class KeyAutomationPeer : FrameworkElementAutomationPeer
{
    /// <summary>The UI Automation class name of every key.</summary>
    public const string KeyClassName = "KeyCap";

    private readonly IAutomationKey _key;

    public KeyAutomationPeer(FrameworkElement owner, IAutomationKey key)
        : base(owner)
    {
        _key = key;
    }

    /// <summary>No pattern at all (the base class would offer synchronized input).</summary>
    public override object? GetPattern(PatternInterface patternInterface) => null;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

    protected override string GetClassNameCore() => KeyClassName;

    protected override string GetAutomationIdCore() => _key.KeyId;

    protected override string GetNameCore() => _key.AutomationName;

    protected override List<AutomationPeer>? GetChildrenCore() => null;

    protected override Rect GetBoundingRectangleCore() => _key.ScreenBounds ?? base.GetBoundingRectangleCore();
}
