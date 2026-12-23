using System.Runtime.InteropServices;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32)]

namespace MiniWallpaper;

internal enum PlaybackState
{
    Opening,
    Playing,
    Paused,
    Ended,
}

internal enum ScaleMode
{
    Fit,
    Fill,
}

internal enum TrayCommand
{
    Open = 1,
    Stop = 2,
    Exit = 3,
    ToggleUsage = 4,
    QuickTodo = 5,
}

[StructLayout(LayoutKind.Sequential)]
internal struct ThumbnailInfo
{
    internal int Width;
    internal int Height;
    internal int VideoWidth;
    internal int VideoHeight;
    internal long Duration;
}

[StructLayout(LayoutKind.Sequential)]
internal struct RenderingStats
{
    internal ulong PresentedFrames;
    internal uint VideoWidth;
    internal uint VideoHeight;
    internal uint RenderWidth;
    internal uint RenderHeight;
    internal uint UsesWarp;
}

[StructLayout(LayoutKind.Sequential)]
internal struct WindowBounds
{
    internal int Left;
    internal int Top;
    internal int Right;
    internal int Bottom;

    internal readonly bool Covers(WindowBounds bounds) =>
        Left <= bounds.Left && Top <= bounds.Top && Right >= bounds.Right && Bottom >= bounds.Bottom;
}

[StructLayout(LayoutKind.Sequential)]
internal struct ScreenPoint
{
    internal int X;
    internal int Y;
}

[StructLayout(LayoutKind.Sequential)]
internal struct MonitorInfo
{
    internal uint Size;
    internal WindowBounds Bounds;
    internal WindowBounds WorkArea;
    internal uint Flags;
}

internal static partial class NativeMethods
{
    private const string PlayerDll = "MiniWallpaper.Native.dll";

    [LibraryImport("kernel32.dll", EntryPoint = "K32EmptyWorkingSet")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool EmptyWorkingSet(nint process);

    [LibraryImport("kernel32.dll")]
    internal static partial nint GetCurrentProcess();

    [LibraryImport(PlayerDll, EntryPoint = "MW_ReadThumbnail", StringMarshalling = StringMarshalling.Utf16)]
    internal static unsafe partial int ReadThumbnail(string path, byte* pixels, int limit, out ThumbnailInfo info);

    [LibraryImport(PlayerDll, EntryPoint = "MW_Open", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int Open(nint target, string path, out nint player);

    [LibraryImport(PlayerDll, EntryPoint = "MW_Play")]
    internal static partial int Play(nint player);

    [LibraryImport(PlayerDll, EntryPoint = "MW_Pause")]
    internal static partial int Pause(nint player);

    [LibraryImport(PlayerDll, EntryPoint = "MW_Configure")]
    internal static partial int Configure(nint player, int volume, ScaleMode scale);

    [LibraryImport(PlayerDll, EntryPoint = "MW_SetDesktopLimit")]
    internal static partial int SetDesktopLimit(nint player, [MarshalAs(UnmanagedType.Bool)] bool enabled);

    [LibraryImport(PlayerDll, EntryPoint = "MW_GetRenderingStats")]
    internal static partial int GetRenderingStats(nint player, out RenderingStats stats);

    [LibraryImport(PlayerDll, EntryPoint = "MW_Update")]
    internal static partial int Update(nint player, out PlaybackState state);

    [LibraryImport(PlayerDll, EntryPoint = "MW_Close")]
    internal static partial void Close(nint player);

    [LibraryImport(PlayerDll, EntryPoint = "MW_CreateObservedDesktopHost")]
    internal static partial int CreateDesktopHost(nint listener, out nint window);

    [LibraryImport(PlayerDll, EntryPoint = "MW_PositionDesktopHost")]
    internal static partial int PositionDesktopHost(nint window, [MarshalAs(UnmanagedType.Bool)] bool show);

    [LibraryImport(PlayerDll, EntryPoint = "MW_DestroyDesktopHost")]
    internal static partial void DestroyDesktopHost(nint window);

    [LibraryImport(PlayerDll, EntryPoint = "MW_RegisterUsageTrayIcon")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterTrayIcon(nint owner, int message, [MarshalAs(UnmanagedType.Bool)] bool recording);

    [LibraryImport(PlayerDll, EntryPoint = "MW_RemoveTrayIcon")]
    internal static partial void RemoveTrayIcon(nint owner);

    [LibraryImport(PlayerDll, EntryPoint = "MW_ShowUsageTrayMenu")]
    internal static partial TrayCommand ShowTrayMenu(nint owner, [MarshalAs(UnmanagedType.Bool)] bool allowStop, int recording);

    [LibraryImport(PlayerDll, EntryPoint = "MW_SetTodoTrayNotice", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetTodoTrayNotice(nint owner, string title, string text);

    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    internal static partial int RegisterWindowMessage(string name);

    [LibraryImport("user32.dll", EntryPoint = "CreateWindowExW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    internal static partial nint CreateWindowEx(
        uint extendedStyle, string className, string? title, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool DestroyWindow(nint window);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmSetWindowAttribute(nint window, uint attribute, in int value, uint size);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint window, uint attribute, out WindowBounds bounds, uint size);

    [LibraryImport("user32.dll")]
    internal static partial nint GetForegroundWindow();

    [LibraryImport("user32.dll")]
    internal static partial nint GetShellWindow();

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    internal static unsafe partial int GetClassName(nint window, char* className, int capacity);

    [LibraryImport("user32.dll")]
    internal static partial nint MonitorFromPoint(ScreenPoint point, uint flags);

    [LibraryImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WTSRegisterSessionNotification(nint window, uint flags);

    [LibraryImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool WTSUnRegisterSessionNotification(nint window);
}
