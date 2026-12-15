using System.Security.Principal;

namespace ReleaseSigner;

/// <summary>
/// Makes the runs of this program by one Windows user take turns. Every run starts by deleting the one-time
/// certificates and keys it finds in the user's store as leftovers of crashed runs; without taking turns, that would
/// delete the certificate of a run that is signing at the same moment (two setup builds in parallel, for example).
/// </summary>
internal sealed class RunLock : IDisposable
{
    /// <summary>The longest wait for another run; a run normally takes a few seconds.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromMinutes(15);

    private readonly Mutex mutex;

    private RunLock(Mutex mutex) => this.mutex = mutex;

    /// <summary>Waits until no other run of this user is in progress; dispose the result to let the next run go.</summary>
    /// <exception cref="SigningException">Another run did not finish in time, or cannot be waited for.</exception>
    public static RunLock Acquire(TextWriter log)
    {
        string user;
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
        {
            // The SID; the account name only as a fallback, without the backslash that object names may not contain.
            user = identity.User?.Value ?? identity.Name.Replace('\\', '.');
        }

        // Global and named after the user: the certificate store is the user's, and the user may build in more than
        // one session at a time.
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, $@"Global\OnScreenKeyboard.ReleaseSigner.{user}");
        }
        catch (UnauthorizedAccessException ex)
        {
            // Made by a run of this user with administrator rights, which a run without them may not use.
            throw new SigningException("another ReleaseSigner run of this user is running with administrator rights; run again when it has finished", ex);
        }

        try
        {
            if (!Take(mutex, TimeSpan.Zero))
            {
                log.WriteLine("waiting for another ReleaseSigner run of this user to finish");
                if (!Take(mutex, MaxWait))
                {
                    throw new SigningException($"another ReleaseSigner run of this user did not finish within {MaxWait.TotalMinutes:0} minutes");
                }
            }
        }
        catch
        {
            mutex.Dispose();
            throw;
        }

        return new RunLock(mutex);
    }

    /// <summary>Lets the next run go.</summary>
    public void Dispose()
    {
        mutex.ReleaseMutex();
        mutex.Dispose();
    }

    private static bool Take(Mutex mutex, TimeSpan timeout)
    {
        try
        {
            return mutex.WaitOne(timeout);
        }
        catch (AbandonedMutexException)
        {
            // A run ended without letting go (it was killed): this run owns the lock now and removes what that run left.
            return true;
        }
    }
}
