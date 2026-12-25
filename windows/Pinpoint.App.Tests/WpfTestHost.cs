using System.Windows;
using System.Windows.Threading;

namespace Pinpoint.App.Tests;

internal static class WpfTestHost
{
    private static readonly object Gate = new();
    private static Thread? _staThread;
    private static Dispatcher? _dispatcher;
    private static readonly ManualResetEventSlim Ready = new(false);

    private static Dispatcher EnsureStaDispatcher()
    {
        lock (Gate)
        {
            if (_dispatcher is not null)
            {
                return _dispatcher;
            }

            _staThread = new Thread(() =>
            {
                var app = new Pinpoint.App.App();
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                _dispatcher = Dispatcher.CurrentDispatcher;
                Ready.Set();
                Dispatcher.Run();
            });
            _staThread.SetApartmentState(ApartmentState.STA);
            _staThread.IsBackground = true;
            _staThread.Start();
            Ready.Wait();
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
}
