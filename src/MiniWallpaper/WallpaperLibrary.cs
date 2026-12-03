using System.Buffers;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.VisualBasic.FileIO;

namespace MiniWallpaper;

internal sealed partial class WallpaperLibrary(string root)
{
    private const int ThumbnailEdge = 384;
    private const string VideoFile = "video.mp4";
    private const string ThumbnailFile = "preview.jpg";
    private const string EntryFile = "wallpaper.json";
    private string MediaRoot => Path.Combine(root, "wallpapers");
    private string FolderIndex => Path.Combine(root, "folders.json");

    internal string Root => root;
    internal static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Library");
    internal static string LegacyPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MiniWallpaper", "Library");

    private string EntryDirectory(Guid id) => Path.Combine(MediaRoot, id.ToString("N"));
    internal string VideoPath(Guid id) => Path.Combine(EntryDirectory(id), VideoFile);
    internal string ThumbnailPath(Guid id) => Path.Combine(EntryDirectory(id), ThumbnailFile);

    internal bool HasEntry(Guid id) => File.Exists(VideoPath(id))
        && File.Exists(Path.Combine(EntryDirectory(id), EntryFile));

    internal static async Task<bool> MatchesOriginalAsync(string path, WallpaperItem item, CancellationToken cancel)
    {
        try
        {
            await using var source = new FileStream(LocalVideoPath.Validate(path), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, 65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (source.Length != item.ByteLength)
                return false;
            var hash = await SHA256.HashDataAsync(source, cancel).ConfigureAwait(false);
            return string.Equals(Convert.ToHexString(hash), item.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (IsStorageError(ex) || ex is ArgumentException)
        {
            return false;
        }
    }

    internal LibraryContents Load()
    {
        if (!Directory.Exists(root))
            return new([], [], 0);

        try
        {
            EnsureOrdinaryDirectory(root);
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return new([], [], 1);
        }

        List<WallpaperItem> items = [];
        List<LibraryFolder> folders = [];
        int unreadable = 0;
        try
        {
            folders = LocalJson.Read<List<LibraryFolder>>(FolderIndex) ?? [];
            if (!IsFolderTreeValid(folders))
            {
                folders.Clear();
                unreadable++;
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            unreadable++;
        }

        if (!Directory.Exists(MediaRoot))
            return new(items, folders, unreadable);

        try
        {
            EnsureOrdinaryDirectory(MediaRoot);
            foreach (var directory in Directory.EnumerateDirectories(MediaRoot))
            {
                var name = Path.GetFileName(directory);
                try
                {
                    EnsureOrdinaryDirectory(directory);
                    if (name.StartsWith(".import-", StringComparison.Ordinal)
                        && Guid.TryParseExact(name[8..], "N", out _))
                    {
                        CleanImport(directory);
                        continue;
                    }
                    if (!Guid.TryParseExact(name, "N", out var id))
                        continue;

                    var item = LocalJson.Read<WallpaperItem>(Path.Combine(directory, EntryFile));
                    if (item is null || item.Id != id || string.IsNullOrWhiteSpace(item.Title)
                        || string.IsNullOrEmpty(item.Sha256) || item.OriginalName is null)
                    {
                        unreadable++;
                        continue;
                    }
                    items.Add(item with { Volume = Math.Clamp(item.Volume, 0, 100) });
                }
                catch (Exception ex) when (IsStorageError(ex))
                {
                    unreadable++;
                }
            }
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            unreadable++;
        }
        return new(items, folders, unreadable);
    }

    internal async Task<(WallpaperItem Item, bool Existing)> ImportAsync(string source, Guid? folder,
        IReadOnlyList<WallpaperItem> existing, CancellationToken cancel)
    {
        source = LocalVideoPath.Validate(source);
        Directory.CreateDirectory(root);
        EnsureOrdinaryDirectory(root);
        Directory.CreateDirectory(MediaRoot);
        EnsureOrdinaryDirectory(MediaRoot);
        var id = Guid.NewGuid();
        var staging = Path.Combine(MediaRoot, $".import-{id:N}");
        Directory.CreateDirectory(staging);
        try
        {
            var video = Path.Combine(staging, VideoFile);
            var (hash, size) = await CopyVideoAsync(source, video, cancel).ConfigureAwait(false);
            var duplicate = existing.FirstOrDefault(item => item.Sha256 == hash && File.Exists(VideoPath(item.Id)));
            if (duplicate is not null)
                return (duplicate, true);

            cancel.ThrowIfCancellationRequested();
            var info = WriteThumbnail(video, Path.Combine(staging, ThumbnailFile));
            var item = new WallpaperItem
            {
                Id = id,
                Title = Path.GetFileNameWithoutExtension(source),
                OriginalName = Path.GetFileName(source),
                Sha256 = hash,
                ByteLength = size,
                Width = info.VideoWidth,
                Height = info.VideoHeight,
                DurationTicks = info.Duration,
                ImportedAt = DateTimeOffset.UtcNow,
                FolderId = folder,
            };
            LocalJson.Save(Path.Combine(staging, EntryFile), item);
            cancel.ThrowIfCancellationRequested();
            Directory.Move(staging, EntryDirectory(id));
            return (item, false);
        }
        finally
        {
            CleanImport(staging);
        }
    }

    internal void Save(WallpaperItem item)
    {
        var directory = EntryDirectory(item.Id);
        EnsureOrdinaryDirectory(directory);
        LocalJson.Save(Path.Combine(directory, EntryFile), item);
    }

    internal void SaveFolders(List<LibraryFolder> folders)
    {
        Directory.CreateDirectory(root);
        EnsureOrdinaryDirectory(root);
        LocalJson.Save(FolderIndex, folders);
    }

    internal void Remove(WallpaperItem item)
    {
        var directory = EntryDirectory(item.Id);
        EnsureOrdinaryDirectory(directory);
        FileSystem.DeleteDirectory(directory, UIOption.OnlyErrorDialogs,
            RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
    }

    private static bool IsFolderTreeValid(List<LibraryFolder> folders)
    {
        var byId = new Dictionary<Guid, LibraryFolder>();
        foreach (var folder in folders)
        {
            if (folder is null || folder.Id == Guid.Empty || string.IsNullOrWhiteSpace(folder.Name)
                || !byId.TryAdd(folder.Id, folder))
                return false;
        }

        foreach (var folder in folders)
        {
            var remainingDepth = byId.Count;
            var parent = folder.ParentId;
            while (parent is Guid id)
            {
                if (remainingDepth-- == 0 || !byId.TryGetValue(id, out var ancestor))
                    return false;
                parent = ancestor.ParentId;
            }
        }
        return true;
    }

    private static async Task<(string Hash, long Size)> CopyVideoAsync(string source, string destination,
        CancellationToken cancel)
    {
        const int bufferSize = 128 * 1024;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            long size = 0;
            int read;
            while ((read = await input.ReadAsync(buffer.AsMemory(0, bufferSize), cancel).ConfigureAwait(false)) != 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                hash.AppendData(buffer, 0, read);
                size += read;
            }
            return (Convert.ToHexString(hash.GetHashAndReset()), size);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static unsafe ThumbnailInfo WriteThumbnail(string video, string destination)
    {
        var bytes = new byte[ThumbnailEdge * ThumbnailEdge * 4];
        ThumbnailInfo info;
        fixed (byte* pixels = bytes)
        {
            var result = NativeMethods.ReadThumbnail(video, pixels, ThumbnailEdge, out info);
            if (result < 0)
                throw new InvalidDataException($"无法解码这个 MP4（0x{result:X8}）。");
        }

        var bitmap = BitmapSource.Create(info.Width, info.Height, 96, 96, PixelFormats.Bgr32, null,
            bytes, info.Width * 4);
        var encoder = new JpegBitmapEncoder { QualityLevel = 88 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        encoder.Save(output);
        return info;
    }

    private static void EnsureOrdinaryDirectory(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("壁纸库目录不能使用符号链接。");
    }

    private static void CleanImport(string path)
    {
        if (!Directory.Exists(path))
            return;

        // Remove only known staging files in the app-created directory.
        foreach (var file in new[] { VideoFile, ThumbnailFile, EntryFile })
            File.Delete(Path.Combine(path, file));
        if (!Directory.EnumerateFileSystemEntries(path).Any())
            Directory.Delete(path);
    }

    internal static bool IsStorageError(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException or System.Security.SecurityException;
}
