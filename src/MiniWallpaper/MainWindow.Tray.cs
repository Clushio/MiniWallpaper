using System.ComponentModel;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const int TrayCallbackMessage = 0x8052;
    private const int TrayMouseSelect = 0x0400;
    private const int TrayKeyboardSelect = 0x0401;
    private const int TrayBalloonClick = 0x0405;
    private const int ContextMenuMessage = 0x007B;

    private readonly StartupRegistration startupRegistration = new(Path.Combine(AppContext.BaseDirectory, "MiniWallpaper.exe"));
    private StartupState startupState;
    private bool trayRegistered;
    private bool trayRecording;
    private bool exitRequested;
    private bool closed;
    private readonly DispatcherTimer backgroundIdle = new(DispatcherPriority.ApplicationIdle)
    {
        Interval = TimeSpan.FromSeconds(12)
    };
    private long nextReclaim;

    private void TrackBackgroundIdle()
    {
        backgroundIdle.Tick += ReclaimAfterIdle;
        IsVisibleChanged += (_, _) => UpdateBackgroundIdle();
        StateChanged += (_, _) => UpdateBackgroundIdle();
    }

    private void UpdateBackgroundIdle()
    {
        backgroundIdle.Stop();
        if (!closed && !usageClosing && IsLoaded && (!IsVisible || WindowState == WindowState.Minimized))
            backgroundIdle.Start();
    }

    private void ReclaimAfterIdle(object? sender, EventArgs e)
    {
        backgroundIdle.Stop();
        if (closed || usageClosing || DesktopRequested || previewPlayer.IsOpen ||
            Environment.TickCount64 < nextReclaim ||
            Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible && w.WindowState != WindowState.Minimized))
            return;

        // WPF retains renderer allocations after Hide. Let Windows page out idle
        // UI code/data once per long absence. Never poll, force a GC or trim a
        // playing desktop. Frequent restores should keep their working set warm.
        nextReclaim = Environment.TickCount64 + 120_000;
        NativeMethods.EmptyWorkingSet(NativeMethods.GetCurrentProcess());
    }

    internal void Launch(bool background)
    {
        _ = new WindowInteropHelper(this).EnsureHandle();
        if (!background || !trayRegistered)
            ShowControls();
    }

    internal void ShowControls()
    {
        if (closed || exitRequested)
            return;

        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        CheckReminders();
    }

    private void UpdateTrayRecording()
    {
        if (trayRegistered && trayRecording != usage.IsRecording)
            RefreshTrayIcon();
    }

    private void RefreshTrayIcon()
    {
        try
        {
            var recording = usage.IsRecording;
            trayRegistered = mainWindowSource is not null
                && NativeMethods.RegisterTrayIcon(mainWindowSource.Handle, TrayCallbackMessage, recording);
            if (trayRegistered)
                trayRecording = recording;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            trayRegistered = false;
        }
    }

    private void HandleTrayMessage(nint hwnd, nint lParam)
    {
        const int iconId = 1;
        if (!trayRegistered || ((lParam >> 16) & 0xffff) != iconId)
            return;

        switch ((int)(lParam & 0xffff))
        {
            case TrayMouseSelect:
            case TrayKeyboardSelect:
                ShowControls();
                break;
            case TrayBalloonClick:
                OpenTodoTrayReminder();
                break;
            case ContextMenuMessage:
                ExecuteTrayCommand(NativeMethods.ShowTrayMenu(hwnd, DesktopRequested, usage.Error is null && !usage.PrivacyMode ? (int)usage.Preferences.Recording : 2));
                break;
        }
    }

    private async void ExecuteTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.Open:
                ShowControls();
                break;
            case TrayCommand.Stop when DesktopRequested:
                StopWallpaperFromControls();
                break;
            case TrayCommand.ToggleUsage:
                RegisterDesktopSessionNotifications();
                await ToggleUsageRecordingAsync();
                break;
            case TrayCommand.QuickTodo:
                ShowQuickTodo();
                break;
            case TrayCommand.Exit:
                exitRequested = true;
                Close();
                break;
        }
    }

    private void InitializeStartupSetting()
    {
        try
        {
            startupState = startupRegistration.GetState();
            UpdateStartupControl();
        }
        catch (Exception ex) when (IsStartupAccessError(ex))
        {
            StartupCheckBox.IsEnabled = false;
            ShowStartupNotice("无法读取当前用户的开机启动设置。");
        }
    }

    private void StartupSettingChanged(object sender, RoutedEventArgs e)
    {
        try
        {
            startupRegistration.SetEnabled(StartupCheckBox.IsChecked == true);
            startupState = StartupCheckBox.IsChecked == true ? StartupState.Enabled : StartupState.Disabled;
            UpdateStartupControl();
        }
        catch (Exception ex) when (IsStartupAccessError(ex) || ex is InvalidOperationException)
        {
            StartupCheckBox.IsChecked = startupState != StartupState.Disabled;
            ShowStartupNotice(ex is InvalidOperationException ? ex.Message : "无法修改当前用户的开机启动设置。");
        }
    }

    private void UpdateStartupControl()
    {
        StartupCheckBox.IsChecked = startupState != StartupState.Disabled;
        ShowStartupNotice(startupState == StartupState.Moved ? "开机启动指向旧位置。关闭后重新勾选可更新路径。" : null);
    }

    private void ShowStartupNotice(string? notice)
    {
        StartupNotice.Text = notice ?? string.Empty;
        StartupNotice.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static bool IsStartupAccessError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or SecurityException;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || usageClosed)
            return;
        e.Cancel = true;
        if (exitRequested || !trayRegistered)
        {
            FinishUsageClose();
            return;
        }

        settingsWindow?.Close();
        StopPreview();
        Hide();
    }
}
