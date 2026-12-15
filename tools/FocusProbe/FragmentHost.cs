using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using OnScreenKeyboard.FocusTracking;
using OnScreenKeyboard.FocusTracking.Internal;
using OnScreenKeyboard.FocusTracking.Interop;

namespace FocusProbe;

/// <summary>
/// A pop-up window of the probe that hosts a UI Automation fragment: a root and one Edit element without a
/// window of its own, like a WPF TextBox in a Popup. Lets the uia-check reach such an element without moving
/// the focus. The window is created, pumped and destroyed on the thread of the check's test controls.
/// </summary>
internal static unsafe class FragmentHost
{
    private const string ClassName = "FocusProbeFragmentHost";
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_GETOBJECT = 0x003D;
    private const int UiaRootObjectId = -25;

    private static readonly object s_gate = new();
    private static readonly Dictionary<nint, FragmentRoot> s_roots = [];
    private static bool s_classRegistered;

    /// <summary>
    /// Creates the pop-up window, owned by <paramref name="owner"/>, that does not take the focus and is not
    /// shown yet; its edit lies at <paramref name="edit"/> (screen pixels). With <paramref name="child"/> it is a
    /// visible child window of <paramref name="owner"/> instead (<paramref name="window"/> in the parent's client
    /// pixels). Returns 0 on failure.
    /// </summary>
    public static nint Create(nint owner, ScreenRect window, ScreenRect edit, bool child = false)
    {
        if (!EnsureClass())
        {
            return 0;
        }

        nint hwnd = child
            ? NativeMethods.CreateWindowExW(
                0, ClassName, "FocusProbe child window with a fragment",
                NativeMethods.WS_CHILD | NativeMethods.WS_VISIBLE, window.X, window.Y, window.Width, window.Height, owner, 0, 0, 0)
            : NativeMethods.CreateWindowExW(
                NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW, ClassName, "FocusProbe pop-up with a fragment",
                NativeMethods.WS_POPUP, window.X, window.Y, window.Width, window.Height, owner, 0, 0, 0);
        if (hwnd != 0)
        {
            FragmentRoot root = new(hwnd);
            root.Edit = new FragmentEdit(root, edit);
            lock (s_gate)
            {
                s_roots[hwnd] = root;
            }
        }

        return hwnd;
    }

    /// <summary>Copies an object's interface pointer for COM (AddRef'ed), or returns 0 for null.</summary>
    internal static nint PointerOf<T>(T? provider)
        where T : class =>
        provider is null ? 0 : (nint)ComInterfaceMarshaller<T>.ConvertToUnmanaged(provider);

    private static bool EnsureClass()
    {
        lock (s_gate)
        {
            if (s_classRegistered)
            {
                return true;
            }

            fixed (char* name = ClassName)
            {
                WNDCLASSEXW windowClass = new()
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProcedure,
                    lpszClassName = name,
                };

                const int ErrorClassAlreadyExists = 1410;
                s_classRegistered = User32.RegisterClassExW(&windowClass) != 0 || Marshal.GetLastPInvokeError() == ErrorClassAlreadyExists;
                return s_classRegistered;
            }
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            if (message == WM_GETOBJECT && (int)lParam == UiaRootObjectId)
            {
                FragmentRoot? root;
                lock (s_gate)
                {
                    s_roots.TryGetValue(hwnd, out root);
                }

                if (root is not null)
                {
                    nint provider = PointerOf<IRawElementProviderSimple>(root);
                    try
                    {
                        return NativeMethods.UiaReturnRawElementProvider(hwnd, wParam, lParam, provider);
                    }
                    finally
                    {
                        Marshal.Release(provider);
                    }
                }
            }
            else if (message == WM_DESTROY)
            {
                lock (s_gate)
                {
                    s_roots.Remove(hwnd);
                }

                // Lets UI Automation drop the provider it holds for the window.
                NativeMethods.UiaReturnRawElementProvider(hwnd, 0, 0, 0);
            }
        }
        catch (Exception)
        {
            // Nothing may cross into the system's message dispatcher.
        }

        return User32.DefWindowProcW(hwnd, message, wParam, lParam);
    }
}

/// <summary>A rectangle as UI Automation providers report it (UiaRect).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct UiaRect
{
    public double Left;
    public double Top;
    public double Width;
    public double Height;
}

/// <summary>IRawElementProviderSimple (UIAutomationCore.h), as a provider implements it.</summary>
[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
internal unsafe partial interface IRawElementProviderSimple
{
    [PreserveSig]
    int GetProviderOptions(int* options);

    [PreserveSig]
    int GetPatternProvider(int patternId, nint* provider);

    [PreserveSig]
    int GetPropertyValue(int propertyId, ComVariant* value);

    [PreserveSig]
    int GetHostRawElementProvider(nint* provider);
}

/// <summary>IRawElementProviderFragment (UIAutomationCore.h), as a provider implements it.</summary>
[GeneratedComInterface]
[Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
internal unsafe partial interface IRawElementProviderFragment
{
    [PreserveSig]
    int Navigate(int direction, nint* fragment);

    [PreserveSig]
    int GetRuntimeId(nint* runtimeId);

    [PreserveSig]
    int GetBoundingRectangle(UiaRect* rect);

    [PreserveSig]
    int GetEmbeddedFragmentRoots(nint* roots);

    [PreserveSig]
    int SetFocus();

    [PreserveSig]
    int GetFragmentRoot(nint* root);
}

/// <summary>IRawElementProviderFragmentRoot (UIAutomationCore.h), as a provider implements it.</summary>
[GeneratedComInterface]
[Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
internal unsafe partial interface IRawElementProviderFragmentRoot
{
    [PreserveSig]
    int ElementProviderFromPoint(double x, double y, nint* fragment);

    [PreserveSig]
    int GetFocus(nint* fragment);
}

/// <summary>The root of the fragment: stands for the pop-up window, whose own provider UI Automation adds.</summary>
/// <param name="hwnd">The pop-up window.</param>
[GeneratedComClass]
internal sealed unsafe partial class FragmentRoot(nint hwnd) : IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot
{
    private const int ServerSideProvider = 0x2;
    private const int NavigateFirstChild = 3;
    private const int NavigateLastChild = 4;

    /// <summary>The only child.</summary>
    public FragmentEdit? Edit { get; set; }

    public int GetProviderOptions(int* options)
    {
        *options = ServerSideProvider;
        return 0;
    }

    public int GetPatternProvider(int patternId, nint* provider)
    {
        *provider = 0;
        return 0;
    }

    public int GetPropertyValue(int propertyId, ComVariant* value)
    {
        // Everything else comes from the window's own provider.
        *value = propertyId == UiaIds.NameProperty ? ComVariant.Create("FocusProbe fragment root") : default;
        return 0;
    }

    public int GetHostRawElementProvider(nint* provider)
    {
        *provider = NativeMethods.UiaHostProviderFromHwnd(hwnd, out nint host) >= 0 ? host : 0;
        return 0;
    }

    public int Navigate(int direction, nint* fragment)
    {
        *fragment = direction is NavigateFirstChild or NavigateLastChild ? FragmentHost.PointerOf<IRawElementProviderFragment>(Edit) : 0;
        return 0;
    }

    public int GetRuntimeId(nint* runtimeId)
    {
        // The root of a fragment hosted in a window: UI Automation takes the window's runtime id.
        *runtimeId = 0;
        return 0;
    }

    public int GetBoundingRectangle(UiaRect* rect)
    {
        *rect = User32.GetWindowRect(hwnd, out RECT window)
            ? new UiaRect { Left = window.Left, Top = window.Top, Width = window.Right - window.Left, Height = window.Bottom - window.Top }
            : default;
        return 0;
    }

    public int GetEmbeddedFragmentRoots(nint* roots)
    {
        *roots = 0;
        return 0;
    }

    public int SetFocus() => 0;

    public int GetFragmentRoot(nint* root)
    {
        *root = FragmentHost.PointerOf<IRawElementProviderFragmentRoot>(this);
        return 0;
    }

    public int ElementProviderFromPoint(double x, double y, nint* fragment)
    {
        *fragment = 0;
        return 0;
    }

    public int GetFocus(nint* fragment)
    {
        *fragment = 0;
        return 0;
    }
}

/// <summary>An editable text element without a window of its own, inside <see cref="FragmentRoot"/>.</summary>
/// <param name="root">The fragment root, its parent.</param>
/// <param name="bounds">Its rectangle in screen pixels.</param>
[GeneratedComClass]
internal sealed unsafe partial class FragmentEdit(FragmentRoot root, ScreenRect bounds) : IRawElementProviderSimple, IRawElementProviderFragment
{
    private const int ServerSideProvider = 0x2;
    private const int NavigateParent = 0;
    private const int UiaAppendRuntimeId = 3;

    public int GetProviderOptions(int* options)
    {
        *options = ServerSideProvider;
        return 0;
    }

    public int GetPatternProvider(int patternId, nint* provider)
    {
        *provider = 0;
        return 0;
    }

    public int GetPropertyValue(int propertyId, ComVariant* value)
    {
        *value = propertyId switch
        {
            UiaIds.ControlTypeProperty => ComVariant.Create(UiaIds.Edit),
            UiaIds.NameProperty => ComVariant.Create("fragment edit"),
            UiaIds.ClassNameProperty => ComVariant.Create("FocusProbeFragmentEdit"),
            UiaIds.FrameworkIdProperty => ComVariant.Create("WPF"),
            UiaIds.ProcessIdProperty => ComVariant.Create(Environment.ProcessId),
            UiaIds.IsKeyboardFocusableProperty => ComVariant.Create(true),
            UiaIds.IsEnabledProperty => ComVariant.Create(true),
            UiaIds.HasKeyboardFocusProperty => ComVariant.Create(false),
            _ => default,
        };
        return 0;
    }

    public int GetHostRawElementProvider(nint* provider)
    {
        *provider = 0;
        return 0;
    }

    public int Navigate(int direction, nint* fragment)
    {
        *fragment = direction == NavigateParent ? FragmentHost.PointerOf<IRawElementProviderFragment>(root) : 0;
        return 0;
    }

    public int GetRuntimeId(nint* runtimeId)
    {
        nint array = NativeMethods.SafeArrayCreateVector(NativeMethods.VT_I4, 0, 2);
        if (array != 0 && OleAut32.SafeArrayAccessData(array, out void* data) >= 0)
        {
            ((int*)data)[0] = UiaAppendRuntimeId;
            ((int*)data)[1] = 1;
            OleAut32.SafeArrayUnaccessData(array);
        }

        *runtimeId = array;
        return 0;
    }

    public int GetBoundingRectangle(UiaRect* rect)
    {
        *rect = new UiaRect { Left = bounds.X, Top = bounds.Y, Width = bounds.Width, Height = bounds.Height };
        return 0;
    }

    public int GetEmbeddedFragmentRoots(nint* roots)
    {
        *roots = 0;
        return 0;
    }

    public int SetFocus() => 0;

    public int GetFragmentRoot(nint* fragmentRoot)
    {
        *fragmentRoot = FragmentHost.PointerOf<IRawElementProviderFragmentRoot>(root);
        return 0;
    }
}
