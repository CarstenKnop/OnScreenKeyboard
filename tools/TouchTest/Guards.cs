using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>What the access token of a process says: for the report and for the elevation rules of the installed checks.</summary>
/// <param name="UiAccess">TokenUIAccess: the process may drive windows of a higher integrity level; null when not readable.</param>
/// <param name="Integrity">The mandatory integrity level (0x2000 medium, 0x3000 high); null when not readable.</param>
/// <param name="ElevationType">TOKEN_ELEVATION_TYPE: 1 default, 2 full (elevated), 3 limited; null when not readable.</param>
/// <param name="Elevated">TokenElevation; null when not readable.</param>
/// <param name="Problem">Why the token could not be read, or null.</param>
internal sealed record TokenInfo(bool? UiAccess, uint? Integrity, int? ElevationType, bool? Elevated, string? Problem)
{
    /// <summary>The token of this process.</summary>
    public static TokenInfo OfCurrentProcess() => Read(GetCurrentProcess());

    /// <summary>
    /// The token of another process. A process of the same user at a higher integrity level can be opened for
    /// PROCESS_QUERY_LIMITED_INFORMATION, but its token may still refuse TOKEN_QUERY: then <see cref="Problem"/> says so.
    /// </summary>
    public static TokenInfo OfProcess(uint processId)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            return Unreadable("OpenProcess", Marshal.GetLastPInvokeError());
        }

        try
        {
            return Read(process);
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>
    /// The account (user SID) of another process's token, or null when it cannot be read (a process of another account
    /// usually refuses).
    /// </summary>
    public static SecurityIdentifier? UserOf(uint processId)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            if (!OpenProcessToken(process, TOKEN_QUERY, out nint token))
            {
                return null;
            }

            try
            {
                return TokenUser(token);
            }
            finally
            {
                _ = CloseHandle(token);
            }
        }
        finally
        {
            _ = CloseHandle(process);
        }
    }

    /// <summary>The name of an integrity level, with its value: "high (0x3000)".</summary>
    public static string IntegrityName(uint? level)
    {
        if (level is not { } value)
        {
            return "unknown";
        }

        string name = value switch
        {
            < 0x1000 => "untrusted",
            < 0x2000 => "low",
            < 0x3000 => "medium",
            < 0x4000 => "high",
            _ => "system",
        };
        return string.Create(CultureInfo.InvariantCulture, $"{name} (0x{value:X4})");
    }

    /// <summary>One line for the report.</summary>
    public string Describe()
    {
        if (Problem != null)
        {
            return "the access token could not be read: " + Problem;
        }

        string elevationType = ElevationType switch
        {
            1 => "default (no split token: UAC off or not an administrator)",
            2 => "full (elevated)",
            3 => "limited (the filtered token of an administrator)",
            null => "unknown",
            _ => string.Create(CultureInfo.InvariantCulture, $"{ElevationType}"),
        };
        return $"UI access {YesNo(UiAccess)}, integrity {IntegrityName(Integrity)}, elevation type {elevationType}, elevated {YesNo(Elevated)}";
    }

    private static string YesNo(bool? value) => value switch
    {
        true => "yes",
        false => "no",
        null => "unknown",
    };

    private static TokenInfo Read(nint process)
    {
        if (!OpenProcessToken(process, TOKEN_QUERY, out nint token))
        {
            return Unreadable("OpenProcessToken", Marshal.GetLastPInvokeError());
        }

        try
        {
            uint? uiAccess = TokenDword(token, TokenUIAccessClass);
            uint? elevationType = TokenDword(token, TokenElevationTypeClass);
            uint? elevated = TokenDword(token, TokenElevationClass);
            return new TokenInfo(
                uiAccess.HasValue ? uiAccess.Value != 0 : null,
                TokenIntegrityLevel(token),
                elevationType.HasValue ? (int)elevationType.Value : null,
                elevated.HasValue ? elevated.Value != 0 : null,
                null);
        }
        finally
        {
            _ = CloseHandle(token);
        }
    }

    private static TokenInfo Unreadable(string call, int error) => new(
        null,
        null,
        null,
        null,
        string.Create(CultureInfo.InvariantCulture, $"{call} failed with Win32 error {error}{(error == ERROR_ACCESS_DENIED ? " (access denied)" : "")}"));
}

/// <summary>
/// The checks that must hold before the installed checks inject anything: the display is on, the input goes to the
/// normal desktop of this session (not the lock screen or a UAC prompt), and nobody has used the PC for a moment.
/// </summary>
internal static unsafe class Guards
{
    /// <summary>How long nobody may have touched the mouse, keyboard or screen before the first tap.</summary>
    public const int IdleMs = 2000;

    /// <summary>How long the harness waits for <see cref="IdleMs"/> of quiet before it gives up (nothing injected).</summary>
    public const int IdleTimeoutMs = 30_000;

    private const int DisplayStateTimeoutMs = 2000;

    /// <summary>
    /// Milliseconds since the last input of this session (GetLastInputInfo; injected input counts too), or null. It is
    /// measured with GetTickCount, the clock of GetLastInputInfo: Environment.TickCount can run behind it (seen on .NET 11),
    /// and the unsigned difference then looked like weeks of quiet right after someone typed. A last input that seems to
    /// lie ahead of the clock counts as input just now, so the guard waits rather than injects.
    /// </summary>
    public static long? IdleMilliseconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)sizeof(LASTINPUTINFO) };
        if (!GetLastInputInfo(ref info))
        {
            return null;
        }

        int idle = unchecked((int)(GetTickCount() - info.dwTime));
        return Math.Max(0, idle);
    }

    /// <summary>
    /// Waits until nobody has used the mouse, keyboard or screen for <see cref="IdleMs"/>; aborts the run (nothing is
    /// injected) when that does not happen within <see cref="IdleTimeoutMs"/>.
    /// </summary>
    public static void WaitForIdle(RunClock clock)
    {
        long? idle = IdleMilliseconds();
        if (idle == null)
        {
            throw new RunAbortedException("GetLastInputInfo failed, so it is unknown whether someone is using the PC; nothing was injected");
        }

        if (idle >= IdleMs || clock.WaitUntil(() => (idle = IdleMilliseconds() ?? 0) >= IdleMs, IdleTimeoutMs, 100))
        {
            return;
        }

        throw new RunAbortedException(string.Create(
            CultureInfo.InvariantCulture,
            $"someone kept using the mouse, keyboard or screen: in {IdleTimeoutMs / 1000} s there were never {IdleMs / 1000} s without input (last input {idle} ms ago); nothing was injected"));
    }

    /// <summary>
    /// Null when the desktop that receives input is the normal desktop ("Default") of this program's session; otherwise
    /// the problem (the PC is locked, or a UAC prompt or another secure desktop is showing, where injected touch must not go).
    /// </summary>
    public static string? InputDesktopProblem()
    {
        nint input = OpenInputDesktop(0, false, DESKTOP_READOBJECTS);
        if (input == 0)
        {
            int error = Marshal.GetLastPInvokeError();
            return string.Create(
                CultureInfo.InvariantCulture,
                $"the desktop that receives input cannot be opened (Win32 error {error}): the PC is locked, or a UAC prompt or another secure desktop is showing");
        }

        try
        {
            string name = UserObjectName(input);
            string own = UserObjectName(GetThreadDesktop(GetCurrentThreadId()));
            return name.Equals("Default", StringComparison.OrdinalIgnoreCase) && name.Equals(own, StringComparison.OrdinalIgnoreCase)
                ? null
                : $"the desktop that receives input is \"{name}\" and this program runs on \"{own}\" (both must be \"Default\")";
        }
        finally
        {
            _ = CloseDesktop(input);
        }
    }

    /// <summary>
    /// The power state of the console display: 0 off, 1 on, 2 dimmed; null when Windows did not say within 2 s.
    /// Windows reports the current state right after the registration for GUID_CONSOLE_DISPLAY_STATE.
    /// </summary>
    public static int? DisplayState()
    {
        var probe = new DisplayProbe();
        GCHandle context = GCHandle.Alloc(probe);
        nint parameters = Marshal.AllocHGlobal(sizeof(DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS));
        try
        {
            *(DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS*)parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
            {
                Callback = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, uint>)&OnPowerSetting,
                Context = GCHandle.ToIntPtr(context),
            };
            if (PowerSettingRegisterNotification(in ConsoleDisplayState, DEVICE_NOTIFY_CALLBACK, parameters, out nint registration) != 0)
            {
                return null;
            }

            try
            {
                return probe.Arrived.Wait(DisplayStateTimeoutMs) ? probe.Value : null;
            }
            finally
            {
                // No callback runs after this returns, so the context and the parameters can go.
                _ = PowerSettingUnregisterNotification(registration);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(parameters);
            context.Free();
            probe.Arrived.Dispose();
        }
    }

    /// <summary>Null when the display is on (or dimmed, which is still on); otherwise the problem.</summary>
    public static string? DisplayProblem() => DisplayState() switch
    {
        1 or 2 => null,
        0 => "the display is off: nobody can see what the taps do, and touch on a dark screen may wake it into the lock screen",
        null => "Windows did not report whether the display is on (GUID_CONSOLE_DISPLAY_STATE)",
        int other => string.Create(CultureInfo.InvariantCulture, $"the display state is {other}, which is not on"),
    };

    /// <summary>Asks Windows to keep the display and the PC on until <see cref="AllowDisplayOff"/> (per thread; call both on one thread).</summary>
    public static bool KeepDisplayOn() => SetThreadExecutionState(ES_CONTINUOUS | ES_DISPLAY_REQUIRED | ES_SYSTEM_REQUIRED) != 0;

    /// <summary>Ends <see cref="KeepDisplayOn"/>.</summary>
    public static void AllowDisplayOff() => _ = SetThreadExecutionState(ES_CONTINUOUS);

    /// <summary>
    /// Aborts the run when a Ctrl, Alt, Win or Shift key is down at the system level (GetAsyncKeyState): every tap would
    /// then form a combination with it. The installed checks never press a modifier themselves. Checked before the first
    /// tap, before every tap and once after the last tap (<paramref name="afterTaps"/>: then a tap may have latched one).
    /// </summary>
    public static void RequireNoModifierDown(bool afterTaps = false)
    {
        (int Vk, string Name)[] keys =
        [
            (VK_LCONTROL, "left Ctrl"), (VK_RCONTROL, "right Ctrl"), (VK_LMENU, "left Alt"), (VK_RMENU, "right Alt"),
            (VK_LWIN, "left Win"), (VK_RWIN, "right Win"), (VK_LSHIFT, "left Shift"), (VK_RSHIFT, "right Shift"),
        ];
        var down = keys.Where(key => IsKeyDown(key.Vk)).Select(key => key.Name).ToList();
        if (down.Count > 0)
        {
            throw new RunAbortedException(afterTaps
                ? $"{string.Join(", ", down)} is down after the last tap (GetAsyncKeyState): a tap may have latched it in the keyboard, or someone is holding it; the taps may have formed combinations with it. Nothing more is injected."
                : $"{string.Join(", ", down)} is down (GetAsyncKeyState); every tap would form a combination with it. Is someone holding a key? Nothing more is injected.");
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint OnPowerSetting(nint context, uint type, nint setting)
    {
        if (type != PBT_POWERSETTINGCHANGE || setting == 0 || GCHandle.FromIntPtr(context).Target is not DisplayProbe probe)
        {
            return 0;
        }

        var data = (POWERBROADCAST_SETTING*)setting;
        if (data->PowerSetting == ConsoleDisplayState && data->DataLength >= sizeof(uint))
        {
            probe.Value = (int)*(uint*)&data->Data;
            probe.Arrived.Set();
        }

        return 0;
    }

    /// <summary>The answer of the power notification, filled in on a thread of the system.</summary>
    private sealed class DisplayProbe
    {
        public readonly ManualResetEventSlim Arrived = new(false);
        public volatile int Value = -1;
    }
}
