using Microsoft.Win32;

namespace MiniWallpaper.Todo;

internal static class TodoNotificationRegistration
{
    internal const string AppId = "Clushio.MiniWallpaper";
    internal const string Activator = "{C0DBB415-1EB3-4A70-A560-B21BB1E88757}";
    internal const string ServerKey = @"Software\Classes\CLSID\" + Activator + @"\LocalServer32";
    internal const string IdentityKey = @"Software\Classes\AppUserModelId\" + AppId;

    internal static void Register(string executable)
    {
        Write(ServerKey, ("", $"\"{executable}\" --toast-activated"));
        Write(IdentityKey, ("DisplayName", "MiniWallpaper"), ("CustomActivator", Activator));
    }

    private static void Write(string key, params (string Name, string Value)[] values)
    {
        using (var existing = Registry.CurrentUser.OpenSubKey(key))
            if (existing is not null && values.All(value => Equals(existing.GetValue(value.Name), value.Value)))
                return;
        using var registration = Registry.CurrentUser.CreateSubKey(key);
        foreach (var value in values)
            registration.SetValue(value.Name, value.Value, RegistryValueKind.String);
    }
}
