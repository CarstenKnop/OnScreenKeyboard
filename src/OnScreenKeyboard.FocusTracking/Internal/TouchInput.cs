using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using OnScreenKeyboard.FocusTracking.Interop;

namespace OnScreenKeyboard.FocusTracking.Internal;

/// <summary>
/// The touch thread: a message-only window that receives the Raw Input of every touch screen and
/// pen while other applications have the focus (RIDEV_INPUTSINK), and the <see cref="ContactTracker"/>
/// that turns the reports into gestures. No hook is installed and no input is swallowed or delayed.
/// </summary>
internal sealed unsafe class TouchInput
{
    private const string WindowClassName = "OnScreenKeyboard.FocusTracking.RawInputSink";
    private const int MaxRawInputSize = 1 << 20;

    private static readonly object s_classGate = new();
    private static bool s_classRegistered;

    [ThreadStatic]
    private static TouchInput? t_current;

    private readonly Action<string> _log;
    private readonly Thread _thread;
    private readonly object _stopGate = new();
    private readonly ManualResetEvent _stop = new(false);
    private readonly Dictionary<nint, HidDigitizer?> _digitizers = [];
    private readonly List<ContactSample> _contacts = [];

    private bool _stopDisposed;
    private byte[] _buffer = new byte[1024];
    private volatile int _state = (int)WatcherComponentState.Stopped;

    /// <summary>Creates the touch input source; nothing happens before <see cref="Start"/>.</summary>
    /// <param name="filter">Tells which windows are the keyboard's own.</param>
    /// <param name="gestureEnded">Called on the touch thread when the last contact of a gesture lifted.</param>
    /// <param name="startedElsewhere">Called on the touch thread once a gesture is known to have started on another window than the keyboard.</param>
    /// <param name="log">Receives diagnostic lines; called on the touch thread.</param>
    public TouchInput(WindowFilter filter, Action<TouchGesture> gestureEnded, Action<TouchGesture> startedElsewhere, Action<string> log)
        : this(
            new ContactTracker(
                Win32Focus.CursorPosition, filter.IsIgnoredAt, Win32Focus.TapTolerance, gestureEnded, startedElsewhere, Win32Focus.RootAt, Win32Focus.FieldMargin),
            log)
    {
    }

    /// <summary>Creates the touch input source around a given tracker (the probe tool's self-test); nothing happens before <see cref="Start"/>.</summary>
    /// <param name="tracker">Receives the parsed reports.</param>
    /// <param name="log">Receives diagnostic lines; called on the touch thread.</param>
    internal TouchInput(ContactTracker tracker, Action<string> log)
    {
        _log = log;
        Tracker = tracker;
        _thread = new Thread(Run) { IsBackground = true, Name = "OnScreenKeyboard touch input" };
    }

    /// <summary>The gestures seen so far; <see cref="ContactTracker.Recent"/> may be read from any thread.</summary>
    public ContactTracker Tracker { get; }

    /// <summary>Whether Raw Input is registered.</summary>
    public WatcherComponentState State => (WatcherComponentState)_state;

    /// <summary>Starts the touch thread.</summary>
    public void Start()
    {
        _state = (int)WatcherComponentState.Starting;
        _thread.Start();
    }

    /// <summary>Asks the touch thread to end; does not wait for it.</summary>
    public void RequestStop()
    {
        lock (_stopGate)
        {
            if (!_stopDisposed)
            {
                _stop.Set();
            }
        }
    }

    /// <summary>Waits for the touch thread to end, unless called on that thread.</summary>
    /// <returns>True when the thread has ended.</returns>
    public bool Join(TimeSpan timeout) =>
        Thread.CurrentThread == _thread ? false : _thread.Join(timeout < TimeSpan.Zero ? TimeSpan.Zero : timeout);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WindowProcedure(nint hwnd, uint message, nuint wParam, nint lParam)
    {
        try
        {
            TouchInput? current = t_current;
            if (current is not null)
            {
                if (message == User32.WM_INPUT)
                {
                    current.OnInput(lParam);
                }
                else if (message == User32.WM_INPUT_DEVICE_CHANGE)
                {
                    current.OnDeviceChange(wParam, lParam);
                }
            }
        }
        catch (Exception)
        {
            // An exception must not cross into the system's message dispatcher; the next report gets a fresh chance.
        }

        // WM_INPUT has to reach DefWindowProc so that the system releases the raw input data.
        return User32.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    private static bool EnsureWindowClass(nint instance, out int error)
    {
        lock (s_classGate)
        {
            error = 0;
            if (s_classRegistered)
            {
                return true;
            }

            fixed (char* className = WindowClassName)
            {
                WNDCLASSEXW windowClass = new()
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&WindowProcedure,
                    hInstance = instance,
                    lpszClassName = className,
                };

                if (User32.RegisterClassExW(&windowClass) == 0)
                {
                    error = Marshal.GetLastPInvokeError();
                    if (error != User32.ERROR_CLASS_ALREADY_EXISTS)
                    {
                        return false;
                    }
                }
            }

            s_classRegistered = true;
            return true;
        }
    }

    private void Run()
    {
        nint window = 0;
        bool registered = false;
        try
        {
            // Cursor positions and window rectangles are compared in physical pixels, whatever
            // the DPI awareness of the hosting process.
            User32.SetThreadDpiAwarenessContext(User32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);

            window = CreateSinkWindow();
            registered = window != 0 && Register(window);
            _state = (int)(registered ? WatcherComponentState.Running : WatcherComponentState.Failed);
            if (registered)
            {
                t_current = this;
                PumpMessages();
            }
            else
            {
                // Nothing to pump: stay alive until asked to stop so that Stop sees the same thread life cycle.
                _stop.WaitOne();
            }
        }
        catch (Exception ex)
        {
            _state = (int)WatcherComponentState.Failed;
            _log($"touch: thread failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            t_current = null;
            Cleanup(window, registered);
            _state = (int)WatcherComponentState.Stopped;
        }
    }

    private nint CreateSinkWindow()
    {
        nint instance = Kernel32.GetModuleHandleW(null);
        if (!EnsureWindowClass(instance, out int classError))
        {
            _log($"touch: RegisterClassEx failed with error {classError}; touch detection is off");
            return 0;
        }

        nint window;
        fixed (char* className = WindowClassName)
        {
            window = User32.CreateWindowExW(0, className, null, 0, 0, 0, 0, 0, User32.HWND_MESSAGE, 0, instance, 0);
        }

        if (window == 0)
        {
            _log($"touch: CreateWindowEx(HWND_MESSAGE) failed with error {Marshal.GetLastPInvokeError()}; touch detection is off");
        }

        return window;
    }

    private bool Register(nint window)
    {
        const uint Flags = User32.RIDEV_INPUTSINK | User32.RIDEV_DEVNOTIFY;
        RAWINPUTDEVICE* devices = stackalloc RAWINPUTDEVICE[2];
        devices[0] = new RAWINPUTDEVICE { usUsagePage = Hid.PageDigitizer, usUsage = Hid.UsageTouchScreen, dwFlags = Flags, hwndTarget = window };
        devices[1] = new RAWINPUTDEVICE { usUsagePage = Hid.PageDigitizer, usUsage = Hid.UsagePen, dwFlags = Flags, hwndTarget = window };
        if (User32.RegisterRawInputDevices(devices, 2, (uint)sizeof(RAWINPUTDEVICE)))
        {
            _log($"touch: RegisterRawInputDevices succeeded (touch screen 0x0D/0x04 and pen 0x0D/0x02, RIDEV_INPUTSINK, message-only window 0x{window:X})");
            return true;
        }

        _log($"touch: RegisterRawInputDevices failed with error {Marshal.GetLastPInvokeError()}; touch detection is off");
        return false;
    }

    private void PumpMessages()
    {
        nint stopHandle = _stop.SafeWaitHandle.DangerousGetHandle();
        while (true)
        {
            uint timeout = User32.INFINITE;
            if (Tracker.NextTick is { } due)
            {
                double milliseconds = (due - Clock.Now).TotalMilliseconds;
                timeout = milliseconds <= 0 ? 0 : (uint)Math.Min(milliseconds + 1, 60_000);
            }

            uint result = User32.MsgWaitForMultipleObjectsEx(1, &stopHandle, timeout, User32.QS_ALLINPUT, User32.MWMO_INPUTAVAILABLE);
            if (result is User32.WAIT_OBJECT_0 or User32.WAIT_FAILED)
            {
                return;
            }

            while (User32.PeekMessageW(out MSG message, 0, 0, 0, User32.PM_REMOVE))
            {
                if (message.message == User32.WM_QUIT)
                {
                    return;
                }

                User32.DispatchMessageW(in message);
            }

            Tracker.Tick(Clock.Now);
        }
    }

    private void Cleanup(nint window, bool registered)
    {
        try
        {
            if (registered)
            {
                RAWINPUTDEVICE* devices = stackalloc RAWINPUTDEVICE[2];
                devices[0] = new RAWINPUTDEVICE { usUsagePage = Hid.PageDigitizer, usUsage = Hid.UsageTouchScreen, dwFlags = User32.RIDEV_REMOVE };
                devices[1] = new RAWINPUTDEVICE { usUsagePage = Hid.PageDigitizer, usUsage = Hid.UsagePen, dwFlags = User32.RIDEV_REMOVE };
                User32.RegisterRawInputDevices(devices, 2, (uint)sizeof(RAWINPUTDEVICE));
            }

            if (window != 0)
            {
                User32.DestroyWindow(window);
            }

            foreach (HidDigitizer? digitizer in _digitizers.Values)
            {
                digitizer?.Dispose();
            }

            _digitizers.Clear();
        }
        finally
        {
            lock (_stopGate)
            {
                _stopDisposed = true;
                _stop.Dispose();
            }
        }
    }

    private void OnInput(nint rawInputHandle)
    {
        uint headerSize = (uint)sizeof(RAWINPUTHEADER);
        uint size = 0;
        if (User32.GetRawInputData(rawInputHandle, User32.RID_INPUT, null, ref size, headerSize) != 0
            || size < headerSize + (2 * sizeof(uint))
            || size > MaxRawInputSize)
        {
            return;
        }

        if (_buffer.Length < size)
        {
            _buffer = new byte[size];
        }

        fixed (byte* data = _buffer)
        {
            uint copied = User32.GetRawInputData(rawInputHandle, User32.RID_INPUT, data, ref size, headerSize);
            if (copied == uint.MaxValue || copied < headerSize + (2 * sizeof(uint)))
            {
                return;
            }

            RAWINPUTHEADER* header = (RAWINPUTHEADER*)data;
            if (header->dwType != User32.RIM_TYPEHID)
            {
                return;
            }

            // RAWHID: DWORD dwSizeHid, DWORD dwCount, then dwCount reports of dwSizeHid bytes each.
            uint reportSize = *(uint*)(data + headerSize);
            uint reportCount = *(uint*)(data + headerSize + sizeof(uint));
            byte* reports = data + headerSize + (2 * sizeof(uint));
            if (reportSize == 0 || (ulong)reportSize * reportCount > copied - headerSize - (2 * sizeof(uint)))
            {
                return;
            }

            nint device = header->hDevice;
            Deliver(device, GetDigitizer(device), reports, reportSize, reportCount, Clock.Now);
        }
    }

    /// <summary>Hands the reports of one WM_INPUT message to the tracker, telling it whether the device is a pen.</summary>
    /// <param name="device">The raw input device handle.</param>
    /// <param name="reader">Reads the device's reports; null when its reports cannot be parsed.</param>
    /// <param name="reports">The reports, one after the other.</param>
    /// <param name="reportSize">The size of one report in bytes.</param>
    /// <param name="reportCount">How many reports there are.</param>
    /// <param name="now">The current time.</param>
    internal void Deliver(nint device, IContactReader? reader, byte* reports, uint reportSize, uint reportCount, TimeSpan now)
    {
        for (uint i = 0; i < reportCount; i++)
        {
            if (reader is null)
            {
                Tracker.Activity(device, now);
            }
            else if (reader.TryParse(reports + (i * reportSize), reportSize, now, _contacts, out bool allLifted))
            {
                Tracker.Report(device, CollectionsMarshal.AsSpan(_contacts), allLifted, now, reader.IsPen);
            }
        }
    }

    private void OnDeviceChange(nuint change, nint device)
    {
        if (change is not (User32.GIDC_ARRIVAL or User32.GIDC_REMOVAL))
        {
            return;
        }

        // A handle may be reused for another device: forget what was known about it either way.
        if (_digitizers.Remove(device, out HidDigitizer? digitizer))
        {
            digitizer?.Dispose();
        }

        if (change == User32.GIDC_REMOVAL)
        {
            Tracker.RemoveDevice(device, Clock.Now);
        }
    }

    private HidDigitizer? GetDigitizer(nint device)
    {
        if (_digitizers.TryGetValue(device, out HidDigitizer? digitizer))
        {
            return digitizer;
        }

        digitizer = HidDigitizer.TryCreate(device);
        _digitizers.Add(device, digitizer);
        _log(digitizer is null
            ? $"touch: first report from device 0x{device:X}; its report descriptor could not be read, so it counts as touched while it sends reports"
            : $"touch: first report from {(digitizer.IsPen ? "pen" : "touch screen")} 0x{device:X} ({digitizer.ContactSlots} contact slot(s) per report)");
        return digitizer;
    }
}
