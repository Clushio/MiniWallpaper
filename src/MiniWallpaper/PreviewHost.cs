using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace MiniWallpaper;

public sealed class PreviewHost : HwndHost
{
    private const uint ChildWindow = 0x40000000;
    private const uint VisibleWindow = 0x10000000;
    private const uint ClipSiblings = 0x04000000;
    private const uint BlackRectangle = 0x00000004;
    private const int SizeMessage = 0x0005;
    private nint window;
    private nint player;

    internal bool HasVideo => player != nint.Zero;
    internal event EventHandler? SurfaceResized;

    internal void Open(string path)
    {
        CloseVideo();
        if (window == nint.Zero)
            throw new InvalidOperationException("预览窗口尚未准备好。");

        Marshal.ThrowExceptionForHR(NativeMethods.Open(window, path, out player));
    }

    internal PlaybackState UpdateFrame()
    {
        Marshal.ThrowExceptionForHR(NativeMethods.Update(player, out var state));
        return state;
    }

    internal void Play() => Marshal.ThrowExceptionForHR(NativeMethods.Play(player));

    internal void Pause() => Marshal.ThrowExceptionForHR(NativeMethods.Pause(player));

    internal void CloseVideo()
    {
        if (player == nint.Zero)
            return;

        NativeMethods.Close(player);
        player = nint.Zero;
    }

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        window = NativeMethods.CreateWindowEx(0, "STATIC", null,
            ChildWindow | VisibleWindow | ClipSiblings | BlackRectangle, 0, 0, 1, 1,
            parent.Handle, nint.Zero, nint.Zero, nint.Zero);
        if (window == nint.Zero)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return new HandleRef(this, window);
    }

    protected override nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == SizeMessage)
            SurfaceResized?.Invoke(this, EventArgs.Empty);
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    protected override void DestroyWindowCore(HandleRef handle)
    {
        CloseVideo();
        NativeMethods.DestroyWindow(handle.Handle);
        window = nint.Zero;
    }
}
