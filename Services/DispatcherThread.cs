using System.Windows.Threading;

namespace CleanSnap.Services;

/// <summary>
/// An STA thread with its own message loop. It keeps the keyboard hook, and slow image work,
/// from waiting on the UI thread or holding it up. Work runs in the order it was queued.
/// </summary>
internal sealed class DispatcherThread : IDisposable
{
    private readonly Thread _thread;
    private readonly Dispatcher _dispatcher;

    public DispatcherThread(string name, ThreadPriority priority = ThreadPriority.Normal)
    {
        using var ready = new ManualResetEventSlim();
        Dispatcher? dispatcher = null;
        _thread = new Thread(() =>
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            ready.Set();
            Dispatcher.Run();
        })
        {
            Name = name,
            Priority = priority,
            IsBackground = true
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();
        _dispatcher = dispatcher!;
    }

    /// <summary>Queues work and returns at once.</summary>
    public Task<T> Run<T>(Func<T> work) => _dispatcher.InvokeAsync(work).Task;

    /// <summary>Waits for everything queued so far, then for this.</summary>
    public T Wait<T>(Func<T> work) => _dispatcher.Invoke(work, DispatcherPriority.Normal);

    // Invoke defaults to a higher priority than InvokeAsync, which would jump the queue.
    public void Wait(Action work) => _dispatcher.Invoke(work, DispatcherPriority.Normal);

    /// <summary>Finishes the queued work before stopping, so quitting never loses a save.</summary>
    public void Dispose()
    {
        if (_dispatcher.HasShutdownStarted) return;
        Wait(() => { });
        _dispatcher.InvokeShutdown();
        _thread.Join();
    }
}
