#nullable enable
using CleanSnap.Services;

/// <summary>Plays several copies of CleanSnap on threads, under a private name.</summary>
static class SingleInstanceTests
{
    public static void Run()
    {
        string name = $@"Local\CleanSnap-test-{Guid.NewGuid():N}";
        using var running = new Copy(name, takeOver: false);
        Expect(running.Started.Wait(2000) && running.IsRunning, "The first copy did not start.");

        using (var second = new Copy(name, takeOver: false))
            Expect(second.Started.Wait(2000) && !second.IsRunning, "A second copy started.");

        // Two updates arrive while the running copy is busy: only the newest may take over
        using var older = new Copy(name, takeOver: true);
        Expect(running.QuitRequested.Wait(2000), "The running copy was not asked to quit.");
        Expect(!older.Started.Wait(400), "An update did not wait for the running copy.");
        using var newer = new Copy(name, takeOver: true);
        Expect(older.Started.Wait(2000) && !older.IsRunning, "The older update did not step aside.");
        Expect(!newer.Started.Wait(400), "The newer update did not wait for the running copy.");

        running.Dispose();
        Expect(newer.Started.Wait(2000) && newer.IsRunning, "The newer update did not take over.");
        Expect(!newer.QuitRequested.Wait(600), "The new copy was asked to quit by its own request.");
        Console.WriteLine("An update waits for the running copy, and only the newest one takes over.");
    }

    private sealed class Copy : IDisposable
    {
        private readonly ManualResetEventSlim _exit = new();
        private readonly Thread _thread;
        public ManualResetEventSlim Started { get; } = new();
        public ManualResetEventSlim QuitRequested { get; } = new();
        public bool IsRunning { get; private set; }

        public Copy(string name, bool takeOver)
        {
            _thread = new Thread(() =>
            {
                using var instance = SingleInstance.Start(takeOver, QuitRequested.Set, name);
                IsRunning = instance is not null;
                Started.Set();
                if (IsRunning) _exit.Wait();
            }) { IsBackground = true };
            _thread.Start();
        }

        public void Dispose()
        {
            _exit.Set();
            _thread.Join();
        }
    }

    private static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
