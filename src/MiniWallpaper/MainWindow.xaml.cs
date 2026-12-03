using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace MiniWallpaper;

public partial class MainWindow : Window
{
    private static readonly Brush StatusColor = new SolidColorBrush(Color.FromRgb(180, 186, 210));
    private static readonly Brush ErrorColor = new SolidColorBrush(Color.FromRgb(255, 168, 180));
    private readonly PlaybackSession player = new();
    private readonly DispatcherTimer desktopTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(16),
    };
    private readonly DispatcherTimer settingsTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(350),
    };
    private readonly SettingsStore settingsStore;
    private WallpaperSettings settings;
    private HwndSource? mainWindowSource;
    private string? videoPath;
    private PlaybackState? playbackState;
    private bool settingsDirty;
    private bool rendering;
    private bool resizeScheduled;

    private int SelectedVolume => (int)VolumeSlider.Value;
    private ScaleMode SelectedScale => FillMode.IsChecked == true ? ScaleMode.Fill : ScaleMode.Fit;

    public MainWindow() : this(new SettingsStore(SettingsStore.LocalPath))
    {
    }

    internal MainWindow(SettingsStore store)
    {
        settingsStore = store;
        settings = store.Load(out var settingsNotice);
        InitializeComponent();
        VolumeSlider.Value = settings.Volume;
        FitMode.IsChecked = settings.Scale == ScaleMode.Fit;
        FillMode.IsChecked = settings.Scale == ScaleMode.Fill;
        UpdateVolumeLabel();
        ShowSettingsNotice(settingsNotice);

        Loaded += RestoreLastWallpaper;
        Preview.SurfaceResized += ResizePreview;
        desktopTimer.Tick += OnDesktopTick;
        recoveryTimer.Tick += OnRecoveryTick;
        settingsTimer.Tick += OnSettingsTick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        const uint useImmersiveDarkMode = 20;
        int enabled = 1;
        _ = NativeMethods.DwmSetWindowAttribute(handle, useImmersiveDarkMode, in enabled, sizeof(int));
        mainWindowSource = HwndSource.FromHwnd(handle);
        taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        mainWindowSource?.AddHook(HandleWindowMessage);
    }

    private void RestoreLastWallpaper(object sender, RoutedEventArgs e)
    {
        Loaded -= RestoreLastWallpaper;
        if (settings.VideoPath is null)
            return;

        if (!TrySetVideoPath(settings.VideoPath))
        {
            StopWallpaper();
            ShowIdle("上次的壁纸视频已移动或无法读取，请重新选择。", isError: true);
            return;
        }

        if (settings.WallpaperEnabled)
        {
            desktopRequested = true;
            BeginDesktopRecovery();
            TryRecoverDesktop();
        }
        else
        {
            ShowIdle("已记住上次使用的视频");
        }
    }

    private void SetSelectedVideo(string? path)
    {
        videoPath = path;
        VideoName.Text = path is null ? "未选择视频" : Path.GetFileName(path);
        VideoName.ToolTip = path;
    }

    private bool TrySetVideoPath(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        try
        {
            SetSelectedVideo(LocalVideoPath.Validate(candidate));
            return true;
        }
        catch (Exception ex) when (IsLocalFileError(ex))
        {
            return false;
        }
    }

    private static bool IsLocalFileError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException;

    private void ChooseVideo(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog
        {
            Title = "选择本地 MP4 视频",
            Filter = "MP4 视频 (*.mp4)|*.mp4",
            CheckFileExists = true,
            Multiselect = false,
        };
        if (picker.ShowDialog(this) != true)
            return;

        try
        {
            SetSelectedVideo(LocalVideoPath.Validate(picker.FileName));
        }
        catch (Exception ex) when (IsLocalFileError(ex))
        {
            ShowStatus(ex is InvalidDataException ? ex.Message : "无法读取此视频，请确认文件仍可访问。",
                isError: true);
            return;
        }

        StartPreview();
    }

    private void StartPreview()
    {
        if (videoPath is null)
            return;

        if (desktopRequested)
            StopWallpaper();
        else
            ReleasePlayback();
        Preview.Visibility = Visibility.Visible;
        Placeholder.Visibility = Visibility.Collapsed;
        PreviewFrame.UpdateLayout();

        try
        {
            OpenPlayback(Preview.Handle, videoPath);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
        }
    }

    private void OpenPlayback(nint window, string path)
    {
        player.Open(window, path);
        player.Configure(SelectedVolume, SelectedScale);
        SetPlaybackState(PlaybackState.Opening);
        StartRendering();
    }

    private void PlaybackOptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;

        UpdateVolumeLabel();
        ChangeSettings(settings with { Volume = SelectedVolume, Scale = SelectedScale });
        if (!player.IsOpen)
            return;

        try
        {
            player.Configure(SelectedVolume, SelectedScale);
            if (!rendering)
                UpdateFrame();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
        }
    }

    private void UpdateVolumeLabel() =>
        VolumeValue.Text = SelectedVolume == 0 ? "静音" : $"{SelectedVolume}%";

    private void ChangeSettings(WallpaperSettings updated, bool immediate = false)
    {
        if (settings != updated)
        {
            settings = updated;
            settingsDirty = true;
        }
        if (!settingsDirty)
            return;

        settingsTimer.Stop();
        if (immediate)
            SaveSettings();
        else
            settingsTimer.Start();
    }

    private void OnSettingsTick(object? sender, EventArgs e) => SaveSettings();

    private void SaveSettings()
    {
        settingsTimer.Stop();
        if (!settingsDirty)
            return;

        try
        {
            settingsStore.Save(settings);
            settingsDirty = false;
            ShowSettingsNotice(null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowSettingsNotice("无法写入配置。这次的设置可能无法保存。");
        }
    }

    private void ShowSettingsNotice(string? notice)
    {
        SettingsNotice.Text = notice ?? string.Empty;
        SettingsNotice.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void TogglePlayback(object sender, RoutedEventArgs e)
    {
        if (!player.IsOpen)
        {
            StartPreview();
            return;
        }

        try
        {
            if (playbackState == PlaybackState.Playing)
                player.Pause();
            else
                player.Play();

            StartRendering();
            UpdateFrame();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
        }
    }

    private void ResizePreview(object? sender, EventArgs e)
    {
        if (OnDesktop || rendering || resizeScheduled || !player.IsOpen)
            return;

        resizeScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            resizeScheduled = false;
            if (!OnDesktop && !rendering && player.IsOpen)
                UpdateFrame();
        }));
    }

    private void OnRendering(object? sender, EventArgs e) => UpdateFrame();

    private void OnDesktopTick(object? sender, EventArgs e) => UpdateFrame();

    private void UpdateFrame()
    {
        if (!player.IsOpen)
            return;

        try
        {
            var state = player.UpdateFrame();
            if (OnDesktop && !desktopVisible && state == PlaybackState.Playing)
                ShowDesktopFirstFrame();
            SetPlaybackState(state);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            HandlePlaybackFailure(ex);
        }
    }

    private void SetPlaybackState(PlaybackState state)
    {
        if (state is PlaybackState.Paused or PlaybackState.Ended)
            StopRendering();

        if (playbackState == state)
            return;

        playbackState = state;
        PlaybackButton.IsEnabled = state != PlaybackState.Opening;
        PlaybackButton.Content = state switch
        {
            PlaybackState.Playing => "暂停",
            PlaybackState.Ended => "重播",
            _ => "播放",
        };
        WallpaperButton.IsEnabled = OnDesktop || state != PlaybackState.Opening;
        WallpaperButton.Content = OnDesktop ? "停止壁纸" : "设为壁纸";
        ShowStatus(state switch
        {
            PlaybackState.Opening => OnDesktop ? "正在准备桌面壁纸…" : "正在打开视频…",
            PlaybackState.Playing => OnDesktop ? "主屏壁纸播放中" : "正在预览",
            PlaybackState.Paused => "已暂停",
            PlaybackState.Ended => "播放完毕",
            _ => string.Empty,
        });
    }

    private void ShowIdle(string message, bool isError = false)
    {
        Preview.Visibility = Visibility.Hidden;
        PlaceholderTitle.Text = "视频预览";
        PlaceholderDetails.Text = videoPath is null ? "打开本地 MP4 文件" : "点击播放预览当前视频";
        Placeholder.Visibility = Visibility.Visible;
        PlaybackButton.IsEnabled = videoPath is not null;
        PlaybackButton.Content = "播放";
        WallpaperButton.IsEnabled = videoPath is not null;
        WallpaperButton.Content = "设为壁纸";
        ShowStatus(message, isError);
    }

    private void ShowPlaybackError(Exception ex)
    {
        if (desktopRequested)
            StopWallpaper();
        else
            ReleasePlayback();
        var message = ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
            ? "无法加载播放器组件，请检查程序目录。"
            : $"无法播放这个 MP4，请确认文件完整且编码受 Windows 支持（0x{ex.HResult:X8}）。";
        ShowIdle(message, isError: true);
    }

    private void ShowStatus(string message, bool isError = false)
    {
        Status.Text = message;
        Status.Foreground = isError ? ErrorColor : StatusColor;
    }

    private static bool IsPlaybackError(Exception ex) =>
        ex is ExternalException or DllNotFoundException or EntryPointNotFoundException
            or BadImageFormatException or InvalidOperationException or ArgumentException
            or IOException or UnauthorizedAccessException or NotImplementedException;

    private void StartRendering()
    {
        if (rendering)
            return;

        if (OnDesktop)
            desktopTimer.Start();
        else
            CompositionTarget.Rendering += OnRendering;
        rendering = true;
    }

    private void StopRendering()
    {
        if (!rendering)
            return;

        desktopTimer.Stop();
        CompositionTarget.Rendering -= OnRendering;
        rendering = false;
    }

    private void ReleasePlayback()
    {
        StopRendering();
        player.Dispose();
        var oldDesktopWindow = desktopWindow;
        desktopWindow = nint.Zero;
        if (oldDesktopWindow != nint.Zero)
            NativeMethods.DestroyDesktopHost(oldDesktopWindow);
        desktopVisible = false;
        playbackState = null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        desktopRequested = false;
        recoveryTimer.Stop();
        ReleasePlayback();
        SaveSettings();
        mainWindowSource?.RemoveHook(HandleWindowMessage);
        Preview.SurfaceResized -= ResizePreview;
        desktopTimer.Tick -= OnDesktopTick;
        recoveryTimer.Tick -= OnRecoveryTick;
        settingsTimer.Tick -= OnSettingsTick;
    }
}
