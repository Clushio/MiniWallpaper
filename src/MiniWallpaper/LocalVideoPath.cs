using System.IO;

namespace MiniWallpaper;

internal static class LocalVideoPath
{
    internal static string Validate(string path)
    {
        if (!Path.IsPathFullyQualified(path) || path.Length < 3 || path[1] != ':')
            throw new InvalidDataException("请选择本地磁盘上的 MP4 文件。");

        var fullPath = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(fullPath), ".mp4", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择扩展名为 .mp4 的视频文件。");

        var root = Path.GetPathRoot(fullPath)!;
        var drive = new DriveInfo(root);
        if (drive.DriveType is not (DriveType.Fixed or DriveType.Removable))
            throw new InvalidDataException("请选择本地磁盘或可移动磁盘上的视频。");

        // Inspect each path component before descending through it.
        var current = root;
        foreach (var component in fullPath[root.Length..].Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, component);
            var attributes = File.GetAttributes(current);
            if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                throw new InvalidDataException("请先将视频复制到普通的本地文件夹，再重新选择。");
        }

        if (!File.Exists(fullPath))
            throw new InvalidDataException("没有找到可读取的 MP4 文件。");

        return fullPath;
    }
}
