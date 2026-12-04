using System.Diagnostics;
using System.IO;
using System.Security;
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
        try
        {
            activationEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivationEventName, out var firstInstance);
            if (!firstInstance)
            {
                if (!background)
                    activationEvent.Set();

                Shutdown();
                return;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SecurityException
            or WaitHandleCannotBeOpenedException)
        {
            Trace.TraceError("Could not initialize MiniWallpaper activation. {0}", ex);
            if (!background)
                MessageBox.Show($"无法初始化 MiniWallpaper 的单实例组件（0x{ex.HResult:X8}）。",
                    "MiniWallpaper", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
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
