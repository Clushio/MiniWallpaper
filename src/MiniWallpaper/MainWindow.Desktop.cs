using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const int DestroyMessage = 0x0002;
    private const int DisplayChangedMessage = 0x007E;
    private const int DpiChangedMessage = 0x02E0;
    private const int DesktopHostDestroyedMessage = 0x8051;
    private const int MaximumRecoveryAttempts = 5;
    private static readonly TimeSpan InitialRetryDelay = TimeSpan.FromMilliseconds(250);

    private readonly DispatcherTimer recoveryTimer = new(DispatcherPriority.Background);
    private nint desktopWindow;
    private int taskbarCreatedMessage;
    private int recoveryAttempts;
    private bool desktopRequested;
    private bool desktopVisible;
    private bool desktopCheckScheduled;
    private bool pauseAfterAttach;

    private bool OnDesktop => desktopWindow != nint.Zero;

    private nint HandleWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == DestroyMessage && trayRegistered)
        {
            NativeMethods.RemoveTrayIcon(hwnd);
            trayRegistered = false;
        }
        if (message == TrayCallbackMessage)
        {
            HandleTrayMessage(hwnd, lParam);
            handled = true;
            return nint.Zero;
        }

        var taskbarCreated = taskbarCreatedMessage != 0 && message == taskbarCreatedMessage;
        if (taskbarCreated)
        {
            RefreshTrayIcon();
            if (!trayRegistered && !IsVisible)
                Dispatcher.InvokeAsync(ShowControls);
        }
        if (!desktopRequested)
            return nint.Zero;

        if (message == DesktopHostDestroyedMessage && wParam == desktopWindow && OnDesktop)
        {
            QueueDesktopCheck();
        }
        else if (message == DisplayChangedMessage || message == DpiChangedMessage
                 || taskbarCreated)
        {
            QueueDesktopCheck();
        }
        return nint.Zero;
    }

    private void QueueDesktopCheck()
    {
        if (desktopCheckScheduled)
            return;

        desktopCheckScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            desktopCheckScheduled = false;
            CheckDesktop();
        }));
    }

    private void CheckDesktop()
    {
        if (!desktopRequested)
            return;

        if (!OnDesktop)
        {
            if (recoveryTimer.IsEnabled)
                TryRecoverDesktop();
            return;
        }

        if (!TryPositionDesktop())
        {
            BeginDesktopRecovery();
            return;
        }
        UpdateFrame();
    }

    private bool TryPositionDesktop() =>
        OnDesktop && NativeMethods.PositionDesktopHost(desktopWindow, desktopVisible) >= 0;

    private void ToggleWallpaper(object sender, RoutedEventArgs e)
    {
        if (desktopRequested)
        {
            StopWallpaperFromControls();
            return;
        }
        if (videoPath is null)
            return;

        try
        {
            Marshal.ThrowExceptionForHR(NativeMethods.CreateDesktopHost(mainWindowSource?.Handle ?? nint.Zero, out var target));
            desktopRequested = true;
            AttachDesktop(target);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowStatus($"无法连接到桌面壁纸层（0x{ex.HResult:X8}）。", isError: true);
        }
    }

    private void AttachDesktop(nint target)
    {
        ReleasePlayback();
        desktopWindow = target;
        Preview.Visibility = Visibility.Hidden;
        PlaceholderTitle.Text = "主屏壁纸";
        PlaceholderDetails.Text = "视频已切换到桌面";
        Placeholder.Visibility = Visibility.Visible;

        try
        {
            OpenPlayback(desktopWindow, videoPath!);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            HandlePlaybackFailure(ex);
        }
    }

    private void BeginDesktopRecovery()
    {
        if (!desktopRequested)
            return;

        pauseAfterAttach |= playbackState == PlaybackState.Paused;
        recoveryTimer.Stop();
        ReleasePlayback();
        Preview.Visibility = Visibility.Hidden;
        PlaceholderTitle.Text = "主屏壁纸";
        PlaceholderDetails.Text = "等待桌面就绪";
        Placeholder.Visibility = Visibility.Visible;
        PlaybackButton.IsEnabled = false;
        WallpaperButton.IsEnabled = true;
        WallpaperButton.Content = "停止壁纸";
        ShowStatus("正在恢复桌面壁纸…");

        ScheduleRecovery();
    }

    private void OnRecoveryTick(object? sender, EventArgs e) => TryRecoverDesktop();

    private void TryRecoverDesktop()
    {
        recoveryTimer.Stop();
        if (!desktopRequested || OnDesktop)
            return;

        if (!TrySetVideoPath(videoPath))
        {
            SetSelectedVideo(null);
            StopWallpaper();
            ShowIdle("上次的壁纸视频已移动或无法读取，请重新选择。", isError: true);
            return;
        }

        ++recoveryAttempts;
        int result;
        nint target;
        try
        {
            result = NativeMethods.CreateDesktopHost(mainWindowSource?.Handle ?? nint.Zero, out target);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
            return;
        }

        if (result >= 0)
        {
            AttachDesktop(target);
            return;
        }

        ScheduleRecovery();
    }

    private void ScheduleRecovery()
    {
        if (recoveryAttempts >= MaximumRecoveryAttempts)
        {
            StopWallpaper();
            ShowIdle("暂时无法恢复桌面壁纸，可重新应用。", isError: true);
            return;
        }

        recoveryTimer.Interval = TimeSpan.FromMilliseconds(InitialRetryDelay.TotalMilliseconds * (1 << recoveryAttempts));
        recoveryTimer.Start();
    }

    private void ShowDesktopFirstFrame()
    {
        Marshal.ThrowExceptionForHR(NativeMethods.PositionDesktopHost(desktopWindow, show: true));
        desktopVisible = true;
        recoveryAttempts = 0;
        ChangeSettings(settings with { VideoPath = videoPath, WallpaperEnabled = true }, immediate: true);
        if (pauseAfterAttach)
        {
            pauseAfterAttach = false;
            player.Pause();
        }
    }

    private void HandlePlaybackFailure(Exception ex)
    {
        if (desktopRequested && OnDesktop && !TryPositionDesktop())
        {
            BeginDesktopRecovery();
            return;
        }

        ShowPlaybackError(ex);
    }

    private void StopWallpaperFromControls()
    {
        StopWallpaper();
        ShowIdle("已停止壁纸");
    }

    private void StopWallpaper()
    {
        desktopRequested = false;
        pauseAfterAttach = false;
        recoveryAttempts = 0;
        recoveryTimer.Stop();
        ReleasePlayback();
        ChangeSettings(settings with { WallpaperEnabled = false }, immediate: true);
    }
}
