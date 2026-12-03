using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniWallpaper;

internal sealed record WallpaperSettings
{
    public string? VideoPath { get; init; }
    public int Volume { get; init; }
    public ScaleMode Scale { get; init; }
    public bool WallpaperEnabled { get; init; }
}

internal sealed class SettingsStore(string path)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<ScaleMode>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    internal static string LocalPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniWallpaper", "settings.json");

    internal WallpaperSettings Load(out string? notice)
    {
        notice = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            var saved = JsonSerializer.Deserialize<WallpaperSettings>(stream, JsonOptions);
            if (saved is null)
                throw new JsonException("Expected a settings object.");

            return saved with
            {
                Volume = Math.Clamp(saved.Volume, 0, 100),
                WallpaperEnabled = saved.WallpaperEnabled && !string.IsNullOrWhiteSpace(saved.VideoPath),
            };
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new WallpaperSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            notice = "无法读取配置，已使用默认设置。";
            return new WallpaperSettings();
        }
    }

    internal void Save(WallpaperSettings settings)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $"settings-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, settings, JsonOptions);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
                File.Delete(temporary);
        }
    }
}
