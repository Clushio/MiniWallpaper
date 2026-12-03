using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace MiniWallpaper;

public partial class MainWindow
{
    private readonly PlaybackSession previewPlayer = new();
    private PlaybackState? previewState;
    private bool renderPreview;
    private bool previewResizeScheduled;

    private void TogglePreview(object sender, RoutedEventArgs e)
    {
        if (selectedWallpaper is not { } item)
            return;

        try
        {
            if (previewPlayer.IsOpen)
            {
                if (previewState == PlaybackState.Playing)
                    previewPlayer.Pause();
                else
                    previewPlayer.Play();
            }
            else
            {
                var path = LocalVideoPath.Validate(library.VideoPath(item.Id));
                Preview.Visibility = Visibility.Visible;
                PreviewFrame.UpdateLayout();
                previewPlayer.Open(Preview.Handle, path);
                previewPlayer.Configure(SelectedVolume, SelectedScale);
            }
            StartPreviewRendering();
            UpdatePreviewFrame();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            StopPreview();
            ShowStatus(PlaybackError(ex), isError: true);
        }
    }

    private void ConfigurePreview()
    {
        if (!previewPlayer.IsOpen)
            return;
        try
        {
            previewPlayer.Configure(SelectedVolume, SelectedScale);
            if (!renderPreview)
                UpdatePreviewFrame();
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            StopPreview();
            ShowStatus(PlaybackError(ex), isError: true);
        }
    }

    private void ResizePreview(object? sender, EventArgs e)
    {
        if (!previewPlayer.IsOpen || renderPreview || previewResizeScheduled)
            return;
        previewResizeScheduled = true;
        Dispatcher.InvokeAsync(() =>
        {
            previewResizeScheduled = false;
            if (!renderPreview)
                UpdatePreviewFrame();
        }, DispatcherPriority.ContextIdle);
    }

    private void StartPreviewRendering()
    {
        if (renderPreview)
            return;
        renderPreview = true;
        CompositionTarget.Rendering += OnPreviewRendering;
    }

    private void StopPreviewRendering()
    {
        if (!renderPreview)
            return;
        renderPreview = false;
        CompositionTarget.Rendering -= OnPreviewRendering;
    }

    private void OnPreviewRendering(object? sender, EventArgs e) => UpdatePreviewFrame();

    private void UpdatePreviewFrame()
    {
        if (!previewPlayer.IsOpen)
            return;
        try
        {
            var state = previewPlayer.UpdateFrame();
            if (state is PlaybackState.Paused or PlaybackState.Ended)
                StopPreviewRendering();
            if (previewState == state)
                return;
            previewState = state;
            PlaybackButton.IsEnabled = state != PlaybackState.Opening;
            PlaybackButton.Content = state switch
            {
                PlaybackState.Opening => "正在打开…",
                PlaybackState.Playing => "暂停预览",
                PlaybackState.Ended => "重播",
                _ => "继续预览",
            };
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            StopPreview();
            ShowStatus(PlaybackError(ex), isError: true);
        }
    }

    private void StopPreview()
    {
        StopPreviewRendering();
        previewPlayer.Dispose();
        previewState = null;
        Preview.Visibility = Visibility.Hidden;
        PlaybackButton.Content = "播放预览";
        PlaybackButton.IsEnabled = true;
    }
}
