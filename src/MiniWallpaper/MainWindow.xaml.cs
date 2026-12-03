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
    private PlaybackState? playbackState;
    private bool rendering;
    private bool resizeScheduled;

    public MainWindow()
    {
        InitializeComponent();
        Preview.SurfaceResized += ResizePreview;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        const uint useImmersiveDarkMode = 20;
        int enabled = 1;
        _ = NativeMethods.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,
            useImmersiveDarkMode, in enabled, sizeof(int));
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

        string path;
        try
        {
            path = LocalVideoPath.Validate(picker.FileName);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            ShowStatus(ex is InvalidDataException ? ex.Message : "无法读取此视频，请确认文件仍可访问。",
                isError: true);
            return;
        }

        StopRendering();
        playbackState = null;
        VideoName.Text = Path.GetFileName(path);
        VideoName.ToolTip = path;
        Preview.Visibility = Visibility.Visible;
        Placeholder.Visibility = Visibility.Collapsed;
        PreviewFrame.UpdateLayout();

        try
        {
            Preview.Open(path);
            SetPlaybackState(PlaybackState.Opening);
            StartRendering();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
        }
    }

    private void TogglePlayback(object sender, RoutedEventArgs e)
    {
        if (!Preview.HasVideo)
            return;

        try
        {
            if (playbackState == PlaybackState.Playing)
                Preview.Pause();
            else
                Preview.Play();

            StartRendering();
            UpdatePreview();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            ShowPlaybackError(ex);
        }
    }

    private void ResizePreview(object? sender, EventArgs e)
    {
        if (rendering || resizeScheduled || !Preview.HasVideo)
            return;

        resizeScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            resizeScheduled = false;
            if (!rendering && Preview.HasVideo)
                UpdatePreview();
        }));
    }

    private void OnRendering(object? sender, EventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        if (!Preview.HasVideo)
            return;

        try
        {
            SetPlaybackState(Preview.UpdateFrame());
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
        ShowStatus(state switch
        {
            PlaybackState.Opening => "正在打开视频…",
            PlaybackState.Playing => "正在预览 · 静音",
            PlaybackState.Paused => "已暂停",
            PlaybackState.Ended => "播放完毕",
            _ => string.Empty,
        });
    }

    private void ShowPlaybackError(Exception ex)
    {
        StopRendering();
        Preview.CloseVideo();
        playbackState = null;
        Preview.Visibility = Visibility.Hidden;
        Placeholder.Visibility = Visibility.Visible;
        PlaybackButton.IsEnabled = false;
        PlaybackButton.Content = "播放";
        var message = ex is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException
            ? "无法加载播放器组件，请检查程序目录。"
            : $"无法预览这个 MP4，请确认文件完整且编码受 Windows 支持（0x{ex.HResult:X8}）。";
        ShowStatus(message, isError: true);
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

        CompositionTarget.Rendering += OnRendering;
        rendering = true;
    }

    private void StopRendering()
    {
        if (!rendering)
            return;

        CompositionTarget.Rendering -= OnRendering;
        rendering = false;
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRendering();
        Preview.SurfaceResized -= ResizePreview;
        Preview.CloseVideo();
        base.OnClosed(e);
    }
}
