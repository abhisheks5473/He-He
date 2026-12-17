namespace Saraj.Platform;

/// <summary>
/// Keeps one Saraj per Windows session. A second launch signals the first one (which then shows
/// its panel) and exits.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    private const string MutexName = @"Local\Saraj.SingleInstance";
    private const string EventName = @"Local\Saraj.Activate";

    private readonly Mutex mutex;
    private readonly EventWaitHandle activateEvent;
    private readonly RegisteredWaitHandle waitRegistration;

    private SingleInstanceGuard(Mutex mutex, EventWaitHandle activateEvent)
    {
        this.mutex = mutex;
        this.activateEvent = activateEvent;
        waitRegistration = ThreadPool.RegisterWaitForSingleObject(
            activateEvent,
            (_, _) => Activated?.Invoke(this, EventArgs.Empty),
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);
    }

    /// <summary>Raised on a thread-pool thread when another launch asks this instance to show itself.</summary>
    public event EventHandler? Activated;

    /// <summary>
    /// Returns a guard if this is the first instance; otherwise signals the running one and returns null.
    /// </summary>
    public static SingleInstanceGuard? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        var activate = new EventWaitHandle(false, EventResetMode.AutoReset, EventName);
        if (createdNew)
        {
            return new SingleInstanceGuard(mutex, activate);
        }

        activate.Set();
        activate.Dispose();
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        waitRegistration.Unregister(null);
        activateEvent.Dispose();
        try
        {
            mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Disposed from a thread that doesn't own the mutex; Windows releases it when the process exits.
        }

        mutex.Dispose();
    }
}
