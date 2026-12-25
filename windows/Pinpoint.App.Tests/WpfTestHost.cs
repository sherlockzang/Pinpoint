using System.Windows;
using System.Windows.Threading;

namespace Pinpoint.App.Tests;

internal static class WpfTestHost
{
    private static readonly object Gate = new();
    private static Thread? _staThread;
    private static Dispatcher? _dispatcher;
    private static Exception? _startupError;
    private static readonly ManualResetEventSlim Ready = new(false);

    private static Dispatcher EnsureStaDispatcher()
    {
        lock (Gate)
        {
            if (_dispatcher is not null)
            {
                return _dispatcher;
            }
            if (_startupError is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_startupError).Throw();
            }

            _staThread = new Thread(() =>
            {
                try
                {
                    var app = new Pinpoint.App.App();
                    app.InitializeComponent();
                    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    _dispatcher = Dispatcher.CurrentDispatcher;
                }
                catch (Exception ex)
                {
                    _startupError = ex;
                }
                finally
                {
                    Ready.Set();
                }

                if (_dispatcher is not null)
                {
                    Dispatcher.Run();
                }
            });
            _staThread.SetApartmentState(ApartmentState.STA);
            _staThread.IsBackground = true;
            _staThread.Start();
            Ready.Wait();

            if (_startupError is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(_startupError).Throw();
            }
            return _dispatcher!;
        }
    }

    public static void RunOnSta(Action action)
    {
        var dispatcher = EnsureStaDispatcher();
        Exception? failure = null;
        dispatcher.Invoke(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    public static void PumpDispatcher(int ms = 100)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            Thread.Sleep(10);
        }
    }

    /// <summary>
    /// Pumps until the condition holds or the timeout passes. Unlike PumpDispatcher it also lets idle-priority
    /// work run, as the message loop of the real app does.
    /// </summary>
    public static void PumpUntil(Func<bool> condition, int timeoutMs)
    {
        var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition() && DateTime.UtcNow < end)
        {
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.SystemIdle);
            Thread.Sleep(20);
        }
    }
}
