using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OnScreenKeyboard.Docking;
using static DockProbe.NativeMethods;

namespace DockProbe;

/// <summary>
/// A borderless coloured strip that stands in for the keyboard window: <c>WS_POPUP</c> with
/// <c>WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW</c>, shown with <c>SW_SHOWNOACTIVATE</c>.
/// It forwards every window message to its <see cref="AppBarDock"/>, moves itself when the dock reports
/// new bounds, and counts what happens so that the probe can check for negotiation loops.
/// </summary>
internal sealed unsafe class StripWindow : IDisposable
{
    /// <summary>Windows by handle; only touched on the thread that owns the windows.</summary>
    private static readonly Dictionary<nint, StripWindow> s_byHandle = [];

    /// <summary>Every live strip; guarded by its own lock because the watchdog reads it from a timer thread.</summary>
    private static readonly List<StripWindow> s_all = [];

    private readonly string _className;
    private readonly nint _instance;
    private readonly nint _brush;
    private bool _windowDestroyed;
    private bool _disposed;

    /// <summary>Creates the window, hidden, at the given position.</summary>
    /// <param name="name">A short name for the log lines.</param>
    /// <param name="colorRef">The fill colour as a Win32 <c>COLORREF</c> (0x00BBGGRR).</param>
    /// <param name="bounds">The initial position in physical screen pixels.</param>
    public StripWindow(string name, uint colorRef, PixelRect bounds)
    {
        Name = name;
        _className = $"DockProbe.Strip.{name}";
        _instance = GetModuleHandleW(null);
        _brush = CreateSolidBrush(colorRef);

        fixed (char* className = _className)
        {
            WNDCLASSEXW windowClass = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&WindowProc,
                hInstance = _instance,
                hCursor = LoadCursorW(0, IDC_ARROW),
                hbrBackground = _brush,
                lpszClassName = className,
            };
            if (RegisterClassExW(ref windowClass) == 0)
            {
                throw new Win32Exception();
            }
        }

        Handle = CreateWindowExW(
            WS_EX_NOACTIVATE | WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
            _className,
            "DockProbe",
            WS_POPUP,
            bounds.X,
            bounds.Y,
            bounds.Width,
            bounds.Height,
            0,
            0,
            _instance,
            0);
        if (Handle == 0)
        {
            throw new Win32Exception();
        }

        Dock = new AppBarDock(Handle);
        Dock.BoundsChanged += OnBoundsChanged;
        Dock.FullScreenAppChanged += OnFullScreenAppChanged;

        s_byHandle.Add(Handle, this);
        lock (s_all)
        {
            s_all.Add(this);
        }
    }

    /// <summary>The first exception thrown while a window message was handled, if any.</summary>
    public static Exception? MessageFailure { get; private set; }

    /// <summary>The name used in log lines.</summary>
    public string Name { get; }

    /// <summary>The window handle.</summary>
    public nint Handle { get; }

    /// <summary>The dock under test for this window.</summary>
    public AppBarDock Dock { get; }

    /// <summary>Number of <see cref="AppBarDock.BoundsChanged"/> events received.</summary>
    public int BoundsChangedCount { get; private set; }

    /// <summary>Number of <see cref="AppBarDock.FullScreenAppChanged"/> events received.</summary>
    public int FullScreenAppChangedCount { get; private set; }

    /// <summary>Number of messages <see cref="AppBarDock.HandleMessage"/> claimed as the appbar callback.</summary>
    public int CallbackCount { get; private set; }

    /// <summary>Number of <c>WM_WINDOWPOSCHANGED</c> messages received.</summary>
    public int WindowPosChangedCount { get; private set; }

    /// <summary>Number of <c>WM_SETTINGCHANGE</c> messages with <c>SPI_SETWORKAREA</c> received.</summary>
    public int WorkAreaChangedCount { get; private set; }

    /// <summary>The window rectangle as the system reports it.</summary>
    public PixelRect WindowRect
    {
        get
        {
            GetWindowRect(Handle, out RECT rect);
            return new PixelRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
        }
    }

    /// <summary>
    /// Sends <c>ABM_REMOVE</c> for every live strip. Callable from any thread; used when the probe has to
    /// give up, so that the work area is given back before the process ends.
    /// </summary>
    public static void UndockAll()
    {
        StripWindow[] windows;
        lock (s_all)
        {
            windows = [.. s_all];
        }

        foreach (StripWindow window in windows)
        {
            window.Dock.Undock();
        }
    }

    /// <summary>Shows the window without activating it.</summary>
    public void ShowNoActivate() => ShowWindow(Handle, SW_SHOWNOACTIVATE);

    /// <summary>Hides the window.</summary>
    public void Hide() => ShowWindow(Handle, SW_HIDE);

    /// <summary>Moves and sizes the window without activating it or changing its z-order.</summary>
    public void MoveTo(PixelRect bounds) =>
        SetWindowPos(Handle, 0, bounds.X, bounds.Y, bounds.Width, bounds.Height, SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_NOACTIVATE);

    /// <summary>
    /// Destroys the window without undocking first, so that <c>WM_DESTROY</c> reaches the dock while it is
    /// still registered.
    /// </summary>
    public void DestroyWindowOnly()
    {
        if (_windowDestroyed)
        {
            return;
        }

        _windowDestroyed = true;
        DestroyWindow(Handle);
        s_byHandle.Remove(Handle);
    }

    /// <summary>Undocks, destroys the window and releases its window class and brush.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Dock.Dispose();
        DestroyWindowOnly();
        lock (s_all)
        {
            s_all.Remove(this);
        }

        UnregisterClassW(_className, _instance);
        DeleteObject(_brush);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        try
        {
            if (s_byHandle.TryGetValue(hwnd, out StripWindow? window) && window.OnMessage(msg, wParam, lParam))
            {
                return 0;
            }
        }
        catch (Exception ex)
        {
            MessageFailure ??= ex;
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    /// <summary>Forwards the message to the dock, as the keyboard window does for every message it receives.</summary>
    /// <returns><see langword="true"/> when the dock claimed the message as its callback.</returns>
    private bool OnMessage(uint msg, nint wParam, nint lParam)
    {
        if (msg == WM_WINDOWPOSCHANGED)
        {
            WindowPosChangedCount++;
        }
        else if (msg == WM_SETTINGCHANGE && wParam == (nint)SPI_SETWORKAREA)
        {
            WorkAreaChangedCount++;
        }

        if (!Dock.HandleMessage(unchecked((int)msg), wParam, lParam))
        {
            return false;
        }

        CallbackCount++;
        Console.WriteLine($"  [{Name}] t={Program.ElapsedMs} ms appbar callback: notification {wParam}, lParam {lParam}");
        return true;
    }

    private void OnBoundsChanged(PixelRect bounds)
    {
        BoundsChangedCount++;
        Console.WriteLine($"  [{Name}] t={Program.ElapsedMs} ms BoundsChanged #{BoundsChangedCount}: {Program.Format(bounds)}");
        MoveTo(bounds);
    }

    private void OnFullScreenAppChanged(bool open)
    {
        FullScreenAppChangedCount++;
        Console.WriteLine($"  [{Name}] t={Program.ElapsedMs} ms FullScreenAppChanged: {open}");
    }
}
