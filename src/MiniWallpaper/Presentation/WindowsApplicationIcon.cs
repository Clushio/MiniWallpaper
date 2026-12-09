using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace MiniWallpaper.Presentation;

internal sealed class WindowsApplicationIcon
{
    private const int IconSize = 32;
    private Dictionary<string, string>? shortcuts;

    internal BitmapSource? GetImage(string key, string? observedPath)
    {
        try
        {
            if (key.StartsWith("package:", StringComparison.Ordinal))
                return ExtractPackage(key["package:".Length..]) ?? ExtractExecutable(observedPath);
            if (!key.StartsWith("exe:", StringComparison.Ordinal))
                return null;

            var name = key["exe:".Length..];
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                return null;
            return ExtractExecutable(observedPath) ?? ExtractExecutable(FindExecutable(name));
        }
        catch (Exception error) when (ApplicationIcons.IsIconError(error)) { return null; }
    }

    private string? FindExecutable(string name)
    {
        var file = name + ".exe";
        var paths = @"Software\Microsoft\Windows\CurrentVersion\App Paths\" + file;
        foreach (var (hive, view) in new[] { (RegistryHive.CurrentUser, RegistryView.Default),
                     (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32) })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var entry = root.OpenSubKey(paths);
            var value = (entry?.GetValue(null) as string)?.Trim('"');
            if (IsLocalExecutable(value))
                return value;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        foreach (var directory in new[] { windows, Environment.SystemDirectory })
        {
            var path = Path.Combine(directory, file);
            if (IsLocalExecutable(path))
                return path;
        }
        var processes = Process.GetProcessesByName(name);
        try
        {
            foreach (var process in processes)
            {
                try
                {
                    var path = process.MainModule?.FileName;
                    if (IsLocalExecutable(path))
                        return path;
                }
                catch (Exception error) when (ApplicationIcons.IsIconError(error)) { }
            }
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
        shortcuts ??= ReadStartMenuTargets();
        return shortcuts.GetValueOrDefault(file);
    }

    private static Dictionary<string, string> ReadStartMenuTargets()
    {
        Dictionary<string, string> targets = new(StringComparer.OrdinalIgnoreCase);
        var shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType is null || Activator.CreateInstance(shellType) is not { } shell)
            return targets;

        try
        {
            foreach (var folder in new[] { Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms })
            {
                var path = Environment.GetFolderPath(folder);
                if (!Directory.Exists(path))
                    continue;
                foreach (var link in Directory.EnumerateFiles(path, "*.lnk", new EnumerationOptions
                {
                    RecurseSubdirectories = true, IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
                }))
                {
                    try
                    {
                        var shortcut = ((dynamic)shell).CreateShortcut(link);
                        try
                        {
                            string? destination = shortcut.TargetPath;
                            if (IsLocalExecutable(destination))
                                targets.TryAdd(Path.GetFileName(destination)!, destination!);
                        }
                        finally { _ = Marshal.ReleaseComObject(shortcut); }
                    }
                    catch (Exception error) when (ApplicationIcons.IsIconError(error)) { }
                }
            }
        }
        finally { _ = Marshal.ReleaseComObject(shell); }
        return targets;
    }

    private static bool IsLocalExecutable(string? path) =>
        path is { Length: > 3 } && path[1] == ':' && Path.IsPathFullyQualified(path)
        && string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)
        && new DriveInfo(Path.GetPathRoot(path)!).DriveType is DriveType.Fixed or DriveType.Removable or DriveType.Ram
        && File.Exists(path);

    private static BitmapSource? ExtractExecutable(string? path)
    {
        if (!IsLocalExecutable(path) || ExtractIconEx(path!, 0, out var icon, 0, 1) != 1 || icon == 0)
            return null;

        try
        {
            var image = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(IconSize, IconSize));
            image.Freeze();
            return image;
        }
        finally { _ = DestroyIcon(icon); }
    }

    private static BitmapSource? ExtractPackage(string appId)
    {
        if (appId.Length == 0 || appId.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-' or '.' or '!')))
            return null;
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(@"shell:AppsFolder\" + appId, 0, in id, out var factory) < 0)
            return null;

        try
        {
            const int iconOnly = 4;
            if (factory.GetImage(new NativeSize(IconSize, IconSize), iconOnly, out var bitmap) < 0)
                return null;
            try
            {
                var image = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromWidthAndHeight(IconSize, IconSize));
                image.Freeze();
                return image;
            }
            finally { _ = DeleteObject(bitmap); }
        }
        finally { _ = Marshal.ReleaseComObject(factory); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeSize(int width, int height)
    {
        internal readonly int Width = width;
        internal readonly int Height = height;
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, int flags, out nint bitmap);
    }

    [DllImport("shell32.dll", EntryPoint = "SHCreateItemFromParsingName", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, in Guid id,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint ExtractIconEx(string path, int index, out nint largeIcon, nint smallIcon, uint count);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(nint handle);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint handle);
}
