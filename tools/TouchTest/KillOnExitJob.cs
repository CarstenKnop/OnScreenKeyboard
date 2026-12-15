using System.Globalization;
using System.Runtime.InteropServices;
using static TouchTest.NativeMethods;

namespace TouchTest;

/// <summary>
/// Ties the processes this program starts to its own lifetime. It puts itself into a job object with
/// JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE and keeps the only handle to that job until it exits. The processes it starts
/// afterwards (conhost.exe and the PowerShell in it) are in the job too, so however this program ends - normally, by
/// Ctrl+C, by closing its console, by the watchdog, or killed - Windows closes the handle and ends them as well.
/// </summary>
/// <remarks>
/// Used by the real admin check before it starts the elevated target console, so that no elevated console that waits
/// for input can be left behind. The handle is never closed by this program: closing the last handle of the job would
/// end this process too.
/// </remarks>
internal static unsafe class KillOnExitJob
{
    private static readonly Lock Gate = new();

    // Kept until the process exits; Windows closes it then, which ends every process still in the job.
    private static nint job;

    /// <summary>True once this process is in the job.</summary>
    public static bool Joined
    {
        get
        {
            lock (Gate)
            {
                return job != 0;
            }
        }
    }

    /// <summary>
    /// Puts this process into a new kill-on-close job (once; later calls do nothing). Throws
    /// <see cref="RunAbortedException"/> when Windows refuses; nothing has been started then.
    /// </summary>
    public static void Join()
    {
        lock (Gate)
        {
            if (job != 0)
            {
                return;
            }

            nint handle = CreateJobObject(0, 0);
            if (handle == 0)
            {
                throw Failed("CreateJobObject");
            }

            var limits = default(JOBOBJECT_EXTENDED_LIMIT_INFORMATION);
            limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
            if (!SetInformationJobObject(handle, JobObjectExtendedLimitInformation, &limits, (uint)sizeof(JOBOBJECT_EXTENDED_LIMIT_INFORMATION)))
            {
                RunAbortedException failure = Failed("SetInformationJobObject");
                _ = CloseHandle(handle);
                throw failure;
            }

            if (!AssignProcessToJobObject(handle, GetCurrentProcess()))
            {
                RunAbortedException failure = Failed("AssignProcessToJobObject");

                // The job holds no process yet, so closing it ends nothing.
                _ = CloseHandle(handle);
                throw failure;
            }

            job = handle;
        }
    }

    private static RunAbortedException Failed(string call) => new(string.Create(
        CultureInfo.InvariantCulture,
        $"this program could not put itself into a job object that ends the target console together with it ({call} failed with Win32 error {Marshal.GetLastPInvokeError()}); nothing was started or injected"));
}
