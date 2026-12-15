using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// The UI Automation client object, its cache request and the focus-changed registration.
/// Created, used and disposed on one multithreaded-apartment thread; only
/// <see cref="FocusChangedHandler"/> is called from other (UI Automation) threads.
/// </summary>
internal sealed unsafe class UiaAutomation : IDisposable
{
    /// <summary>
    /// Upper bound, in milliseconds, for one cross-process call. The system default lets an
    /// application that stopped answering block a client for 20 seconds.
    /// </summary>
    private const uint CallTimeoutMilliseconds = 2000;

    private static readonly int[] s_cachedProperties =
    [
        UiaIds.RuntimeIdProperty,
        UiaIds.BoundingRectangleProperty,
        UiaIds.ProcessIdProperty,
        UiaIds.ControlTypeProperty,
        UiaIds.NameProperty,
        UiaIds.HasKeyboardFocusProperty,
        UiaIds.IsKeyboardFocusableProperty,
        UiaIds.IsEnabledProperty,
        UiaIds.ClassNameProperty,
        UiaIds.IsPasswordProperty,
        UiaIds.NativeWindowHandleProperty,
        UiaIds.FrameworkIdProperty,
        UiaIds.IsTextPatternAvailableProperty,
        UiaIds.IsValuePatternAvailableProperty,
        UiaIds.ValueIsReadOnlyProperty,
        UiaIds.IsTextEditPatternAvailableProperty,
    ];

    private static readonly StrategyBasedComWrappers s_comWrappers = new();

    private nint _automation;
    private nint _cacheRequest;
    private nint _handler;
    private nint _controlViewWalker;

    private UiaAutomation(nint automation, nint cacheRequest, bool hasTimeouts)
    {
        _automation = automation;
        _cacheRequest = cacheRequest;
        HasTimeouts = hasTimeouts;
    }

    /// <summary>True when the Windows 8 client object was available and call timeouts were set.</summary>
    public bool HasTimeouts { get; }

    /// <summary>Creates the client object and the cache request.</summary>
    /// <param name="error">The failing step and HRESULT when the result is null.</param>
    public static UiaAutomation? TryCreate(out string error)
    {
        error = string.Empty;
        bool hasTimeouts = true;
        int hr = Ole32.CoCreateInstance(
            in UiaInterop.CLSID_CUIAutomation8, 0, Ole32.CLSCTX_INPROC_SERVER, in UiaInterop.IID_IUIAutomation2, out nint automation);
        if (hr < 0 || automation == 0)
        {
            hasTimeouts = false;
            hr = Ole32.CoCreateInstance(
                in UiaInterop.CLSID_CUIAutomation, 0, Ole32.CLSCTX_INPROC_SERVER, in UiaInterop.IID_IUIAutomation, out automation);
            if (hr < 0 || automation == 0)
            {
                error = $"CoCreateInstance(CUIAutomation) failed with 0x{hr:X8}";
                return null;
            }
        }

        if (hasTimeouts)
        {
            int connection = ((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(automation, UiaInterop.Automation.PutConnectionTimeout))(automation, CallTimeoutMilliseconds);
            int transaction = ((delegate* unmanaged[Stdcall]<nint, uint, int>)Slot(automation, UiaInterop.Automation.PutTransactionTimeout))(automation, CallTimeoutMilliseconds);
            hasTimeouts = connection >= 0 && transaction >= 0;
        }

        nint cacheRequest = 0;
        hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(automation, UiaInterop.Automation.CreateCacheRequest))(automation, &cacheRequest);
        if (hr < 0 || cacheRequest == 0)
        {
            Marshal.Release(automation);
            error = $"IUIAutomation::CreateCacheRequest failed with 0x{hr:X8}";
            return null;
        }

        foreach (int property in s_cachedProperties)
        {
            hr = ((delegate* unmanaged[Stdcall]<nint, int, int>)Slot(cacheRequest, UiaInterop.CacheRequest.AddProperty))(cacheRequest, property);
            if (hr < 0)
            {
                Marshal.Release(cacheRequest);
                Marshal.Release(automation);
                error = $"IUIAutomationCacheRequest::AddProperty({property}) failed with 0x{hr:X8}";
                return null;
            }
        }

        return new UiaAutomation(automation, cacheRequest, hasTimeouts);
    }

    /// <summary>
    /// Registers <paramref name="handler"/> for focus changes on the whole desktop. Every element the
    /// handler receives carries the cached properties <see cref="UiaElement.ReadSnapshot"/> reads.
    /// </summary>
    /// <returns>The HRESULT of IUIAutomation::AddFocusChangedEventHandler.</returns>
    public int AddFocusChangedHandler(FocusChangedHandler handler)
    {
        nint unknown = s_comWrappers.GetOrCreateComInterfaceForObject(handler, CreateComInterfaceFlags.None);
        int hr = Marshal.QueryInterface(unknown, in UiaInterop.IID_IUIAutomationFocusChangedEventHandler, out nint handlerInterface);
        Marshal.Release(unknown);
        if (hr < 0)
        {
            return hr;
        }

        hr = ((delegate* unmanaged[Stdcall]<nint, nint, nint, int>)Slot(_automation, UiaInterop.Automation.AddFocusChangedEventHandler))(
            _automation, _cacheRequest, handlerInterface);
        if (hr < 0)
        {
            Marshal.Release(handlerInterface);
            return hr;
        }

        _handler = handlerInterface;
        return hr;
    }

    /// <summary>Removes the focus-changed registration. May take as long as the slowest application needs to answer.</summary>
    /// <returns>The HRESULT of IUIAutomation::RemoveFocusChangedEventHandler, or 0 when nothing was registered.</returns>
    public int RemoveFocusChangedHandler()
    {
        if (_handler == 0)
        {
            return 0;
        }

        int hr = ((delegate* unmanaged[Stdcall]<nint, nint, int>)Slot(_automation, UiaInterop.Automation.RemoveFocusChangedEventHandler))(_automation, _handler);
        Marshal.Release(_handler);
        _handler = 0;
        return hr;
    }

    /// <summary>The element with keyboard focus, with its properties cached, or null when UI Automation has none to offer.</summary>
    /// <param name="hresult">The HRESULT of the query.</param>
    public UiaElement? GetFocusedElement(out int hresult)
    {
        nint element = 0;
        hresult = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(_automation, UiaInterop.Automation.GetFocusedElementBuildCache))(
            _automation, _cacheRequest, &element);
        return hresult >= 0 && element != 0 ? new UiaElement(element) : null;
    }

    /// <summary>
    /// The element of a window, with its properties cached. Lets the probe tool check the element
    /// wrappers against real providers without moving the focus.
    /// </summary>
    /// <param name="hwnd">The window.</param>
    /// <param name="hresult">The HRESULT of the query.</param>
    public UiaElement? ElementFromHandle(nint hwnd, out int hresult)
    {
        nint element = 0;
        hresult = ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(_automation, UiaInterop.Automation.ElementFromHandleBuildCache))(
            _automation, hwnd, _cacheRequest, &element);
        return hresult >= 0 && element != 0 ? new UiaElement(element) : null;
    }

    /// <summary>
    /// The parent of <paramref name="element"/> in the control view, with its properties cached, or null
    /// at the top of the tree or when the application does not answer. Makes a cross-process call.
    /// </summary>
    /// <param name="element">The element; it stays owned by the caller.</param>
    public UiaElement? GetParent(UiaElement element) => Walk(element, UiaInterop.TreeWalker.GetParentElementBuildCache);

    /// <summary>
    /// The first child of <paramref name="element"/> in the control view, with its properties cached, or null.
    /// Lets the probe tool reach an element that has no window of its own. Makes a cross-process call.
    /// </summary>
    /// <param name="element">The element; it stays owned by the caller.</param>
    public UiaElement? GetFirstChild(UiaElement element) => Walk(element, UiaInterop.TreeWalker.GetFirstChildElementBuildCache);

    /// <summary>One step of the control view walker (vtable slot <paramref name="slot"/>), with the cache request.</summary>
    private UiaElement? Walk(UiaElement element, int slot)
    {
        if (_automation == 0 || element.Pointer == 0)
        {
            return null;
        }

        if (_controlViewWalker == 0)
        {
            nint walker = 0;
            int hr = ((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(_automation, UiaInterop.Automation.GetControlViewWalker))(_automation, &walker);
            if (hr < 0 || walker == 0)
            {
                if (walker != 0)
                {
                    Marshal.Release(walker);
                }

                return null;
            }

            _controlViewWalker = walker;
        }

        nint found = 0;
        int result = ((delegate* unmanaged[Stdcall]<nint, nint, nint, nint*, int>)Slot(_controlViewWalker, slot))(
            _controlViewWalker, element.Pointer, _cacheRequest, &found);
        if (result < 0 || found == 0)
        {
            if (found != 0)
            {
                Marshal.Release(found);
            }

            return null;
        }

        return new UiaElement(found);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        RemoveFocusChangedHandler();
        if (_controlViewWalker != 0)
        {
            Marshal.Release(_controlViewWalker);
            _controlViewWalker = 0;
        }

        if (_cacheRequest != 0)
        {
            Marshal.Release(_cacheRequest);
            _cacheRequest = 0;
        }

        if (_automation != 0)
        {
            Marshal.Release(_automation);
            _automation = 0;
        }
    }

    /// <summary>Reads the function pointer in vtable slot <paramref name="slot"/> of a COM interface pointer.</summary>
    internal static void* Slot(nint comObject, int slot) => (*(void***)comObject)[slot];
}

/// <summary>
/// The COM object UI Automation calls back. It only forwards the element pointer; all work happens
/// on the watcher's own thread so that UI Automation's event thread is never held up.
/// </summary>
[GeneratedComClass]
internal sealed partial class FocusChangedHandler : IUIAutomationFocusChangedEventHandler, IAgileObject
{
    private readonly Action<nint> _focusChanged;

    /// <summary>Creates the handler.</summary>
    /// <param name="focusChanged">
    /// Receives the IUIAutomationElement pointer of the newly focused element on a UI Automation
    /// thread. The pointer is valid during the call only; AddRef it to keep it.
    /// </param>
    public FocusChangedHandler(Action<nint> focusChanged) => _focusChanged = focusChanged;

    /// <inheritdoc />
    public int HandleFocusChangedEvent(nint sender)
    {
        try
        {
            if (sender != 0)
            {
                _focusChanged(sender);
            }
        }
        catch (Exception)
        {
            // Nothing a UI Automation thread could do about it; the next focus event gets a fresh chance.
        }

        return 0;
    }
}
