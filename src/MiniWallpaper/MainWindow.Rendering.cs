using System.Diagnostics;
using System.Windows;

namespace MiniWallpaper;

public partial class MainWindow
{
    private static readonly long DesktopFramePeriod = (Stopwatch.Frequency + 29) / 30;
    private long nextDesktopFrame;
    private long renderingSampleTime;
    private ulong renderingSampleFrames;

    private void DesktopRenderingPreferenceChanged(object sender, RoutedEventArgs e)
    {
        ChangeSettings(settings with { ReducedDesktopRendering = ReducedDesktopRenderingCheckBox.IsChecked == true });
        if (desktopPlayer.IsOpen)
        {
            try
            {
                ConfigureDesktopRendering();
                UpdateDesktopFrame();
            }
            catch (Exception ex) when (IsPlaybackError(ex))
            {
                HandleDesktopError(ex);
            }
        }
        ResetRenderingSample();
        UpdateRenderingInfo();
    }

    private void ConfigureDesktopRendering()
    {
        desktopPlayer.SetDesktopLimit(settings.ReducedDesktopRendering);
        nextDesktopFrame = 0;
    }

    private bool ShouldUpdateDesktop()
    {
        if (!settings.ReducedDesktopRendering || desktopState != PlaybackState.Playing)
            return true;

        var now = Stopwatch.GetTimestamp();
        if (now < nextDesktopFrame)
            return false;

        // Keep a steady cadence through dispatcher jitter without replaying missed ticks.
        nextDesktopFrame = now - nextDesktopFrame >= DesktopFramePeriod
            ? now + DesktopFramePeriod
            : nextDesktopFrame + DesktopFramePeriod;
        return true;
    }

    private void ResetRenderingSample()
    {
        renderingSampleTime = 0;
        renderingSampleFrames = 0;
    }

    private void UpdateRenderingInfo()
    {
        if (!DesktopRenderingInfo.IsVisible)
            return;
        if (!desktopPlayer.IsOpen || !desktopPlayer.TryGetRenderingStats(out var stats)
            || stats.RenderWidth == 0 || stats.RenderHeight == 0)
        {
            DesktopRenderingInfo.Text = DesktopRequested ? "正在等待桌面画面。" : "应用一张壁纸后可查看实际输出。";
            return;
        }

        var timestamp = Stopwatch.GetTimestamp();
        var info = $"源视频 {stats.VideoWidth} × {stats.VideoHeight} · 桌面输出 {stats.RenderWidth} × {stats.RenderHeight}";
        if (renderingSampleTime > 0 && stats.PresentedFrames >= renderingSampleFrames)
        {
            var seconds = Stopwatch.GetElapsedTime(renderingSampleTime, timestamp).TotalSeconds;
            if (seconds >= 0.2)
                info += $" · 提交 {(stats.PresentedFrames - renderingSampleFrames) / seconds:0.0} FPS";
        }
        if (stats.UsesWarp != 0)
            info += " · 软件渲染（WARP）";

        renderingSampleTime = timestamp;
        renderingSampleFrames = stats.PresentedFrames;
        DesktopRenderingInfo.Text = info;
    }
}
