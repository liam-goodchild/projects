using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Threading;

namespace Reticle.Tests;

public static class StaTestRunner
{
    private static readonly object ExecutionGate = new();
    private static readonly Lazy<(Thread Thread, Dispatcher Dispatcher)> SharedSta = new(
        StartDedicatedStaDispatcher,
        LazyThreadSafetyMode.ExecutionAndPublication);

    public static void Run(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);

        (Thread staThread, Dispatcher dispatcher) = SharedSta.Value;
        if (Thread.CurrentThread == staThread)
        {
            action();
            return;
        }

        lock (ExecutionGate)
        {
            Exception? captured = null;
            dispatcher.Invoke(() =>
            {
                try
                {
                    action();
                }
                catch (Exception ex)
                {
                    captured = ex;
                }
                finally
                {
                    CloseStrayApplicationWindows();
                }
            });

            if (captured is not null)
            {
                ExceptionDispatchInfo.Capture(captured).Throw();
            }
        }
    }

    private static (Thread Thread, Dispatcher Dispatcher) StartDedicatedStaDispatcher()
    {
        using ManualResetEventSlim ready = new(false);
        Dispatcher? initializedDispatcher = null;
        Exception? startupFailure = null;

        Thread thread = new(() =>
        {
            try
            {
                if (System.Windows.Application.Current is null)
                {
                    _ = new System.Windows.Application
                    {
                        ShutdownMode = ShutdownMode.OnExplicitShutdown,
                    };
                }

                initializedDispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                startupFailure = ex;
                ready.Set();
            }
        })
        {
            Name = "ReticleSharedWpfStaTestRunner",
            IsBackground = true,
        };

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();

        if (startupFailure is not null)
        {
            ExceptionDispatchInfo.Capture(startupFailure).Throw();
        }

        return (thread, initializedDispatcher ?? throw new InvalidOperationException("STA test dispatcher failed to start."));
    }

    private static void CloseStrayApplicationWindows()
    {
        if (System.Windows.Application.Current is not { } app)
        {
            return;
        }

        Window[] openWindows = app.Windows.Cast<Window>().ToArray();
        foreach (Window window in openWindows)
        {
            try
            {
                window.Close();
            }
            catch
            {
            }
        }
    }
}
