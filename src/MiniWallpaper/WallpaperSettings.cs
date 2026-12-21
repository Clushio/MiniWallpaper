using System.IO;
using System.Text.Json;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

internal enum AppearanceMode { Dark, Light, System }

internal sealed record WallpaperSettings
{
    public string? VideoPath { get; init; }
    public Guid? ManagedWallpaperId { get; init; }
    public string? LibraryDirectory { get; init; }
    public bool SkipRemovalConfirmation { get; init; }
    public int Volume { get; init; }
    public ScaleMode Scale { get; init; }
    public bool WallpaperEnabled { get; init; }
    public bool ReducedDesktopRendering { get; init; } = true;
    public bool PauseInFullscreen { get; init; } = true;
    public AppearanceMode Appearance { get; init; }
    public bool ReduceAnimations { get; init; }
    public bool ForceAnimations { get; init; }
    public BackupOptions Backup { get; init; } = new();
    public TodoOptions Todo { get; init; } = new();
}

internal sealed class SettingsStore(string path)
{
    internal string PathOnDisk => path;
    internal static string LocalPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniWallpaper", "settings.json");

    internal WallpaperSettings Load(out string? notice)
    {
        notice = null;
        try
        {
            var saved = LocalJson.Read<WallpaperSettings>(path);
            if (saved is null)
                throw new JsonException("Expected a settings object.");

            return saved with
            {
                Appearance = Enum.IsDefined(saved.Appearance) ? saved.Appearance : AppearanceMode.Dark,
                Volume = Math.Clamp(saved.Volume, 0, 100),
                Backup = (saved.Backup ?? new()).Validated(),
                Todo = (saved.Todo ?? new()).Validated(),
                WallpaperEnabled = saved.WallpaperEnabled && (saved.ManagedWallpaperId is not null || !string.IsNullOrWhiteSpace(saved.VideoPath)),
            };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new WallpaperSettings();
        }
        catch (Exception ex) when (WallpaperLibrary.IsStorageError(ex))
        {
            notice = "无法读取配置，已使用默认设置。";
            return new WallpaperSettings();
        }
    }

    internal void Save(WallpaperSettings settings) => LocalJson.Save(path, settings);
}
