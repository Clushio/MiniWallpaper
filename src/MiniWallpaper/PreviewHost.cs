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

    internal event EventHandler? SurfaceResized;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var window = NativeMethods.CreateWindowEx(0, "STATIC", null,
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
        NativeMethods.DestroyWindow(handle.Handle);
    }
}
