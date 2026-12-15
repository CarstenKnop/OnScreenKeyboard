using System.Runtime.InteropServices;

namespace OnScreenKeyboard.EmojiRendering.Interop;

/// <summary>
/// Hand-written bindings for the part of the Windows Imaging Component the emoji renderer uses: an
/// in-memory bitmap for Direct2D to draw into, and read access to its pixels.
/// </summary>
/// <remarks>
/// Vtable slot numbers were taken from the C vtable structures (<c>IWICImagingFactoryVtbl</c>,
/// <c>IWICBitmapVtbl</c>, <c>IWICBitmapLockVtbl</c>) in the Windows SDK 10.0.26100.0 header
/// <c>wincodec.h</c>.
/// </remarks>
internal static unsafe partial class Wic
{
    // IWICImagingFactory, slots 3-27.
    private const int ImagingFactoryCreateBitmap = 17;

    // IWICBitmap : IWICBitmapSource, slots 8-10; IWICBitmapSource has 3-7.
    private const int BitmapLock = 8;

    // IWICBitmapLock, slots 3-6.
    private const int BitmapLockGetStride = 4;
    private const int BitmapLockGetDataPointer = 5;

    private const uint ClsctxInprocServer = 0x1;   // CLSCTX_INPROC_SERVER
    private const int BitmapCacheOnLoad = 0x2;     // WICBitmapCacheOnLoad
    private const uint BitmapLockRead = 0x1;       // WICBitmapLockRead

    private static readonly Guid ImagingFactoryClassId = new("317d06e8-5f24-433d-bdf7-79ce68d8abc2"); // CLSID_WICImagingFactory2
    private static readonly Guid ImagingFactoryId = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");      // IID_IWICImagingFactory
    private static readonly Guid PixelFormat32bppPbgra = new("6fddc324-4e03-4bfe-b185-3d77768dc910"); // GUID_WICPixelFormat32bppPBGRA

    /// <summary><c>WICRect</c>.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int X;
        public int Y;
        public int Width;
        public int Height;
    }

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoCreateInstance(Guid* classId, void* outer, uint classContext, Guid* interfaceId, nint* instance);

    /// <summary>
    /// Creates the WIC imaging factory. The factory is an in-process, free-threaded object, so the pointer
    /// is a direct one in every apartment. <c>CoCreateInstance</c> needs a thread that belongs to an
    /// apartment: the .NET runtime initialises COM on every thread it starts, and a thread that enters from
    /// native code without doing so is part of the process's implicit multithreaded apartment, which the
    /// runtime's own threads keep in existence.
    /// </summary>
    public static nint CreateFactory()
    {
        Guid classId = ImagingFactoryClassId;
        Guid interfaceId = ImagingFactoryId;
        nint factory;
        int hr = CoCreateInstance(&classId, null, ClsctxInprocServer, &interfaceId, &factory);
        Com.ThrowIfFailed(hr, "CoCreateInstance(CLSID_WICImagingFactory2)");
        return factory;
    }

    /// <summary>Creates an in-memory bitmap of premultiplied BGRA pixels (32bppPBGRA).</summary>
    public static nint CreateBitmap(nint factory, int width, int height)
    {
        Guid pixelFormat = PixelFormat32bppPbgra;
        nint bitmap;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, uint, uint, Guid*, int, nint*, int>)Com.Slot(factory, ImagingFactoryCreateBitmap))(
            factory, (uint)width, (uint)height, &pixelFormat, BitmapCacheOnLoad, &bitmap);
        Com.ThrowIfFailed(hr, "IWICImagingFactory::CreateBitmap");
        return bitmap;
    }

    /// <summary>
    /// Locks the whole bitmap for reading. The pixels stay addressable until the returned
    /// <c>IWICBitmapLock</c> is released.
    /// </summary>
    /// <param name="bitmap">The bitmap to lock.</param>
    /// <param name="width">Width of the bitmap in pixels.</param>
    /// <param name="height">Height of the bitmap in pixels.</param>
    /// <param name="data">Receives the address of the top-left pixel.</param>
    /// <param name="stride">Receives the number of bytes per row.</param>
    /// <returns>The lock object; the caller must release it.</returns>
    public static nint LockForRead(nint bitmap, int width, int height, out byte* data, out int stride)
    {
        Rect everything = new() { Width = width, Height = height };
        nint bitmapLock;
        int hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, Rect*, uint, nint*, int>)Com.Slot(bitmap, BitmapLock))(
            bitmap, &everything, BitmapLockRead, &bitmapLock);
        Com.ThrowIfFailed(hr, "IWICBitmap::Lock");
        try
        {
            uint rowBytes;
            hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, uint*, int>)Com.Slot(bitmapLock, BitmapLockGetStride))(
                bitmapLock, &rowBytes);
            Com.ThrowIfFailed(hr, "IWICBitmapLock::GetStride");

            uint bufferSize;
            byte* buffer;
            hr = ((delegate* unmanaged[Stdcall, MemberFunction]<nint, uint*, byte**, int>)Com.Slot(bitmapLock, BitmapLockGetDataPointer))(
                bitmapLock, &bufferSize, &buffer);
            Com.ThrowIfFailed(hr, "IWICBitmapLock::GetDataPointer");

            data = buffer;
            stride = (int)rowBytes;
            return bitmapLock;
        }
        catch
        {
            Com.Release(ref bitmapLock);
            throw;
        }
    }
}
