using System.Runtime.InteropServices;

// Every DLL this assembly imports from is part of Windows: look for them in System32 only, never in the program's
// folder or the current directory. (The imports in this folder also say so one by one.)
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace OnScreenKeyboard.EmojiRendering.Interop;

/// <summary>
/// The few pieces of plain COM every wrapper in this folder needs: vtable slot lookup, <c>IUnknown</c> calls
/// and HRESULT checking.
/// </summary>
/// <remarks>
/// COM objects are held as raw interface pointers (<see cref="nint"/>) and called through their vtables with
/// unmanaged function pointers. There are no runtime callable wrappers, so nothing here depends on the
/// apartment of the calling thread and every reference is released deterministically.
/// </remarks>
internal static unsafe class Com
{
    /// <summary><c>E_NOINTERFACE</c>.</summary>
    public const int NoInterface = unchecked((int)0x80004002);

    /// <summary><c>IID_IUnknown</c>.</summary>
    public static readonly Guid IUnknownId = new("00000000-0000-0000-C000-000000000046");

    // IUnknown vtable slots (unknwn.h).
    private const int QueryInterfaceSlot = 0;
    private const int ReleaseSlot = 2;

    /// <summary>Reads the function pointer stored in slot <paramref name="index"/> of the object's vtable.</summary>
    public static void* Slot(nint instance, int index) => (*(void***)instance)[index];

    /// <summary>Calls <c>IUnknown::QueryInterface</c> and throws when the interface is not supported.</summary>
    /// <returns>A new reference the caller must release.</returns>
    public static nint QueryInterface(nint instance, Guid interfaceId, string interfaceName)
    {
        nint result;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, Guid*, nint*, int>)Slot(instance, QueryInterfaceSlot))(
            instance, &interfaceId, &result);
        ThrowIfFailed(hr, $"QueryInterface({interfaceName})");
        return result;
    }

    /// <summary>Releases the reference held in <paramref name="instance"/>, if any, and clears the variable.</summary>
    public static void Release(ref nint instance)
    {
        nint pointer = instance;
        if (pointer == 0)
        {
            return;
        }

        instance = 0;
        ((delegate* unmanaged[Stdcall, MemberFunction]<nint, uint>)Slot(pointer, ReleaseSlot))(pointer);
    }

    /// <summary>Throws a <see cref="COMException"/> naming <paramref name="api"/> when <paramref name="hr"/> is a failure code.</summary>
    public static void ThrowIfFailed(int hr, string api)
    {
        if (hr < 0)
        {
            throw new COMException($"{api} failed with HRESULT 0x{hr:X8}.", hr);
        }
    }
}
