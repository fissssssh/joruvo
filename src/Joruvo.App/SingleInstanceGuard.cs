using System.Threading;

namespace Joruvo.App;

/// <summary>
/// Holds a named mutex for the lifetime of the process so a second launch can exit before touching
/// settings, dependencies or the device manager. The name is session-local, so separate Windows
/// users are not blocked by each other.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private const string DefaultName = @"Local\Joruvo.SingleInstance";

    private Mutex? _mutex;
    private bool _ownsMutex;

    private SingleInstanceGuard(Mutex? mutex, bool ownsMutex)
    {
        _mutex = mutex;
        _ownsMutex = ownsMutex;
    }

    public bool IsPrimary { get; private set; }

    public static SingleInstanceGuard Acquire(string? name = null)
    {
        var mutexName = string.IsNullOrWhiteSpace(name) ? DefaultName : name;
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
            if (createdNew)
            {
                return new SingleInstanceGuard(mutex, ownsMutex: true)
                {
                    IsPrimary = true,
                };
            }

            // An existing mutex normally means another process owns it. If its owner disappeared
            // between creation and the wait, take ownership instead of blocking the app forever.
            bool owns;
            try
            {
                owns = mutex.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                owns = true;
            }

            return new SingleInstanceGuard(mutex, owns)
            {
                IsPrimary = owns,
            };
        }
        catch (UnauthorizedAccessException)
        {
            // A different/elevated instance created the object with an ACL we cannot open; treat it
            // as already running instead of failing to start.
            mutex?.Dispose();
            return new SingleInstanceGuard(mutex: null, ownsMutex: false);
        }
        catch
        {
            mutex?.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_mutex is null)
        {
            return;
        }

        if (_ownsMutex)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was already released or the thread did not own it; the handle close is
                // enough to let the next instance start.
            }

            _ownsMutex = false;
        }

        _mutex.Dispose();
        _mutex = null;
    }
}
