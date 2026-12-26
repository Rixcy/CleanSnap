namespace CleanSnap.Services;

/// <summary>
/// Keeps one CleanSnap running, and lets a newer copy take over from it. The newer copy asks the
/// running one to quit, then waits for as long as it needs to finish what it is doing.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    // The Windows installer looks for this mutex too.
    private const string DefaultName = @"Local\CleanSnap_SingleInstance_Mutex";

    private readonly Mutex _running;
    private readonly EventWaitHandle _quit;
    private readonly RegisteredWaitHandle _quitWait;

    private SingleInstance(Mutex running, EventWaitHandle quit, Action quitRequested)
    {
        _running = running;
        _quit = quit;
        _quitWait = ThreadPool.RegisterWaitForSingleObject(quit, (_, _) => quitRequested(), null,
            Timeout.Infinite, executeOnlyOnce: true);
    }

    /// <summary>
    /// Returns null if this copy should exit: another is running, or a newer one is also waiting to
    /// take over. Dispose on the same thread. <paramref name="quitRequested"/> runs on a pool thread.
    /// </summary>
    public static SingleInstance? Start(bool takeOver, Action quitRequested, string name = DefaultName)
    {
        var running = new Mutex(false, name);
        var quit = new EventWaitHandle(false, EventResetMode.AutoReset, name + "_Quit");
        if (takeOver ? WaitToTakeOver(running, quit, name) : WaitFor(running, 0))
            return new SingleInstance(running, quit, quitRequested);

        running.Dispose();
        quit.Dispose();
        return null;
    }

    private static bool WaitToTakeOver(Mutex running, EventWaitHandle quit, string name)
    {
        // Only the newest copy may wait. Otherwise two updates during one recording could finish out of order.
        using var next = new Mutex(false, name + "_Next");
        using var newer = new EventWaitHandle(false, EventResetMode.AutoReset, name + "_Newer");
        while (!WaitFor(next, 100)) newer.Set();
        newer.Reset();
        try
        {
            while (true)
            {
                // Ask again each time, in case the running copy had not started listening yet.
                quit.Set();
                if (WaitFor(running, 250))
                {
                    quit.Reset();
                    return true;
                }
                if (newer.WaitOne(0)) return false;
            }
        }
        finally
        {
            next.ReleaseMutex();
        }
    }

    private static bool WaitFor(Mutex mutex, int milliseconds)
    {
        try { return mutex.WaitOne(milliseconds); }
        catch (AbandonedMutexException) { return true; } // Its owner crashed, so it is ours now
    }

    public void Dispose()
    {
        _quitWait.Unregister(null);
        _quit.Dispose();
        _running.ReleaseMutex();
        _running.Dispose();
    }
}
