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
    private const int DisplayChangedMessage = 0x007E;
    private static readonly Brush StatusColor = new SolidColorBrush(Color.FromRgb(180, 186, 210));
    private static readonly Brush ErrorColor = new SolidColorBrush(Color.FromRgb(255, 168, 180));
    private readonly PlaybackSession player = new();
    private readonly DispatcherTimer desktopTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(16),
    };
    private HwndSource? mainWindowSource;
    private string? videoPath;
    private PlaybackState? playbackState;
    private nint desktopWindow;
    private bool desktopVisible;
    private bool rendering;
    private bool resizeScheduled;

    private bool OnDesktop => desktopWindow != nint.Zero;
    private int SelectedVolume => (int)VolumeSlider.Value;
    private ScaleMode SelectedScale => FillMode.IsChecked == true ? ScaleMode.Fill : ScaleMode.Fit;

    public MainWindow()
    {
        InitializeComponent();
        Preview.SurfaceResized += ResizePreview;
        desktopTimer.Tick += OnDesktopTick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        const uint useImmersiveDarkMode = 20;
        int enabled = 1;
        _ = NativeMethods.DwmSetWindowAttribute(handle, useImmersiveDarkMode, in enabled, sizeof(int));
        mainWindowSource = HwndSource.FromHwnd(handle);
        mainWindowSource?.AddHook(HandleWindowMessage);
    }

    private nint HandleWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == DisplayChangedMessage && OnDesktop)
            Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(ResizeDesktop));
        return nint.Zero;
    }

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
            videoPath = LocalVideoPath.Validate(picker.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            ShowStatus(ex is InvalidDataException ? ex.Message : "无法读取此视频，请确认文件仍可访问。",
                isError: true);
            return;
        }

        VideoName.Text = Path.GetFileName(videoPath);
        VideoName.ToolTip = videoPath;
        StartPreview();
    }

    private void StartPreview()
    {
        if (videoPath is null)
            return;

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

    private void ToggleWallpaper(object sender, RoutedEventArgs e)
    {
        if (OnDesktop)
        {
            ReleasePlayback();
            ShowIdle("已停止壁纸");
            return;
        }
        if (videoPath is null)
            return;

        nint target;
        try
        {
            Marshal.ThrowExceptionForHR(NativeMethods.CreateDesktopHost(out target));
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowStatus($"无法连接到桌面壁纸层（0x{ex.HResult:X8}）。", isError: true);
            return;
        }

        ReleasePlayback();
        desktopWindow = target;
        Preview.Visibility = Visibility.Hidden;
        PlaceholderTitle.Text = "主屏壁纸";
        PlaceholderDetails.Text = "视频已切换到桌面";
        Placeholder.Visibility = Visibility.Visible;

        try
        {
            OpenPlayback(desktopWindow, videoPath);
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

        VolumeValue.Text = SelectedVolume == 0 ? "静音" : $"{SelectedVolume}%";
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

    private void ResizeDesktop()
    {
        if (!OnDesktop)
            return;

        try
        {
            Marshal.ThrowExceptionForHR(NativeMethods.PositionDesktopHost(desktopWindow, desktopVisible));
            UpdateFrame();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
        }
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
            {
                Marshal.ThrowExceptionForHR(NativeMethods.PositionDesktopHost(desktopWindow, show: true));
                desktopVisible = true;
            }
            SetPlaybackState(state);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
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
        if (OnDesktop)
            NativeMethods.DestroyDesktopHost(desktopWindow);
        desktopWindow = nint.Zero;
        desktopVisible = false;
        playbackState = null;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;

        ReleasePlayback();
        mainWindowSource?.RemoveHook(HandleWindowMessage);
        Preview.SurfaceResized -= ResizePreview;
        desktopTimer.Tick -= OnDesktopTick;
    }
}
