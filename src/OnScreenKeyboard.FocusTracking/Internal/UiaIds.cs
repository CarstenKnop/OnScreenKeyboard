namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>UI Automation identifiers from UIAutomationClient.h (Windows SDK 10.0.26100).</summary>
internal static class UiaIds
{
    // Control types.
    public const int Button = 50000;
    public const int CheckBox = 50002;
    public const int ComboBox = 50003;
    public const int Edit = 50004;
    public const int ListItem = 50007;
    public const int List = 50008;
    public const int Menu = 50009;
    public const int MenuBar = 50010;
    public const int MenuItem = 50011;
    public const int RadioButton = 50013;
    public const int ScrollBar = 50014;
    public const int Text = 50020;
    public const int ToolBar = 50021;
    public const int Tree = 50023;
    public const int TreeItem = 50024;
    public const int Custom = 50025;
    public const int Group = 50026;
    public const int Document = 50030;
    public const int Window = 50032;
    public const int Pane = 50033;

    // Properties.
    public const int RuntimeIdProperty = 30000;
    public const int BoundingRectangleProperty = 30001;
    public const int ProcessIdProperty = 30002;
    public const int ControlTypeProperty = 30003;
    public const int NameProperty = 30005;
    public const int HasKeyboardFocusProperty = 30008;
    public const int IsKeyboardFocusableProperty = 30009;
    public const int IsEnabledProperty = 30010;
    public const int ClassNameProperty = 30012;
    public const int IsPasswordProperty = 30019;
    public const int NativeWindowHandleProperty = 30020;
    public const int FrameworkIdProperty = 30024;
    public const int IsTextPatternAvailableProperty = 30040;
    public const int IsValuePatternAvailableProperty = 30043;
    public const int ValueIsReadOnlyProperty = 30046;
    public const int IsTextEditPatternAvailableProperty = 30149;

    // Patterns and text attributes.
    public const int TextPattern = 10014;
    public const int IsReadOnlyAttribute = 40015;

    // HRESULTs.
    public const int ElementNotAvailable = unchecked((int)0x80040201);

    private static readonly string[] s_controlTypeNames =
    [
        "Button", "Calendar", "CheckBox", "ComboBox", "Edit", "Hyperlink", "Image", "ListItem", "List", "Menu",
        "MenuBar", "MenuItem", "ProgressBar", "RadioButton", "ScrollBar", "Slider", "Spinner", "StatusBar", "Tab",
        "TabItem", "Text", "ToolBar", "ToolTip", "Tree", "TreeItem", "Custom", "Group", "Thumb", "DataGrid",
        "DataItem", "Document", "SplitButton", "Window", "Pane", "Header", "HeaderItem", "Table", "TitleBar",
        "Separator", "SemanticZoom", "AppBar",
    ];

    /// <summary>The programmatic name of a control type id without the <c>UIA_</c> prefix and <c>ControlTypeId</c> suffix.</summary>
    public static string ControlTypeName(int controlTypeId)
    {
        int index = controlTypeId - 50000;
        return (uint)index < (uint)s_controlTypeNames.Length ? s_controlTypeNames[index] : $"ControlType{controlTypeId}";
    }

    /// <summary>
    /// True for the control types the Windows touch keyboard stays open for when focus moves to them
    /// from a text field: check box, combo box, radio button, scroll bar, tree, tree item, menu,
    /// menu bar, menu item, toolbar, list and list item.
    /// </summary>
    public static bool KeepsKeyboardOpen(int controlTypeId) => controlTypeId is
        CheckBox or ComboBox or RadioButton or ScrollBar or Tree or TreeItem or Menu or MenuBar or MenuItem
        or ToolBar or List or ListItem;
}
