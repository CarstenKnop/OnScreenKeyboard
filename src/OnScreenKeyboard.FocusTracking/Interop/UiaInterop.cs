using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace OnScreenKeyboard.FocusTracking.Interop;

/// <summary>
/// The parts of the UI Automation COM client API (UIAutomationClient.h) this library calls.
/// Calls go straight through the interface vtables: the slot numbers below are the positions of
/// the methods in the C vtable structs of Windows SDK 10.0.26100 (IUnknown occupies 0..2).
/// </summary>
internal static class UiaInterop
{
    public static readonly Guid CLSID_CUIAutomation = new("ff48dba4-60ef-4201-aa87-54103eef594e");
    public static readonly Guid CLSID_CUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    public static readonly Guid IID_IUIAutomation = new("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee");
    public static readonly Guid IID_IUIAutomation2 = new("34723aff-0c9d-49d0-9896-7ab52df8cd8a");
    public static readonly Guid IID_IUIAutomationTextPattern = new("32eba289-3583-42c9-9c59-3b6d9a1e9b6a");
    public static readonly Guid IID_IUIAutomationFocusChangedEventHandler = new("c270f6b5-5c69-4290-9745-7a7f97169468");

    /// <summary>IUIAutomation and IUIAutomation2.</summary>
    public static class Automation
    {
        public const int ElementFromHandleBuildCache = 10;
        public const int GetFocusedElementBuildCache = 12;
        public const int GetControlViewWalker = 14;
        public const int CreateCacheRequest = 20;
        public const int AddFocusChangedEventHandler = 39;
        public const int RemoveFocusChangedEventHandler = 40;
        public const int PutConnectionTimeout = 61;
        public const int PutTransactionTimeout = 63;
    }

    /// <summary>IUIAutomationCacheRequest.</summary>
    public static class CacheRequest
    {
        public const int AddProperty = 3;
    }

    /// <summary>IUIAutomationTreeWalker.</summary>
    public static class TreeWalker
    {
        public const int GetParentElementBuildCache = 9;
        public const int GetFirstChildElementBuildCache = 10;
    }

    /// <summary>IUIAutomationElement.</summary>
    public static class Element
    {
        public const int GetCachedPropertyValue = 12;
        public const int GetCurrentPattern = 16;
        public const int GetCurrentIsEnabled = 28;
        public const int GetCachedProcessId = 52;
        public const int GetCachedControlType = 53;
        public const int GetCachedName = 55;
        public const int GetCachedHasKeyboardFocus = 58;
        public const int GetCachedIsKeyboardFocusable = 59;
        public const int GetCachedIsEnabled = 60;
        public const int GetCachedClassName = 62;
        public const int GetCachedIsPassword = 67;
        public const int GetCachedNativeWindowHandle = 68;
        public const int GetCachedFrameworkId = 72;
        public const int GetCachedBoundingRectangle = 75;
    }

    /// <summary>IUIAutomationTextPattern.</summary>
    public static class TextPattern
    {
        public const int GetSelection = 5;
        public const int GetDocumentRange = 7;
    }

    /// <summary>IUIAutomationTextRangeArray.</summary>
    public static class TextRangeArray
    {
        public const int GetLength = 3;
        public const int GetElement = 4;
    }

    /// <summary>IUIAutomationTextRange.</summary>
    public static class TextRange
    {
        public const int GetAttributeValue = 9;
    }
}

/// <summary>The callback interface UI Automation calls for every focus change on the desktop.</summary>
[GeneratedComInterface]
[Guid("c270f6b5-5c69-4290-9745-7a7f97169468")]
internal partial interface IUIAutomationFocusChangedEventHandler
{
    /// <summary>Called on a UI Automation worker thread.</summary>
    /// <param name="sender">An IUIAutomationElement pointer that is only valid during the call unless AddRef'ed.</param>
    /// <returns>An HRESULT.</returns>
    [PreserveSig]
    int HandleFocusChangedEvent(nint sender);
}

/// <summary>
/// The marker interface that tells COM an object may be called from any apartment without a proxy.
/// </summary>
[GeneratedComInterface]
[Guid("94ea2b94-e9cc-49e0-c0ff-ee64ca8f5b90")]
internal partial interface IAgileObject
{
}
