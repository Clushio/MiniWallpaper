using System.IO;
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

    private readonly PlaybackSession desktopPlayer = new();
    private readonly DispatcherTimer desktopTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(16),
    };
    private readonly DispatcherTimer recoveryTimer = new(DispatcherPriority.Background);
    private readonly DispatcherTimer sourceTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromSeconds(1),
    };
    private WallpaperSettings? desktopRequest;
    private PlaybackState? desktopState;
    private nint desktopWindow;
    private int taskbarCreatedMessage;
    private int recoveryAttempts;
    private bool desktopVisible;
    private bool desktopCheckScheduled;
    private bool desktopManuallyPaused;
    private bool desktopPauseApplied;

    private bool DesktopRequested => desktopRequest is not null;
    private bool OnDesktop => desktopWindow != nint.Zero;

    private nint HandleWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message is 0x001A or 0x031A && settings.Appearance == AppearanceMode.System) // WM_SETTINGCHANGE / WM_THEMECHANGED
            Dispatcher.InvokeAsync(RefreshAppearance);
        if (message == DestroyMessage)
        {
            ReleaseQuickShortcut(hwnd);
            if (usageHotkeyRegistered)
                _ = UnregisterHotKey(hwnd, UsageHotkeyId);
            UnregisterDesktopSessionNotifications(hwnd);
            if (trayRegistered)
            {
                NativeMethods.RemoveTrayIcon(hwnd);
                trayRegistered = false;
            }
        }
        if (message == HotkeyMessage && wParam == UsageHotkeyId)
        {
            HandleUsageHotkey();
            handled = true;
            return nint.Zero;
        }
        if (message == HotkeyMessage && wParam == QuickTodoHotkeyId)
        {
            if (settings.Todo.QuickAddEnabled)
                ShowQuickTodo();
            handled = true;
            return nint.Zero;
        }
        if (message == SessionChangedMessage)
        {
            OnDesktopSessionChanged(wParam);
            if (wParam == SessionLocked || wParam == SessionUnlocked)
                usage.SetLocked(wParam == SessionLocked);
        }
        if (message == 0x0218 && (wParam == 4 || wParam == 18)) // WM_POWERBROADCAST suspend / automatic resume
        {
            usage.SetSuspended(wParam == 4);
            if (wParam == 18)
                Dispatcher.InvokeAsync(CheckReminders);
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
        if (!DesktopRequested)
            return nint.Zero;

        if ((message == DesktopHostDestroyedMessage && wParam == desktopWindow && OnDesktop)
            || message == DisplayChangedMessage || message == DpiChangedMessage || taskbarCreated)
            QueueDesktopCheck();

        return nint.Zero;
    }

    private void RestoreWallpaper()
    {
        if (!settings.WallpaperEnabled || settings.VideoPath is null)
        {
            UpdateDesktopControls();
            return;
        }

        desktopRequest = settings;
        TryRecoverDesktop();
    }

    private void ApplyWallpaper(object sender, RoutedEventArgs e)
    {
        if (!TrySaveProperties(out var item))
            return;

        try
        {
            var path = LocalVideoPath.Validate(library.VideoPath(item.Id));
            var requested = settings with
            {
                ManagedWallpaperId = item.Id,
                VideoPath = path,
                WallpaperEnabled = true,
                Volume = item.Volume,
                Scale = item.Scale,
            };

            if (desktopVisible && IsRequestedWallpaper(item.Id))
            {
                desktopPlayer.Configure(item.Volume, item.Scale);
                desktopRequest = requested;
                StopPreview();
                UpdateDesktopFrame();
                if (desktopVisible)
                    ChangeSettings(requested);
                return;
            }

            Marshal.ThrowExceptionForHR(NativeMethods.CreateDesktopHost(mainWindowSource?.Handle ?? nint.Zero, out var target));
            recoveryTimer.Stop();
            desktopManuallyPaused = false;
            recoveryAttempts = 0;
            desktopRequest = requested;
            StopPreview();
            AttachDesktop(target);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowStatus($"无法应用壁纸。{PlaybackError(ex)}", isError: true);
        }
    }

    private bool IsRequestedWallpaper(Guid id) => desktopRequest?.VideoPath is string path
        && string.Equals(path, library.VideoPath(id), StringComparison.OrdinalIgnoreCase);

    private void AttachDesktop(nint target)
    {
        ReleaseDesktopPlayback();
        desktopWindow = target;
        desktopPauseReason = GetDesktopPauseReason();
        try
        {
            var requested = desktopRequest!;
            desktopPlayer.Open(target, requested.VideoPath!);
            desktopPlayer.Configure(requested.Volume, requested.Scale);
            ConfigureDesktopRendering();
            desktopState = PlaybackState.Opening;
            desktopTimer.Start();
            sourceTimer.Start();
            DesktopSelectionChanged();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            HandleDesktopError(ex);
        }
    }

    private void QueueDesktopCheck()
    {
        if (desktopCheckScheduled)
            return;

        desktopCheckScheduled = true;
        Dispatcher.InvokeAsync(() =>
        {
            desktopCheckScheduled = false;
            if (!DesktopRequested)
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
            UpdateDesktopFrame();
        }, DispatcherPriority.ContextIdle);
    }

    private bool TryPositionDesktop() =>
        OnDesktop && NativeMethods.PositionDesktopHost(desktopWindow, desktopVisible) >= 0;

    private void BeginDesktopRecovery()
    {
        ReleaseDesktopPlayback();
        ScheduleRecovery();
        UpdateDesktopControls();
    }

    private void OnRecoveryTick(object? sender, EventArgs e) => TryRecoverDesktop();
    private void OnDesktopTick(object? sender, EventArgs e)
    {
        if (ShouldUpdateDesktop())
            UpdateDesktopFrame();
    }

    private void TryRecoverDesktop()
    {
        recoveryTimer.Stop();
        if (desktopRequest is not { VideoPath: string path } || OnDesktop)
            return;

        try
        {
            LocalVideoPath.Validate(path);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            StopMissingWallpaper();
            return;
        }
        if (!CheckWallpaperSource())
            return;

        ++recoveryAttempts;
        try
        {
            var result = NativeMethods.CreateDesktopHost(mainWindowSource?.Handle ?? nint.Zero, out var target);
            if (result >= 0)
            {
                AttachDesktop(target);
                return;
            }
            ScheduleRecovery();
            UpdateDesktopControls();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            HandleDesktopError(ex);
        }
    }

    private void ScheduleRecovery()
    {
        if (recoveryAttempts >= MaximumRecoveryAttempts)
        {
            StopWallpaper();
            ShowStatus("暂时无法恢复桌面壁纸，可重新应用。", isError: true);
            return;
        }
        recoveryTimer.Interval = TimeSpan.FromMilliseconds(250 * (1 << recoveryAttempts));
        recoveryTimer.Start();
    }

    private void UpdateDesktopFrame()
    {
        if (!desktopPlayer.IsOpen)
            return;

        try
        {
            var state = desktopPlayer.UpdateFrame();
            if (!desktopVisible && state == PlaybackState.Playing)
            {
                Marshal.ThrowExceptionForHR(NativeMethods.PositionDesktopHost(desktopWindow, show: true));
                desktopVisible = true;
                recoveryAttempts = 0;
                ChangeSettings(settings with
                {
                    VideoPath = desktopRequest!.VideoPath,
                    ManagedWallpaperId = desktopRequest.ManagedWallpaperId,
                    WallpaperEnabled = true,
                    Volume = desktopRequest.Volume,
                    Scale = desktopRequest.Scale,
                });
                if (ShouldPauseDesktop)
                {
                    SetDesktopPaused(true);
                    state = desktopPlayer.UpdateFrame();
                }
                DesktopSelectionChanged();
            }

            if (state is PlaybackState.Paused or PlaybackState.Ended)
                desktopTimer.Stop();
            if (desktopState != state)
            {
                desktopState = state;
                UpdateDesktopControls();
            }
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            HandleDesktopError(ex);
        }
    }

    private void ToggleDesktopPause(object sender, RoutedEventArgs e)
    {
        if (!desktopVisible)
            return;
        desktopManuallyPaused = desktopState != PlaybackState.Ended && !desktopManuallyPaused;
        SynchronizeDesktopPause();
    }

    private void SynchronizeDesktopPause()
    {
        var paused = ShouldPauseDesktop;
        if (desktopVisible && (paused != desktopPauseApplied || (!paused && desktopState == PlaybackState.Ended)))
        {
            try
            {
                SetDesktopPaused(paused);
                desktopTimer.Start();
                UpdateDesktopFrame();
            }
            catch (Exception ex) when (IsPlaybackError(ex))
            {
                HandleDesktopError(ex);
            }
        }
        UpdateDesktopControls();
    }

    private void SetDesktopPaused(bool paused)
    {
        if (paused)
            desktopPlayer.Pause();
        else
            desktopPlayer.Play();
        desktopPauseApplied = paused;
    }

    private void HandleDesktopError(Exception ex)
    {
        if (OnDesktop && !TryPositionDesktop())
        {
            BeginDesktopRecovery();
            return;
        }
        StopWallpaper();
        ShowStatus(PlaybackError(ex), isError: true);
    }

    private void StopWallpaperClicked(object sender, RoutedEventArgs e) => StopWallpaperFromControls();

    private void StopWallpaperFromControls()
    {
        StopWallpaper();
        ShowStatus("已停止桌面壁纸");
    }

    private void OnSourceTick(object? sender, EventArgs e)
    {
        if (!CheckWallpaperSource())
            return;

        RegisterDesktopSessionNotifications();
        RefreshDesktopPauseReason();
        UpdateRenderingInfo();
    }

    private bool CheckWallpaperSource()
    {
        if (desktopRequest is not { VideoPath: string path } request)
            return false;

        if (File.Exists(path) && (request.ManagedWallpaperId is not Guid id || library.HasEntry(id)))
            return true;

        StopMissingWallpaper();
        return false;
    }

    private void StopMissingWallpaper()
    {
        var id = desktopRequest?.ManagedWallpaperId;
        if (id is Guid itemId && !library.HasEntry(itemId))
            wallpapers.RemoveAll(item => item.Id == itemId);
        StopWallpaper(clearSelection: true);
        ShowStatus("壁纸文件或库记录已不存在，已停止播放。", isError: true);
    }

    private void StopWallpaper(bool clearSelection = false)
    {
        desktopRequest = null;
        desktopManuallyPaused = false;
        recoveryAttempts = 0;
        recoveryTimer.Stop();
        sourceTimer.Stop();
        ReleaseDesktopPlayback();
        ChangeSettings(clearSelection
            ? settings with { VideoPath = null, ManagedWallpaperId = null, WallpaperEnabled = false }
            : settings with { WallpaperEnabled = false });
        DesktopSelectionChanged();
    }

    private void ReleaseDesktopPlayback()
    {
        desktopTimer.Stop();
        desktopPlayer.Dispose();
        var window = desktopWindow;
        desktopWindow = nint.Zero;
        if (window != nint.Zero)
            NativeMethods.DestroyDesktopHost(window);
        desktopVisible = false;
        desktopPauseApplied = false;
        desktopState = null;
        ResetRenderingSample();
        UpdateRenderingInfo();
    }

    private void UpdateDesktopControls()
    {
        StopButton.IsEnabled = DesktopRequested;
        DesktopPauseButton.IsEnabled = desktopVisible;
        DesktopPauseButton.Content = desktopManuallyPaused || desktopState == PlaybackState.Ended ? "继续壁纸" : "暂停壁纸";
        if (desktopRequest?.VideoPath is not string path)
        {
            DesktopStatus.Text = "桌面壁纸未启用";
            return;
        }

        var item = wallpapers.FirstOrDefault(item => IsRequestedWallpaper(item.Id));
        var title = item?.Title ?? Path.GetFileNameWithoutExtension(path);
        if (item is null && desktopRequest.ManagedWallpaperId is null)
            title += "（库外视频）";
        var status = (!desktopVisible, desktopManuallyPaused, desktopPauseReason) switch
        {
            (true, _, _) => "正在准备",
            (_, true, _) => "已暂停",
            (_, _, DesktopPauseReason.Locked) => "已暂停（锁屏）",
            (_, _, DesktopPauseReason.Fullscreen) => "已暂停（全屏）",
            _ => "播放中",
        };
        DesktopStatus.Text = $"主屏 · {title} · {status}";
    }
}
