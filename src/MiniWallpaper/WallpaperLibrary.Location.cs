using System.IO;

namespace MiniWallpaper;

internal sealed partial class WallpaperLibrary
{
    internal static bool IsSamePath(string first, string second) =>
        string.Equals(Path.TrimEndingDirectorySeparator(first), Path.TrimEndingDirectorySeparator(second),
            StringComparison.OrdinalIgnoreCase);

    internal static string ValidateLocation(string path, bool allowUnavailable = false)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || path[1] != ':')
            throw new InvalidDataException("请选择普通的本地磁盘目录。");

        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var driveRoot = Path.GetPathRoot(full)!;
        var drive = new DriveInfo(driveRoot);
        if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable)
            && !(allowUnavailable && drive.DriveType == DriveType.NoRootDirectory))
            throw new InvalidDataException("壁纸库需要保存在本地磁盘或可移动磁盘上。");

        var current = driveRoot;
        foreach (var part in full[driveRoot.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            try
            {
                var attrs = File.GetAttributes(current);
                if ((attrs & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0
                    || (attrs & FileAttributes.Directory) == 0)
                    throw new InvalidDataException("请选择普通的本地目录，避开链接、在线占位文件或普通文件。");
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                break;
            }
        }
        return full;
    }

    internal static bool HasData(string path)
    {
        try
        {
            ValidateLocation(path, allowUnavailable: true);
            var media = ValidateLocation(Path.Combine(path, "wallpapers"), allowUnavailable: true);
            return File.Exists(Path.Combine(path, "folders.json"))
                || (Directory.Exists(media)
                    && Directory.EnumerateDirectories(media)
                        .Any(entry => Guid.TryParseExact(Path.GetFileName(entry), "N", out _)));
        }
        catch (Exception ex) when (IsStorageError(ex))
        {
            return false;
        }
    }

    internal static WallpaperLibrary Resolve(string? preferred)
    {
        if (!string.IsNullOrWhiteSpace(preferred))
            return new(ValidateLocation(string.Equals(preferred, "Library", StringComparison.OrdinalIgnoreCase)
                ? DefaultPath : preferred, allowUnavailable: true));

        // Older development builds kept the library in LocalAppData.
        if (HasData(LegacyPath) && !HasData(DefaultPath))
            return new(ValidateLocation(LegacyPath));
        return new(ValidateLocation(DefaultPath));
    }

    internal Guid? FindVideoId(string? path)
    {
        if (path is null)
            return null;
        var folder = Path.GetDirectoryName(path);
        return folder is not null && Guid.TryParseExact(Path.GetFileName(folder), "N", out var id)
            && IsSamePath(VideoPath(id), path) ? id : null;
    }

    internal async Task CopyToAsync(WallpaperLibrary destination, CancellationToken cancel)
    {
        var sourcePath = ValidateLocation(Root, allowUnavailable: true);
        var targetPath = ValidateLocation(destination.Root);
        var relative = Path.GetRelativePath(sourcePath, targetPath);
        if (relative == "." || (!Path.IsPathRooted(relative) && relative != ".."
            && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
            throw new InvalidDataException("请在当前壁纸库之外选择一个文件夹。");
        if (Directory.Exists(targetPath) && Directory.EnumerateFileSystemEntries(targetPath).Any())
            throw new InvalidDataException("请选择空文件夹，或者切换到另一个已有的壁纸库。");

        var parent = Path.GetDirectoryName(targetPath)
            ?? throw new InvalidDataException("请在磁盘下选择一个文件夹。");
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, $".miniwallpaper-copy-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            await CopyLibraryFileAsync(FolderIndex, Path.Combine(staging, "folders.json"), cancel).ConfigureAwait(false);
            if (Directory.Exists(MediaRoot))
            {
                ValidateLocation(MediaRoot);
                foreach (var directory in Directory.EnumerateDirectories(MediaRoot))
                {
                    var entry = Path.GetFileName(directory);
                    if (!Guid.TryParseExact(entry, "N", out _))
                        continue;
                    ValidateLocation(directory);
                    var stagedEntry = Path.Combine(staging, "wallpapers", entry);
                    Directory.CreateDirectory(stagedEntry);
                    foreach (var name in new[] { VideoFile, ThumbnailFile, EntryFile })
                    {
                        await CopyLibraryFileAsync(Path.Combine(directory, name),
                            Path.Combine(stagedEntry, name), cancel).ConfigureAwait(false);
                    }
                }
            }

            cancel.ThrowIfCancellationRequested();
            if (Directory.Exists(targetPath))
                Directory.Delete(targetPath); // Only an empty destination may be replaced.
            Directory.Move(staging, targetPath);
        }
        finally
        {
            // The temporary sibling contains only directories and regular files created above.
            if (Directory.Exists(staging) && IsSamePath(Path.GetDirectoryName(Path.GetFullPath(staging))!, parent)
                && Path.GetFileName(staging).StartsWith(".miniwallpaper-copy-", StringComparison.Ordinal))
                Directory.Delete(staging, recursive: true);
        }
    }

    private static async Task CopyLibraryFileAsync(string source, string target, CancellationToken cancel)
    {
        if (!File.Exists(source))
            return;
        if ((File.GetAttributes(source) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
            throw new InvalidDataException("库中存在无法迁移的链接或在线占位文件。");

        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
        await input.CopyToAsync(output, cancel).ConfigureAwait(false);
        await output.FlushAsync(cancel).ConfigureAwait(false);
    }
}
