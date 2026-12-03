using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MiniWallpaper;

internal sealed record LibraryFolder(Guid Id, Guid? ParentId, string Name);

internal sealed record WallpaperItem
{
    public Guid Id { get; init; }
    public required string Title { get; init; }
    public required string OriginalName { get; init; }
    public required string Sha256 { get; init; }
    public long ByteLength { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public long DurationTicks { get; init; }
    public DateTimeOffset ImportedAt { get; init; }
    public Guid? FolderId { get; init; }
    public bool IsFavorite { get; init; }
    public int Volume { get; init; }
    public ScaleMode Scale { get; init; }
}

internal sealed record LibraryContents(List<WallpaperItem> Wallpapers, List<LibraryFolder> Folders, int UnreadableCount);

internal static class LocalJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter<ScaleMode>(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    internal static T? Read<T>(string path)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
            throw new InvalidDataException("配置必须保存在本地文件中。");
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(stream, Options);
    }

    internal static void Save<T>(string path, T data)
    {
        var directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, $".write-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, Options);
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
