namespace MiniWallpaper.Usage;

internal sealed partial class UsageService
{
    private readonly Dictionary<string, UsageApp> originals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AppLink> links = new(StringComparer.Ordinal);
    private readonly AppRecognition recognition = new();
    private readonly Dictionary<string, string> observed = new(StringComparer.Ordinal);
    private readonly Queue<(string Key, string Image, uint Pid)> inspections = new();
    private bool inspecting;

    internal string ResolveKey(UsageApp app)
    {
        if (reportKeys.TryGetValue(app.Key, out var key)) return key;
        var normalized = UsageAppIdentity.Normalize(app).Key;
        return reportKeys.GetValueOrDefault(normalized, normalized);
    }

    private void RebuildFamilies()
    {
        apps.Clear();
        appAliases.Clear();
        reportKeys.Clear();
        foreach (var family in UsageAppIdentity.Group(originals.Values, links))
        {
            var key = family.App.Key;
            apps[key] = family.App;
            // Explicit identity entries override the legacy fallback for detached helpers.
            reportKeys[key] = key;
            if (family.Aliases.Length == 0) continue;
            appAliases[key] = family.Aliases;
            foreach (var alias in family.Aliases) reportKeys[alias.Key] = key;
        }
    }

    private void UpdateOriginals(UsageApp app, Func<UsageApp, UsageApp> update)
    {
        foreach (var member in StoredFamily(app))
            originals[member.Key] = update(originals.GetValueOrDefault(member.Key) ?? member);
    }

    private void QueueRecognition(string key, string path, uint pid)
    {
        if (string.Equals(observed.GetValueOrDefault(key), path, StringComparison.OrdinalIgnoreCase)) return;
        if (observed.Count >= 256) observed.Clear();
        observed[key] = path;
        inspections.Enqueue((key, path, pid));
        if (!inspecting) InspectQueuedApps();
    }

    private async void InspectQueuedApps()
    {
        inspecting = true;
        try
        {
            while (!shuttingDown && inspections.TryDequeue(out var item))
            {
                var matches = await Task.Run(() => recognition.Observe(item.Key, item.Image, item.Pid));
                foreach (var group in matches.GroupBy(match => match.Source))
                {
                    if (Busy && activeChange is not null) await activeChange;
                    if (shuttingDown || !IsRecording || links.ContainsKey(group.Key)) continue;
                    var candidates = group.Where(m => apps.ContainsKey(m.Target)).OrderByDescending(m => m.Kind).ToArray();
                    if (candidates.Length == 0 || (candidates.Length > 1 && candidates[0].Kind == candidates[1].Kind))
                        continue;
                    await SetLinkAsync(candidates[0]);
                }
            }
        }
        finally { inspecting = false; }
    }

    internal IEnumerable<(UsageApp Source, UsageApp Target)> Suggestions =>
        links.Values.Where(link => link.Kind == LinkKind.Suggestion &&
            apps.GetValueOrDefault(link.Source)?.Excluded == false && apps.GetValueOrDefault(link.Target)?.Excluded == false)
            .Select(link => (apps[link.Source], apps[link.Target]));

    internal IEnumerable<(UsageApp Main, UsageApp[] Members)> Families =>
        appAliases.Select(pair => (apps[pair.Key], pair.Value));

    internal string LinkLabel(string key) => links.GetValueOrDefault(key)?.Kind switch
    {
        LinkKind.Manual => "手动归并",
        LinkKind.Automatic => "自动识别",
        _ => "内置规则",
    };

    internal bool HasLink(AppLink link) => links.GetValueOrDefault(link.Source) == link;

    internal Task SetLinkAsync(AppLink link)
    {
        var sourceApp = originals.GetValueOrDefault(link.Source) ?? apps.GetValueOrDefault(link.Source);
        if (sourceApp is null || !apps.TryGetValue(ResolveKey(sourceApp), out var current) || current.Excluded)
            return Task.CompletedTask;
        var target = sourceApp;
        if (link.Kind != LinkKind.Separate)
        {
            if (current.Key != link.Source || link.Source == link.Target ||
                !apps.TryGetValue(link.Target, out target) || target.Excluded)
                return Task.CompletedTask;
        }
        else if (link.Target != link.Source) return Task.CompletedTask;
        return ChangeAsync(async () =>
        {
            await store.SaveLinkAsync(link, sourceApp, target);
            originals.TryAdd(sourceApp.Key, sourceApp);
            originals.TryAdd(target.Key, target);
            links[link.Source] = link;
            RebuildFamilies();
        });
    }
}
