using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MiniWallpaper.Usage;

internal readonly record struct WindowsInput(uint Tick, TimeSpan Idle);

internal sealed class WindowsUsageSource
{
    private const uint QueryLimitedInformation = 0x1000;
    private const int InsufficientBuffer = 122;
    private nint lastWindow;
    private uint lastProcess;
    private UsageApp? lastApp;
    private readonly Dictionary<string, string?> descriptions = new(StringComparer.OrdinalIgnoreCase);

    internal uint ForegroundProcess => lastProcess;
    internal string? ActualImagePath { get; private set; }
    internal string? ForegroundImagePath { get; private set; }

    internal static WindowsInput? ReadInput()
    {
        var input = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
        if (!GetLastInputInfo(ref input))
            return null;
        var age = unchecked((uint)Environment.TickCount - input.Tick);
        return age <= int.MaxValue ? new(input.Tick, TimeSpan.FromMilliseconds(age)) : null;
    }

    internal static bool IsSessionLocked()
    {
        const int sessionInfoEx = 25;
        if (!WTSQuerySessionInformation(0, -1, sessionInfoEx, out var buffer, out var bytes))
            return false;

        try
        {
            // WTSINFOEX_LEVEL1 has eight-byte alignment on the application's x64 target.
            const int sessionFlagsOffset = 16;
            return bytes >= sessionFlagsOffset + sizeof(int) && Marshal.ReadInt32(buffer) == 1
                && Marshal.ReadInt32(buffer, sessionFlagsOffset) == 0;
        }
        finally { WTSFreeMemory(buffer); }
    }

    internal UsageApp? ReadForeground()
    {
        var window = NativeMethods.GetForegroundWindow();
        if (window == 0 || window == NativeMethods.GetShellWindow())
            return null;
        _ = GetWindowThreadProcessId(window, out var pid);
        if (pid == 0 || pid == (uint)Environment.ProcessId)
            return null;
        if (window == lastWindow && pid == lastProcess)
            return lastApp;

        var name = new StringBuilder(64);
        if (GetClassName(window, name, name.Capacity) == 0
            || name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "MultitaskingViewFrame")
            return null;

        var processToResolve = pid;
        if (name.ToString() == "ApplicationFrameWindow")
        {
            var child = FindWindowEx(window, 0, "Windows.UI.Core.CoreWindow", null);
            if (child != 0)
            {
                _ = GetWindowThreadProcessId(child, out var childProcess);
                if (childProcess != 0)
                    processToResolve = childProcess;
            }
        }

        var app = Resolve(processToResolve, out var imagePath);
        if (app is null)
            return null;
        lastWindow = window;
        lastProcess = pid;
        ForegroundImagePath = imagePath;
        return lastApp = app;
    }

    private UsageApp? Resolve(uint pid, out string? imagePath)
    {
        imagePath = null;
        using var process = OpenProcess(QueryLimitedInformation, false, pid);
        var image = new StringBuilder(1024);
        var size = image.Capacity;
        if (process.IsInvalid || !QueryFullProcessImageName(process, 0, image, ref size))
            return null;

        var actualPath = image.ToString();
        var executable = Path.GetFileNameWithoutExtension(actualPath);
        var key = executable.ToLowerInvariant();
        if (key is "applicationframehost" or "searchhost" or "searchapp" or "startmenuexperiencehost"
            or "shellexperiencehost" or "lockapp" or "logonui" or "textinputhost")
            return null;

        var rawKey = "exe:" + key;
        var app = new UsageApp(rawKey, UsageAppIdentity.FriendlyName(rawKey) ?? executable);
        var idLength = 0;
        if (UsageAppIdentity.MainExecutables(UsageAppIdentity.KeyFor(rawKey)).Count == 0
            && GetApplicationUserModelId(process, ref idLength, null) == InsufficientBuffer && idLength is > 0 and <= 512)
        {
            var appId = new StringBuilder(idLength);
            if (GetApplicationUserModelId(process, ref idLength, appId) == 0)
                app = app with { Key = "package:" + appId.ToString().ToLowerInvariant() };
        }
        if (app.Name == executable)
        {
            if (!descriptions.TryGetValue(actualPath, out var description))
            {
                if (descriptions.Count >= 256)
                    descriptions.Clear();
                descriptions[actualPath] = description = ReadDescription(actualPath, executable);
            }
            if (description is not null)
                app = app with { Name = description };
        }
        ActualImagePath = actualPath;
        imagePath = PreferredImagePath(actualPath, UsageAppIdentity.Normalize(app).Key, executable);
        return app;
    }

    internal static UsageApp ApplicationFromImage(string path)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        var key = "exe:" + name.ToLowerInvariant();
        var app = new UsageApp(key, UsageAppIdentity.FriendlyName(key) ?? name);
        return app.Name != name ? app : app with { Name = ReadDescription(path, name) ?? name };
    }

    private static string? ReadDescription(string path, string executable)
    {
        try
        {
            var root = Path.GetPathRoot(path);
            if (root is not { Length: 3 } || root[1] != ':' || new DriveInfo(root).DriveType == DriveType.Network)
                return null;
            var version = FileVersionInfo.GetVersionInfo(path);
            return Friendly(version.FileDescription) ?? Friendly(version.ProductName);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or System.Security.SecurityException)
        {
            return null;
        }

        string? Friendly(string? value)
        {
            var text = value?.Trim();
            return text is { Length: > 1 and <= 80 } && !text.Any(char.IsControl)
                && !string.Equals(text, executable, StringComparison.OrdinalIgnoreCase)
                && !text.Equals(executable + ".exe", StringComparison.OrdinalIgnoreCase) ? text : null;
        }
    }

    private static string? PreferredImagePath(string path, string key, string executable)
    {
        var main = UsageAppIdentity.MainExecutables(key);
        if (main.Count == 0 || main.Contains(executable + ".exe", StringComparer.OrdinalIgnoreCase)
            || executable.StartsWith("MobaXterm_", StringComparison.OrdinalIgnoreCase))
            return path;
        var directory = Path.GetDirectoryName(path);
        for (var depth = 0; depth < 4 && directory is not null; depth++, directory = Path.GetDirectoryName(directory))
            foreach (var program in main)
            {
                var candidate = Path.Combine(directory, program);
                if (File.Exists(candidate))
                    return candidate;
            }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInput { internal uint Size; internal uint Tick; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassName(nint window, StringBuilder name, int capacity);
    [DllImport("user32.dll", EntryPoint = "FindWindowExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowEx(nint parent, nint after, string windowClass, string? title);
    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint process);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder image, ref int length);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref int length, StringBuilder? appId);
    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformation(nint server, int sessionId, int kind, out nint buffer, out int bytes);
    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(nint memory);
}
