using MiniWallpaper.Usage;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace MiniWallpaper.UsageProbe;

internal sealed class WindowsUsageProbe : IDisposable
{
    private const int SessionChanged = 0x02B1;
    private const int SessionLock = 7;
    private const int SessionUnlock = 8;
    private const int PowerBroadcast = 0x0218;
    private const int Suspend = 4;
    private const int ResumeAutomatic = 18;
    private const uint QueryLimitedInformation = 0x1000;
    private readonly UsageTimeline timeline;
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly HwndSource notifications;
    private bool locked;
    private bool suspended;
    private nint lastWindow;
    private uint lastProcess;
    private string? lastApplication;

    internal WindowsUsageProbe(UsageTimeline timeline)
    {
        this.timeline = timeline;
        notifications = new HwndSource(new HwndSourceParameters("MiniWallpaper usage probe")
        {
            WindowStyle = 0,
            HwndSourceHook = HandleMessage,
        });

        if (!WTSRegisterSessionNotification(notifications.Handle, 0))
        {
            var error = Marshal.GetLastPInvokeError();
            notifications.Dispose();
            throw new Win32Exception(error, "Windows session notifications could not be registered.");
        }
    }

    internal bool InputClockAvailable => ReadIdle() is not null;
    private bool CanRecord => !locked && !suspended;

    internal bool VerifyProcessLookup()
    {
        _ = GetWindowThreadProcessId(notifications.Handle, out var pid);
        using var current = Process.GetCurrentProcess();
        return pid == (uint)Environment.ProcessId
            && string.Equals(ReadApplicationImage(pid), current.ProcessName, StringComparison.OrdinalIgnoreCase);
    }

    internal void Record(TimeSpan duration)
    {
        var deadline = clock.Elapsed + duration;
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        timer.Tick += (_, _) =>
        {
            if (clock.Elapsed >= deadline)
            {
                timeline.Interrupt(Now());
                frame.Continue = false;
                return;
            }
            Sample();
        };

        try
        {
            Sample();
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
        finally
        {
            timer.Stop();
        }
    }

    internal bool VerifyNotifications()
    {
        // This only delivers messages to the probe's own hidden window.
        SendMessage(notifications.Handle, SessionChanged, SessionLock, 0);
        if (CanRecord)
            return false;
        SendMessage(notifications.Handle, PowerBroadcast, Suspend, 0);
        SendMessage(notifications.Handle, SessionChanged, SessionUnlock, 0);
        if (CanRecord)
            return false;
        SendMessage(notifications.Handle, PowerBroadcast, ResumeAutomatic, 0);
        return CanRecord;
    }

    private UsageClock Now() => new(DateTimeOffset.UtcNow, clock.Elapsed);

    private void Sample()
    {
        var instant = Now();
        if (CanRecord && ReadIdle() is { } idle)
            timeline.Observe(instant, ReadForegroundApplication(), idle);
        else
            timeline.Interrupt(instant);
    }

    private string? ReadForegroundApplication()
    {
        var window = GetForegroundWindow();
        if (window == 0 || window == GetShellWindow())
            return null;

        _ = GetWindowThreadProcessId(window, out var pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
            return null;
        if (window == lastWindow && pid == lastProcess)
            return lastApplication;

        var windowClass = new StringBuilder(64);
        _ = GetClassName(window, windowClass, windowClass.Capacity);
        if (windowClass.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
            or "MultitaskingViewFrame")
            return null;

        var application = ReadApplicationImage(pid);
        if (application is not null)
        {
            lastWindow = window;
            lastProcess = pid;
            lastApplication = application;
        }
        return application;
    }

    private static string? ReadApplicationImage(uint pid)
    {
        using var process = OpenProcess(QueryLimitedInformation, false, pid);
        var image = new StringBuilder(1024);
        var length = image.Capacity;
        return process.IsInvalid || !QueryFullProcessImageName(process, 0, image, ref length)
            ? null
            : Path.GetFileNameWithoutExtension(image.ToString()).ToLowerInvariant();
    }

    private static TimeSpan? ReadIdle()
    {
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        if (!GetLastInputInfo(ref input))
            return null;

        var milliseconds = unchecked((uint)Environment.TickCount - input.Tick);
        return milliseconds <= int.MaxValue ? TimeSpan.FromMilliseconds(milliseconds) : null;
    }

    private nint HandleMessage(nint window, int message, nint reason, nint unused, ref bool handled)
    {
        if (message == SessionChanged && (reason == SessionLock || reason == SessionUnlock))
        {
            locked = reason == SessionLock;
            if (locked)
                timeline.Interrupt(Now());
        }
        if (message == PowerBroadcast && (reason == Suspend || reason == ResumeAutomatic))
        {
            suspended = reason == Suspend;
            if (suspended)
                timeline.Interrupt(Now());
        }
        return 0;
    }

    public void Dispose()
    {
        _ = WTSUnRegisterSessionNotification(notifications.Handle);
        notifications.Dispose();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput
    {
        internal uint Size;
        internal uint Tick;
    }

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(nint window, StringBuilder name, int capacity);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInput input);

    [DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendMessage(nint window, int message, nint reason, nint value);

    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder image, ref int length);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(nint window, uint flags);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(nint window);
}
