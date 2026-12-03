using System.IO;
using Microsoft.Win32;

namespace MiniWallpaper;

internal enum StartupState
{
    Disabled,
    Enabled,
    Moved,
}

internal sealed class StartupRegistration(string executablePath, string runKey = StartupRegistration.RunKey)
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "MiniWallpaper";
    private readonly string command = $"\"{executablePath}\" --startup";

    internal StartupState GetState()
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKey);
        var value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        if (value is null)
            return StartupState.Disabled;

        return string.Equals(value as string, command, StringComparison.OrdinalIgnoreCase)
            ? StartupState.Enabled
            : StartupState.Moved;
    }

    internal void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var key = Registry.CurrentUser.OpenSubKey(runKey, writable: true);
            key?.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        if (command.Length > 260 || !File.Exists(executablePath))
            throw new InvalidOperationException("无法注册开机启动。请将程序解压到较短的本地路径后重试。");

        using var writableKey = Registry.CurrentUser.CreateSubKey(runKey);
        writableKey.SetValue(ValueName, command, RegistryValueKind.String);
    }
}
