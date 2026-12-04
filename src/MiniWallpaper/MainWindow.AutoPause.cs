namespace MiniWallpaper;

public partial class MainWindow
{
    private const int SessionChangedMessage = 0x02B1;
    private const int SessionLocked = 0x7;
    private const int SessionUnlocked = 0x8;

    private enum DesktopPauseReason
    {
        None,
        Locked,
        Fullscreen,
    }

    private bool desktopSessionRegistered;
    private bool desktopSessionLocked;
    private DesktopPauseReason desktopPauseReason;

    private bool ShouldPauseDesktop => desktopManuallyPaused || desktopPauseReason != DesktopPauseReason.None;

    private void RegisterDesktopSessionNotifications()
    {
        if (!desktopSessionRegistered && mainWindowSource is { } source)
            desktopSessionRegistered = NativeMethods.WTSRegisterSessionNotification(source.Handle, flags: 0);
    }

    private void UnregisterDesktopSessionNotifications(nint handle)
    {
        if (desktopSessionRegistered)
            _ = NativeMethods.WTSUnRegisterSessionNotification(handle);
        desktopSessionRegistered = false;
    }

    private void OnDesktopSessionChanged(nint reason)
    {
        if (reason != SessionLocked && reason != SessionUnlocked)
            return;

        desktopSessionLocked = reason == SessionLocked;
        RefreshDesktopPauseReason();
    }

    private void RefreshDesktopPauseReason()
    {
        if (!DesktopRequested)
            return;

        var reason = GetDesktopPauseReason();
        if (reason != desktopPauseReason)
        {
            desktopPauseReason = reason;
            SynchronizeDesktopPause();
        }
    }

    private DesktopPauseReason GetDesktopPauseReason()
    {
        if (desktopSessionLocked)
            return DesktopPauseReason.Locked;

        return settings.PauseInFullscreen && IsPrimaryScreenCovered()
            ? DesktopPauseReason.Fullscreen
            : DesktopPauseReason.None;
    }

    private unsafe bool IsPrimaryScreenCovered()
    {
        const uint extendedFrameBounds = 9;
        const uint monitorDefaultToPrimary = 1;

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == nint.Zero || foreground == mainWindowSource?.Handle || foreground == NativeMethods.GetShellWindow())
            return false;

        // The wallpaper host is positioned on the primary monitor.
        var monitor = NativeMethods.MonitorFromPoint(default, monitorDefaultToPrimary);
        var info = new MonitorInfo { Size = (uint)sizeof(MonitorInfo) };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info)
            || NativeMethods.DwmGetWindowAttribute(foreground, extendedFrameBounds, out var bounds, (uint)sizeof(WindowBounds)) < 0
            || !bounds.Covers(info.Bounds))
            return false;

        char* name = stackalloc char[64];
        var length = NativeMethods.GetClassName(foreground, name, 64);
        var className = new ReadOnlySpan<char>(name, length);
        return length > 0 && !className.SequenceEqual("WorkerW") && !className.SequenceEqual("Progman");
    }
}
