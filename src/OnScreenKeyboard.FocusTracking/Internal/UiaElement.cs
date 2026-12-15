using System.Runtime.InteropServices;
using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// Owns one reference to an IUIAutomationElement that was built with the cache request of
/// <see cref="UiaAutomation"/>. Used on the focus thread only. Nothing here throws: a failing
/// call (element gone, application not answering) shows up as a null or default result.
/// </summary>
internal sealed unsafe class UiaElement : IDisposable
{
    private const int MaxNameLength = 256;

    private nint _element;

    /// <summary>Wraps an element pointer and takes over one reference to it.</summary>
    /// <param name="element">An AddRef'ed IUIAutomationElement pointer.</param>
    public UiaElement(nint element) => _element = element;

    /// <summary>The IUIAutomationElement pointer, still owned by this object; 0 once disposed.</summary>
    internal nint Pointer => _element;

    /// <summary>
    /// Reads the cached properties. No cross-process call is made, so this is fast and cannot block.
    /// </summary>
    /// <returns>The properties, or null when the element carries no cache.</returns>
    public ElementSnapshot? ReadSnapshot()
    {
        if (_element == 0 || GetInt32(UiaInterop.Element.GetCachedControlType, out int controlType) < 0)
        {
            return null;
        }

        GetInt32(UiaInterop.Element.GetCachedProcessId, out int processId);
        GetInt32(UiaInterop.Element.GetCachedHasKeyboardFocus, out int hasKeyboardFocus);
        GetInt32(UiaInterop.Element.GetCachedIsKeyboardFocusable, out int isKeyboardFocusable);
        GetInt32(UiaInterop.Element.GetCachedIsEnabled, out int isEnabled);
        GetInt32(UiaInterop.Element.GetCachedIsPassword, out int isPassword);

        nint nativeWindow = 0;
        ((delegate* unmanaged[Stdcall]<nint, nint*, int>)UiaAutomation.Slot(_element, UiaInterop.Element.GetCachedNativeWindowHandle))(_element, &nativeWindow);

        RECT bounds = default;
        int boundsResult = ((delegate* unmanaged[Stdcall]<nint, RECT*, int>)UiaAutomation.Slot(_element, UiaInterop.Element.GetCachedBoundingRectangle))(_element, &bounds);

        string name = GetString(UiaInterop.Element.GetCachedName);
        if (name.Length > MaxNameLength)
        {
            name = name[..MaxNameLength];
        }

        return new ElementSnapshot
        {
            ControlTypeId = controlType,
            ProcessId = unchecked((uint)processId),
            HasKeyboardFocus = hasKeyboardFocus != 0,
            IsKeyboardFocusable = isKeyboardFocusable != 0,
            IsEnabled = isEnabled != 0,
            IsPassword = isPassword != 0,
            NativeWindowHandle = nativeWindow,
            Bounds = boundsResult >= 0 ? bounds.ToScreenRect() : null,
            Name = name,
            ClassName = GetString(UiaInterop.Element.GetCachedClassName),
            FrameworkId = GetString(UiaInterop.Element.GetCachedFrameworkId),
            ValuePatternAvailable = GetCachedBoolean(UiaIds.IsValuePatternAvailableProperty),
            ValueIsReadOnly = GetCachedBoolean(UiaIds.ValueIsReadOnlyProperty),
            TextPatternAvailable = GetCachedBoolean(UiaIds.IsTextPatternAvailableProperty),
            TextEditPatternAvailable = GetCachedBoolean(UiaIds.IsTextEditPatternAvailableProperty),
            RuntimeId = ReadRuntimeId(),
        };
    }

    /// <summary>
    /// Asks the text pattern whether the text at the caret (or, without a selection, the whole
    /// document) is read-only. Makes cross-process calls.
    /// </summary>
    /// <returns>True or false when the provider says so; null when it does not tell or the text is mixed.</returns>
    public bool? IsTextReadOnly()
    {
        if (_element == 0)
        {
            return null;
        }

        nint unknown = 0;
        nint pattern = 0;
        nint ranges = 0;
        nint range = 0;
        try
        {
            int hr = ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)UiaAutomation.Slot(_element, UiaInterop.Element.GetCurrentPattern))(
                _element, UiaIds.TextPattern, &unknown);
            if (hr < 0 || unknown == 0)
            {
                return null;
            }

            if (Marshal.QueryInterface(unknown, in UiaInterop.IID_IUIAutomationTextPattern, out pattern) < 0 || pattern == 0)
            {
                return null;
            }

            hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)UiaAutomation.Slot(pattern, UiaInterop.TextPattern.GetSelection))(pattern, &ranges);
            if (hr >= 0 && ranges != 0)
            {
                int length = 0;
                hr = ((delegate* unmanaged[Stdcall]<nint, int*, int>)UiaAutomation.Slot(ranges, UiaInterop.TextRangeArray.GetLength))(ranges, &length);
                if (hr >= 0 && length > 0)
                {
                    ((delegate* unmanaged[Stdcall]<nint, int, nint*, int>)UiaAutomation.Slot(ranges, UiaInterop.TextRangeArray.GetElement))(ranges, 0, &range);
                }
            }

            if (range == 0)
            {
                hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)UiaAutomation.Slot(pattern, UiaInterop.TextPattern.GetDocumentRange))(pattern, &range);
                if (hr < 0 || range == 0)
                {
                    return null;
                }
            }

            VARIANT value = default;
            hr = ((delegate* unmanaged[Stdcall]<nint, int, VARIANT*, int>)UiaAutomation.Slot(range, UiaInterop.TextRange.GetAttributeValue))(
                range, UiaIds.IsReadOnlyAttribute, &value);
            if (hr < 0)
            {
                return null;
            }

            // A range with mixed or unsupported attribute values answers with VT_UNKNOWN.
            bool? readOnly = value.AsBoolean;
            OleAut32.VariantClear(&value);
            return readOnly;
        }
        finally
        {
            Release(range);
            Release(ranges);
            Release(pattern);
            Release(unknown);
        }
    }

    /// <summary>Asks the application whether the element still exists and is enabled. Makes a cross-process call.</summary>
    /// <returns>True when it does, false when it is gone or disabled, null when the application did not answer.</returns>
    public bool? IsAlive()
    {
        if (_element == 0)
        {
            return false;
        }

        int hr = GetInt32(UiaInterop.Element.GetCurrentIsEnabled, out int enabled);
        if (hr >= 0)
        {
            return enabled != 0;
        }

        return hr == UiaIds.ElementNotAvailable ? false : null;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Release(_element);
        _element = 0;
    }

    private static void Release(nint comObject)
    {
        if (comObject != 0)
        {
            Marshal.Release(comObject);
        }
    }

    /// <summary>Calls a getter of the shape <c>HRESULT get_X(int* value)</c>; BOOL and enum getters have that shape too.</summary>
    private int GetInt32(int slot, out int value)
    {
        int result = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, int*, int>)UiaAutomation.Slot(_element, slot))(_element, &result);
        value = hr >= 0 ? result : 0;
        return hr;
    }

    /// <summary>Calls a getter of the shape <c>HRESULT get_X(BSTR* value)</c>.</summary>
    private string GetString(int slot)
    {
        nint text = 0;
        int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)UiaAutomation.Slot(_element, slot))(_element, &text);
        if (text == 0)
        {
            return string.Empty;
        }

        try
        {
            return hr >= 0 ? Marshal.PtrToStringBSTR(text) : string.Empty;
        }
        finally
        {
            Marshal.FreeBSTR(text);
        }
    }

    private int GetCachedProperty(int propertyId, VARIANT* value) =>
        ((delegate* unmanaged[Stdcall]<nint, int, VARIANT*, int>)UiaAutomation.Slot(_element, UiaInterop.Element.GetCachedPropertyValue))(
            _element, propertyId, value);

    private bool GetCachedBoolean(int propertyId)
    {
        VARIANT value = default;
        if (GetCachedProperty(propertyId, &value) < 0)
        {
            return false;
        }

        bool result = value.AsBoolean == true;
        OleAut32.VariantClear(&value);
        return result;
    }

    private string ReadRuntimeId()
    {
        VARIANT value = default;
        if (GetCachedProperty(UiaIds.RuntimeIdProperty, &value) < 0)
        {
            return string.Empty;
        }

        try
        {
            nint array = value.data;
            if (value.vt != (VARIANT.VT_ARRAY | VARIANT.VT_I4) || array == 0
                || OleAut32.SafeArrayGetLBound(array, 1, out int lower) < 0
                || OleAut32.SafeArrayGetUBound(array, 1, out int upper) < 0
                || upper < lower
                || OleAut32.SafeArrayAccessData(array, out void* data) < 0)
            {
                return string.Empty;
            }

            try
            {
                return string.Join('.', new ReadOnlySpan<int>(data, upper - lower + 1).ToArray());
            }
            finally
            {
                OleAut32.SafeArrayUnaccessData(array);
            }
        }
        finally
        {
            OleAut32.VariantClear(&value);
        }
    }
}
