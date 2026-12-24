using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

namespace MiniWallpaper.Usage;

// Keep paths, process IDs and file metadata in memory only. A publisher alone
// doesn't identify a product, and a launch relationship alone proves nothing.
internal sealed record AppProfile(string Key, string Image, string? Product, string? Parent)
{
    private static readonly StringComparer IgnoreCase = StringComparer.OrdinalIgnoreCase;
    private static readonly string[] Roles = ["helper", "webviewhost", "renderer", "subprocess",
        "imageviewer", "photolaunch", "crashreporter", "pluginhost", "utilityprocess"];
    private static readonly HashSet<string> Independent = new(IgnoreCase)
    {
        "chrome", "msedge", "firefox", "msedgewebview2", "explorer", "rundll32", "dllhost",
        "cmd", "powershell", "pwsh", "conhost", "java", "python", "node", "winword", "excel",
        "powerpnt", "wps", "wpspdf", "et", "wpp", "applicationframehost"
    };

    private string Exe => Path.GetFileNameWithoutExtension(Image);
    private bool Helper => Roles.Any(role => Exe.EndsWith(role, StringComparison.OrdinalIgnoreCase));
    private string? Package => Key.StartsWith("package:", StringComparison.Ordinal) && Key.IndexOf('!') is > 8 and var end
        ? Key[8..end] : null;

    internal LinkKind? Match(AppProfile main, Func<string, string?> signer)
    {
        if (Key == main.Key || Independent.Contains(Exe) || main.Helper || IgnoreCase.Equals(Image, main.Image))
            return null;
        var folder = Path.GetDirectoryName(main.Image);
        if (string.IsNullOrEmpty(folder) || folder.Length <= 3 ||
            !Image.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
        bool child = IgnoreCase.Equals(Parent, main.Image);
        bool package = Package != null && IgnoreCase.Equals(Package, main.Package);
        bool product = !string.IsNullOrWhiteSpace(Product) && IgnoreCase.Equals(Product, main.Product);
        if (!(child || Helper) || !(package || product || (child && Helper))) return null;
        if (Helper && (package || (product && child && signer(Image) is string id && id == signer(main.Image))))
            return LinkKind.Automatic;
        return LinkKind.Suggestion;
    }

    internal static AppProfile? Read(string key, string path, uint pid)
    {
        try
        {
            if (Path.GetPathRoot(path) is not { Length: 3 } root || new DriveInfo(root).DriveType != DriveType.Fixed)
                return null;
            return new(key, path, FileVersionInfo.GetVersionInfo(path).ProductName?.Trim(), ParentImage(pid, path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or ArgumentException or System.Security.SecurityException)
        { return null; }
    }

    // Compare embedded signer identities as a grouping hint, never a trust check.
    internal static string? Signer(string path)
    {
        try
        {
            // PE files with embedded signatures are not standalone certificate files.
#pragma warning disable SYSLIB0057
            using var certificate = X509Certificate.CreateFromSignedFile(path);
#pragma warning restore SYSLIB0057
            return certificate.GetCertHashString(HashAlgorithmName.SHA256);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        { return null; }
    }

    private static string? ParentImage(uint pid, string image)
    {
        const int limitedQuery = 0x1000;
        using var process = OpenProcess(limitedQuery, false, pid);
        if (process.IsInvalid || !IgnoreCase.Equals(PathFor(process), image) ||
            NtQueryInformationProcess(process, 0, out var info, Marshal.SizeOf<BasicInformation>(), out _) != 0 ||
            info.ParentId <= 0) return null;
        using var parent = OpenProcess(limitedQuery, false, (uint)info.ParentId);
        if (parent.IsInvalid || !GetProcessTimes(parent, out var started, out _, out _, out _) ||
            !GetProcessTimes(process, out var childStarted, out _, out _, out _) || started > childStarted) return null;
        return PathFor(parent);

        static string? PathFor(SafeProcessHandle handle)
        {
            int size = 1024;
            var buffer = new System.Text.StringBuilder(size);
            return QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString() : null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation { internal nint Status, Peb, Affinity, Priority, Id, ParentId; }
    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(SafeProcessHandle process, int type, out BasicInformation info, int size, out int returned);
    [DllImport("kernel32.dll")]
    private static extern SafeProcessHandle OpenProcess(int access, bool inherit, uint id);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, int flags, System.Text.StringBuilder path, ref int size);
    [DllImport("kernel32.dll")]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out long creation, out long exit, out long kernel, out long user);
}

internal sealed class AppRecognition
{
    private readonly Dictionary<string, AppProfile> profiles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> signers = new(StringComparer.OrdinalIgnoreCase);

    // Called on a single background worker, only once per observed image.
    internal List<AppLink> Observe(string key, string image, uint pid)
    {
        List<AppLink> results = [];
        var added = AppProfile.Read(key, image, pid);
        if (added is null) return results;
        if (profiles.Count >= 256) { profiles.Clear(); signers.Clear(); }
        profiles[key] = added;
        foreach (var other in profiles.Values)
        {
            if (added.Match(other, Signer) is LinkKind kind) results.Add(new(key, other.Key, kind));
            if (other.Match(added, Signer) is LinkKind reverse) results.Add(new(other.Key, key, reverse));
        }
        return results;

        string? Signer(string path)
        {
            if (!signers.TryGetValue(path, out var id))
                signers[path] = id = AppProfile.Signer(path);
            return id;
        }
    }
}
