using System.Runtime.InteropServices;

namespace MiniWallpaper;

internal sealed class PlaybackSession : IDisposable
{
    private nint player;

    internal bool IsOpen => player != nint.Zero;

    internal void Open(nint target, string path)
    {
        Dispose();
        if (target == nint.Zero)
            throw new InvalidOperationException("视频窗口尚未准备好。");

        Marshal.ThrowExceptionForHR(NativeMethods.Open(target, path, out player));
    }

    internal void Configure(int volume, ScaleMode scale) =>
        Marshal.ThrowExceptionForHR(NativeMethods.Configure(player, volume, scale));

    internal void SetDesktopLimit(bool enabled) =>
        Marshal.ThrowExceptionForHR(NativeMethods.SetDesktopLimit(player, enabled));

    internal bool TryGetRenderingStats(out RenderingStats stats) =>
        NativeMethods.GetRenderingStats(player, out stats) >= 0;

    internal PlaybackState UpdateFrame()
    {
        Marshal.ThrowExceptionForHR(NativeMethods.Update(player, out var state));
        return state;
    }

    internal void Play() => Marshal.ThrowExceptionForHR(NativeMethods.Play(player));

    internal void Pause() => Marshal.ThrowExceptionForHR(NativeMethods.Pause(player));

    public void Dispose()
    {
        if (player == nint.Zero)
            return;

        NativeMethods.Close(player);
        player = nint.Zero;
    }
}
