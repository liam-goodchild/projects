namespace Reticle.App;

public static class Program
{
    public const string DefaultMutexName = @"Local\Reticle.SingleInstance";

    [STAThread]
    public static int Main(string[] args)
    {
        return RunSingleInstance(DefaultMutexName, () =>
        {
            System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            return 0;
        });
    }

    public static int RunSingleInstance(string mutexName, Func<int> runCallback)
    {
        ArgumentNullException.ThrowIfNull(runCallback);

        using SingleInstanceGuard guard = SingleInstanceGuard.Acquire(mutexName);
        if (!guard.IsAcquired)
        {
            return 0;
        }

        return runCallback();
    }
}

public sealed class SingleInstanceGuard : IDisposable
{
    private readonly Mutex _mutex;
    private bool _disposed;

    private SingleInstanceGuard(Mutex mutex, bool isAcquired)
    {
        _mutex = mutex;
        IsAcquired = isAcquired;
    }

    public bool IsAcquired { get; }

    public static SingleInstanceGuard Acquire(string mutexName = Program.DefaultMutexName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);

        Mutex mutex = new(initiallyOwned: false, mutexName);
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(0, exitContext: false);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }

        return new SingleInstanceGuard(mutex, acquired);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (IsAcquired)
        {
            _mutex.ReleaseMutex();
        }

        _mutex.Dispose();
    }
}
