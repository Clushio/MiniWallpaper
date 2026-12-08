using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

internal static class UsageCategorySuggestions
{
    internal static UsageCategory? Find(UsageApp app, IReadOnlyDictionary<string, UsageCategory> categories)
    {
        if (app.CategoryId is not null)
            return null;

        var key = app.Key.ToLowerInvariant();
        var id = key switch
        {
            "exe:winword" or "exe:excel" or "exe:powerpnt" or "exe:onenote" or "exe:explorer"
                or "exe:code" or "exe:devenv" or "exe:cursor" or "exe:notepad"
                or "package:microsoft.windowsnotepad_8wekyb3d8bbwe!app" => "work",
            "exe:zotero" or "exe:anki" => "study",
            "exe:qq" or "exe:wechat" or "exe:weixin" or "exe:discord" or "exe:slack" or "exe:teams"
                or "exe:ms-teams" => "communication",
            "exe:steam" or "exe:epicgameslauncher" or "exe:spotify" => "leisure",
            _ => null,
        };
        return id is not null ? categories.GetValueOrDefault(id) : null;
    }
}
