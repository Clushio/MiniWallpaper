namespace MiniWallpaper.Usage;

internal static class UsageAppIdentity
{
    private const string WeChat = "exe:wechat";
    private const string MobaXterm = "exe:mobaxterm";
    private const string SevenZip = "exe:7zfm";

    internal sealed record AppFamily(UsageApp App, UsageApp[] Aliases);

    internal static string KeyFor(string key)
    {
        return key switch
        {
            "exe:weixin" or "exe:wechatappex" or "exe:weixinappex" or "exe:weixinext" => WeChat,
            "exe:xwin_mobax" => MobaXterm,
            "exe:7zg" => SevenZip,
            _ when HasVersion(key, "exe:mobaxterm_personal_") || HasVersion(key, "exe:mobaxterm_professional_") => MobaXterm,
            _ => key,
        };
    }

    private static bool HasVersion(string key, string prefix) =>
        key.StartsWith(prefix, StringComparison.Ordinal) && Version.TryParse(key.AsSpan(prefix.Length), out _);

    internal static UsageApp Normalize(UsageApp app)
    {
        var key = KeyFor(app.Key);
        if (key.StartsWith("package:tencent", StringComparison.Ordinal) && app.Name.ToLowerInvariant() is
            "wechat" or "weixin" or "wechatappex" or "weixinappex" or "weixinext" or "微信")
            key = WeChat;
        return app with { Key = key, Name = FriendlyName(key) ?? app.Name };
    }

    internal static string? FriendlyName(string key) => key switch
    {
        WeChat => "微信",
        MobaXterm => "MobaXterm",
        SevenZip => "7-Zip",
        "exe:chrome" => "Google Chrome",
        "exe:msedge" => "Microsoft Edge",
        "exe:explorer" => "文件资源管理器",
        "exe:firefox" => "Firefox",
        "exe:code" => "Visual Studio Code",
        "exe:devenv" => "Visual Studio",
        "exe:winword" => "Microsoft Word",
        "exe:excel" => "Microsoft Excel",
        "exe:powerpnt" => "Microsoft PowerPoint",
        "exe:steam" => "Steam",
        "exe:qq" => "QQ",
        "exe:wxwork" => "企业微信",
        "exe:notepad" => "记事本",
        "exe:taskmgr" => "任务管理器",
        "exe:systemsettings" => "Windows 设置",
        "exe:shellhost" => "Windows Shell",
        "exe:clash-verge" => "Clash Verge",
        "exe:wps" => "WPS Office",
        "exe:wpspdf" => "WPS PDF",
        _ when key.StartsWith("package:microsoft.windows.photos_", StringComparison.Ordinal) => "Microsoft 照片",
        _ when key.StartsWith("package:windows.immersivecontrolpanel_", StringComparison.Ordinal) => "Windows 设置",
        _ when key.StartsWith("package:microsoft.windowsnotepad_", StringComparison.Ordinal) => "记事本",
        _ => null,
    };

    internal static IEnumerable<AppFamily> Group(IEnumerable<UsageApp> apps,
        IReadOnlyDictionary<string, AppLink>? links = null)
    {
        var raw = apps.ToDictionary(app => app.Key, StringComparer.Ordinal);
        string Root(UsageApp app)
        {
            var key = app.Key;
            // Follow explicit decisions before built-ins. A detached child stays detached.
            for (int i = 0; i <= raw.Count; i++)
            {
                var next = links != null && links.TryGetValue(key, out var link) && link.Kind != LinkKind.Suggestion
                    ? link.Target : Normalize(raw[key]).Key;
                if (key == next) return key;
                if (!raw.ContainsKey(next)) return next == Normalize(raw[key]).Key ? next : key;
                key = next;
            }
            return app.Key; // A malformed cycle must never hide records.
        }
        foreach (var group in raw.Values.GroupBy(Root, StringComparer.Ordinal))
        {
            var ordered = group.OrderBy(app => PreferenceRank(app.Key, group.Key)).ThenBy(app => app.Key, StringComparer.Ordinal).ToArray();
            var first = ordered[0];
            var defaults = ordered.Where(a => a.Key == group.Key || Normalize(a).Key == group.Key).ToArray();
            var app = first with
            {
                Key = group.Key,
                Name = FriendlyName(group.Key) ?? first.Name,
                CategoryId = defaults.FirstOrDefault(item => item.CategoryId is not null)?.CategoryId,
                IdleMinutes = defaults.FirstOrDefault(item => item.IdleMinutes is not null)?.IdleMinutes,
                Excluded = ordered.Any(item => item.Excluded),
            };
            yield return new AppFamily(app, ordered.Where(item => item.Key != app.Key).ToArray());
        }
    }

    private static int PreferenceRank(string original, string canonical) => original == canonical ? 0
        : original == "exe:weixin" || original.StartsWith("exe:mobaxterm_", StringComparison.Ordinal) ? 1 : 2;

    internal static IReadOnlyList<string> MainExecutables(string key) => key switch
    {
        WeChat => ["weixin.exe", "wechat.exe"],
        MobaXterm => ["mobaxterm.exe"],
        SevenZip => ["7zfm.exe"],
        _ => [],
    };
}
