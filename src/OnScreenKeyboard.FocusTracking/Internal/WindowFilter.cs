using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// The windows the watcher must not react to: the keyboard itself (registered by the application)
/// and, unless switched off, every window of this process. Thread-safe.
/// </summary>
internal sealed class WindowFilter
{
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private readonly object _gate = new();
    private nint[] _ignored = [];
    private volatile bool _ignoreOwnProcess = true;

    /// <summary>Whether windows of this process are ignored as well.</summary>
    public bool IgnoreOwnProcess
    {
        get => _ignoreOwnProcess;
        set => _ignoreOwnProcess = value;
    }

    /// <summary>Adds a window; returns false when it was 0 or already registered.</summary>
    public bool Add(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        lock (_gate)
        {
            if (Array.IndexOf(_ignored, hwnd) >= 0)
            {
                return false;
            }

            _ignored = [.. _ignored, hwnd];
            return true;
        }
    }

    /// <summary>Removes a window; returns false when it was not registered.</summary>
    public bool Remove(nint hwnd)
    {
        lock (_gate)
        {
            int index = Array.IndexOf(_ignored, hwnd);
            if (index < 0)
            {
                return false;
            }

            _ignored = [.. _ignored[..index], .. _ignored[(index + 1)..]];
            return true;
        }
    }

    /// <summary>True when the process is this process and own windows are ignored.</summary>
    public bool IsIgnoredProcess(uint processId) => _ignoreOwnProcess && processId != 0 && processId == _ownProcessId;

    /// <summary>True when <paramref name="hwnd"/> is a registered window, lies inside one, or belongs to this process.</summary>
    public bool IsIgnoredWindow(nint hwnd)
    {
        if (hwnd == 0)
        {
            return false;
        }

        nint root = Win32Focus.RootOf(hwnd);
        foreach (nint ignored in Volatile.Read(ref _ignored))
        {
            if (ignored == hwnd || ignored == root || User32.IsChild(ignored, hwnd))
            {
                return true;
            }
        }

        return IsIgnoredProcess(Win32Focus.ProcessOf(hwnd));
    }

    /// <summary>True when a touch at <paramref name="point"/> lands on a registered window or on a window of this process.</summary>
    /// <remarks>
    /// Uses the same hit test the system routes input with, so the fully transparent parts of a
    /// layered keyboard window, which let a touch through to the application below, do not count.
    /// </remarks>
    public bool IsIgnoredAt(ScreenPoint point) =>
        IsIgnoredWindow(User32.WindowFromPoint(new POINT(point.X, point.Y)));
}
