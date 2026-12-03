using System.Threading;
using System.Windows;

namespace MiniWallpaper;

public partial class App : Application
{
    private const string ActivationEventName = @"Local\Clushio.MiniWallpaper.Activate";
    private EventWaitHandle? activationEvent;
    private RegisteredWaitHandle? activationWait;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var background = e.Args.Contains("--startup", StringComparer.OrdinalIgnoreCase);
        activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName, out var firstInstance);
        if (!firstInstance)
        {
            if (!background)
                activationEvent.Set();

            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Launch(background);
        activationWait = ThreadPool.RegisterWaitForSingleObject(activationEvent,
            (_, _) => Dispatcher.BeginInvoke(window.ShowControls), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        activationWait?.Unregister(null);
        activationEvent?.Dispose();
        base.OnExit(e);
    }
}
