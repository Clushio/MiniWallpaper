using System.IO;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Usage;
using MiniWallpaper.Presentation;

namespace MiniWallpaper.UsageProbe;

internal static class StorageChecks
{
    internal static async Task RunAsync()
    {
        var file = Path.Combine(Path.GetTempPath(), "MiniWallpaper-usage-tests-" + Guid.NewGuid().ToString("N"), "usage.db");
        var store = new UsageStore(file);
        var initial = await store.LoadAsync();
        Program.Check(initial.Preferences.Recording == RecordingPreference.Off && !File.Exists(file), "first run requires consent and does not create a database");

        var knownCategories = initial.Categories.ToDictionary(category => category.Id);
        Program.Check(UsageCategorySuggestions.Find(new("exe:winword", "Word"), knownCategories)?.Id == "work"
            && UsageCategorySuggestions.Find(new("exe:qq", "QQ"), knownCategories)?.Id == "communication"
            && UsageCategorySuggestions.Find(new("exe:chrome", "Chrome"), knownCategories) is null,
            "offline suggestions identify known apps without guessing browser activity");
        Program.Check(UsageCategorySuggestions.Find(new("exe:winword", "Word", "study"), knownCategories) is null,
            "suggestions never replace an assigned category");
        knownCategories.Remove("work");
        Program.Check(UsageCategorySuggestions.Find(new("exe:winword", "Word"), knownCategories) is null,
            "suggestions respect a removed category");

        await store.SavePreferencesAsync(new(RecordingPreference.Enabled, 3));
        var app = new UsageApp("exe:reader", "Reader");
        var other = new UsageApp("exe:editor", "Editor");
        var zone = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var afterMidnight = new DateTimeOffset(2026, 1, 21, 16, 2, 0, TimeSpan.Zero);
        var span = new UsageSpan(app.Key, afterMidnight.AddMinutes(-3), afterMidnight.AddMinutes(1)) { Id = Guid.NewGuid() };
        var extended = span with { EndUtc = span.EndUtc.AddMinutes(1) };
        await store.SaveUsageAsync([span], [app, other]);
        await store.SaveUsageAsync([extended], [app]);
        await store.SaveUsageAsync([span], [app]);

        var range = UsageRange.Current(7, afterMidnight, zone);
        var stored = await store.ReadSpansAsync(range);
        Program.Check(stored.Count == 1 && stored[0] == extended, "checkpoint retries are idempotent and cannot shorten the saved span");
        var group = new UsageCategory("extra", "阅读", 0);
        await store.SaveCategoryAsync(group);
        await store.AssignCategoryAsync([app, other], group.Id);
        await store.SaveAppIdleAsync(app, 30);
        await store.SavePreferencesAsync(new(RecordingPreference.Paused, 5));

        var reloaded = await new UsageStore(file).LoadAsync();
        Program.Check(reloaded.Preferences == new UsagePreferences(RecordingPreference.Paused, 5)
            && reloaded.Apps.Count == 2 && reloaded.Apps.All(item => item.CategoryId == group.Id)
            && reloaded.Apps.Single(item => item.Key == app.Key).IdleMinutes == 30, "manual pause, batch classification and per-app idle persist on restart");

        var report = UsageReport.Build(range, stored, [span], reloaded.Apps.ToDictionary(item => item.Key), reloaded.Categories);
        Program.Check(report.Total == TimeSpan.FromMinutes(5) && report.Rankings.Single().Category?.Name == "阅读"
            && report.Days.Select(day => day.Duration.TotalMinutes).SequenceEqual(new[] { 1d, 4d }),
            "report recomputes current categories, merges live rows and splits the local day correctly");
        Program.Check(report.Hours.Count == 7 && report.Hours.All(day => day.Hours.Count == 24)
            && report.Hours[^2].Hours[23].Single().Duration == TimeSpan.FromMinutes(1)
            && report.Hours[^1].Hours[0].Single().Duration == TimeSpan.FromMinutes(4)
            && report.Hours.SelectMany(day => day.Hours).SelectMany(hour => hour).Sum(group => group.Duration.Ticks) == report.Total.Ticks,
            "the heatmap uses the original day and hour slices with no change to reported totals");
        var exportDay = new DateOnly(2026, 1, 22);
        Program.Check(new[] { 1, 7, 30 }.Select((days, index) =>
            ExportRange.Resolve(index, exportDay, null, null)!.Usage(zone).Days == days).All(b => b)
            && ExportRange.Resolve(3, exportDay, null, null) is null
            && ExportRange.Resolve(4, exportDay, new(2025, 12, 31), new(2026, 1, 1))!.Usage(zone).Days == 2,
            "the three export presets, all history and inclusive custom dates use local days");
        var csv = Path.ChangeExtension(file, "csv");
        var dailyRows = DataExport.AllUsage(stored, [span], reloaded.Apps.ToDictionary(item => item.Key), reloaded.Categories,
            new Dictionary<string,string>(), zone);
        DataExport.UsageCsv(csv, dailyRows.Select(row => row with { App = app with { Name = "=测,试\"软件" } }));
        Program.Check(dailyRows.SequenceEqual(report.Days) && File.ReadAllBytes(csv).Take(3).SequenceEqual(new byte[] { 239,187,191 })
            && File.ReadAllText(csv).Contains("\"'=测,试\"\"软件\""), "all-history CSV preserves midnight splits, BOM, quotes and literal spreadsheet values");
        var month = UsageRange.Current(UsageRange.MonthDays, afterMidnight, zone);
        var monthly = UsageReport.Build(month, await store.ReadSpansAsync(month), [span],
            reloaded.Apps.ToDictionary(item => item.Key), reloaded.Categories);
        var calendar = monthly.Calendar();
        var dates = calendar.OfType<UsageCalendarDay>().ToArray();
        var leading = ((int)month.FirstDay.DayOfWeek + 6) % 7;
        Program.Check(calendar.Count % 7 == 0 && calendar.Take(leading).All(day => day is null)
            && dates.Length == 30 && dates[0].Date == month.FirstDay && dates[^1].Date == month.FirstDay.AddDays(29)
            && dates[^2].Duration == TimeSpan.FromMinutes(1) && dates[^1].Duration == TimeSpan.FromMinutes(4)
            && dates.Sum(day => day.Duration.Ticks) == monthly.Total.Ticks && monthly.Hours.Count == 0,
            "the 30-day calendar aligns Monday-first and preserves daily totals");

        var today = UsageRange.Current(1, afterMidnight, zone);
        var daily = UsageReport.Build(today, await store.ReadSpansAsync(today), [], reloaded.Apps.ToDictionary(item => item.Key), reloaded.Categories);
        Program.Check(daily.Total == TimeSpan.FromMinutes(4) && daily.Columns[0].Ticks == daily.Total.Ticks,
            "today clips previous-day activity before ranking and charting");

        var controls = new UsagePreferences(RecordingPreference.Enabled, 5, true, new(1320, 360));
        await store.SavePreferencesAsync(controls);
        await store.SaveAppExclusionAsync(app, true);
        var excluded = await new UsageStore(file).LoadAsync();
        var hidden = UsageReport.Build(range, stored, [extended], excluded.Apps.ToDictionary(item => item.Key), excluded.Categories);
        Program.Check(excluded.Preferences == controls && excluded.Apps.Single(item => item.Key == app.Key).Excluded
            && hidden.Total == TimeSpan.Zero && hidden.Rankings.Count == 0 && hidden.Days.Count == 0
            && hidden.Hours.SelectMany(day => day.Hours).All(groups => groups.Count == 0)
            && (await store.ReadSpansAsync(range)).Single().Id == extended.Id,
            "an excluded app is removed from every report and export without deleting stored time");
        await store.SaveAppExclusionAsync(app, false);
        await store.SaveCategoryAsync(group with { ColorIndex = 7 });
        var restored = await store.LoadAsync();
        var visible = UsageReport.Build(range, await store.ReadSpansAsync(range), [], restored.Apps.ToDictionary(item => item.Key), restored.Categories);
        Program.Check(visible.Total == report.Total && visible.Categories.Single().Category?.ColorIndex == 7,
            "restoring an app reveals its original history and reports use the saved palette color");

        var selectedHour = today with { Through = today.StartUtc.AddMinutes(2) };
        var clipped = UsageReport.Build(selectedHour, stored, [], restored.Apps.ToDictionary(item => item.Key), restored.Categories);
        Program.Check(clipped.Total == TimeSpan.FromMinutes(2) && clipped.Total.Ticks == clipped.Columns.Sum(column => column.Ticks)
            && clipped.Days.Sum(row => row.Duration.Ticks) == clipped.Total.Ticks,
            "a partial period applies its cutoff consistently to totals, ranks and charts");

        await store.DeleteCategoryAsync(group.Id);
        Program.Check((await store.LoadAsync()).Apps.All(item => item.CategoryId is null), "category deletion returns apps to uncategorized");
        await store.ClearAsync();
        Program.Check((await store.ReadSpansAsync(range)).Count == 0 && (await store.LoadAsync()).Apps.Count == 2,
            "clearing history preserves app settings");

        await VerifyUpgradeAsync(Path.Combine(Path.GetDirectoryName(file)!, "usage-v1.db"));
        await VerifyAppFamiliesAsync(Path.Combine(Path.GetDirectoryName(file)!, "usage-families.db"));
        await TodoChecks.RunAsync(Path.Combine(Path.GetDirectoryName(file)!, "todo.db"));
        await OverdueChecks.RunAsync(Path.Combine(Path.GetDirectoryName(file)!, "overdue.db"));
        await ReminderChecks.RunAsync(Path.Combine(Path.GetDirectoryName(file)!, "reminders.db"));
        await ManagementChecks.RunAsync(Path.GetDirectoryName(file)!);
        await BackupChecks.RunAsync(Path.GetDirectoryName(file)!);
        await PlanningChecks.RunAsync(Path.Combine(Path.GetDirectoryName(file)!, "planning.db"));
    }

    private static async Task VerifyAppFamiliesAsync(string file)
    {
        var store = new UsageStore(file);
        var weixin = new UsageApp("exe:weixin", "Weixin");
        var helper = new UsageApp("exe:wechatappex", "WeChatAppEx");
        var packaged = new UsageApp("package:tencent.wechat_demo!app", "WeChat");
        var work = new UsageApp("exe:wxwork", "WXWork");
        var date = new DateOnly(2026, 12, 10);
        var range = new UsageRange(date, 1, TimeZoneInfo.Utc);
        var start = range.StartUtc.AddHours(10);
        var spans = new[] { weixin, helper, packaged, work }.Select((app, index) => new UsageSpan(
            app.Key, start.AddMinutes(index * 5), start.AddMinutes((index + 1) * 5)) { Id = Guid.NewGuid() }).ToArray();
        await store.SaveUsageAsync(spans, [weixin, helper, packaged, work]);
        await store.AssignCategoryAsync([weixin], "communication");
        await store.SaveAppIdleAsync(helper, 30);
        await store.SaveAppExclusionAsync(helper, true);

        var catalog = await store.LoadAsync();
        var families = UsageAppIdentity.Group(catalog.Apps).ToArray();
        var family = families.Single(item => item.App.Key == "exe:wechat");
        UsageReport Report(IEnumerable<UsageAppIdentity.AppFamily> items)
        {
            var aliases = items.SelectMany(item => item.Aliases.Select(alias => (alias.Key, Canonical: item.App.Key)))
                .ToDictionary(item => item.Key, item => item.Canonical);
            return UsageReport.Build(range, spans, [], items.ToDictionary(item => item.App.Key, item => item.App), catalog.Categories, aliases);
        }

        var blocked = Report(families);
        Program.Check(family.App.Name == "微信" && family.App.CategoryId == "communication" && family.App.IdleMinutes == 30
            && family.App.Excluded && blocked.Rankings.Single().App.Name == "企业微信",
            "WeChat merges main, helper and old packaged identities and honors the most restrictive privacy setting");

        var savedFamily = new[] { family.App }.Concat(family.Aliases).ToArray();
        await store.SaveAppExclusionAsync(savedFamily, false);
        await store.SaveAppIdleAsync(savedFamily, null);
        var refreshed = await store.LoadAsync();
        var visible = Report(UsageAppIdentity.Group(refreshed.Apps).ToArray());
        Program.Check(visible.Total == TimeSpan.FromMinutes(20)
            && visible.Rankings.First().App.Name == "微信" && visible.Rankings.First().Duration == TimeSpan.FromMinutes(15)
            && visible.Rankings.First().App.IdleMinutes is null && visible.Days.Count == 2,
            "restoring the family reveals original legacy spans in both rankings and export rows");
        Program.Check((await store.ReadSpansAsync(range)).SequenceEqual(spans)
            && await store.ReadLastActiveAsync(savedFamily.Select(app => app.Key).ToArray()) == spans[2].EndUtc,
            "grouping preserves IDs, raw process keys, times and the most recent helper activity");

        Program.Check(UsageAppIdentity.Normalize(new("exe:mobaxterm_personal_25.3", "MobaXterm_Personal_25.3")).Key == "exe:mobaxterm"
            && UsageAppIdentity.KeyFor("exe:xwin_mobax") == "exe:mobaxterm"
            && UsageAppIdentity.KeyFor("exe:mobaxterm_personal_notes") == "exe:mobaxterm_personal_notes"
            && UsageAppIdentity.Normalize(new("exe:taskmgr", "Taskmgr")).Name == "任务管理器"
            && UsageAppIdentity.KeyFor("exe:7zg") == "exe:7zfm"
            && UsageAppIdentity.KeyFor("exe:wpspdf") != UsageAppIdentity.KeyFor("exe:wps"),
            "known families and friendly names leave similarly named independent apps separate");

        var main = new AppProfile("exe:draw", @"C:\Apps\Draw\Draw.exe", "Draw", null);
        var child = new AppProfile("exe:drawhelper", @"C:\Apps\Draw\bin\DrawHelper.exe", "Draw", main.Image);
        Program.Check(child.Match(main, _ => "same") == LinkKind.Automatic
            && child.Match(main, _ => null) == LinkKind.Suggestion
            && child.Match(main, image => image) == LinkKind.Suggestion
            && (child with { Parent = null }).Match(main, _ => "same") == LinkKind.Suggestion,
            "only strong product, path, helper, parent and signer evidence enables automatic grouping");
        Program.Check((child with { Key = "package:draw_123!viewer" }).Match(
            main with { Key = "package:draw_123!draw" }, _ => null) == LinkKind.Automatic,
            "dedicated helpers in the same installed package can match without a signer");
        Program.Check((child with { Image = @"C:\Apps\Draw2\DrawHelper.exe" }).Match(main, _ => "same") == null
            && (child with { Image = @"C:\Apps\Draw\chrome.exe" }).Match(main, _ => "same") == null
            && (child with { Image = @"C:\Apps\Draw\Player.exe", Product = "Player" }).Match(main, _ => "same") == null,
            "prefix collisions, browsers and independent products are never merged by launch or publisher alone");
        if (OperatingSystem.IsWindows() && Environment.ProcessPath is string image)
            Program.Check(AppProfile.Read("exe:test", image, (uint)Environment.ProcessId)?.Image == image,
                "foreground metadata lookup tolerates inaccessible parents");
        var link = new AppLink(helper.Key, helper.Key, LinkKind.Separate);
        await store.SaveLinkAsync(link, helper, helper);
        var restored = await store.LoadAsync();
        var independent = UsageAppIdentity.Group(restored.Apps, restored.Links.ToDictionary(l => l.Source)).ToArray();
        UsageReport WithLinks(UsageAppIdentity.AppFamily[] groups)
        {
            var map = groups.SelectMany(g => g.Aliases.Prepend(g.App).Select(a => (a.Key, Root:g.App.Key)))
                .ToDictionary(a => a.Key, a => a.Root);
            return UsageReport.Build(range, spans, [], groups.ToDictionary(g => g.App.Key, g => g.App), catalog.Categories, map);
        }
        Program.Check(restored.Links.Single() == link && WithLinks(independent).Rankings.Single(r => r.App.Key == helper.Key)
            .Duration == TimeSpan.FromMinutes(5), "explicit separation persists and overrides a built-in alias");
        var manual = new AppLink(helper.Key, work.Key, LinkKind.Manual);
        await store.SaveLinkAsync(manual, helper, work);
        var saved = await store.LoadAsync();
        var merged = WithLinks(UsageAppIdentity.Group(saved.Apps, saved.Links.ToDictionary(l => l.Source)).ToArray());
        Program.Check(merged.Total == visible.Total && merged.Days.Count == 2 &&
            merged.Rankings.Single(r => r.App.Key == work.Key).Duration == TimeSpan.FromMinutes(10)
            && (await store.ReadSpansAsync(range)).SequenceEqual(spans),
            "manual regrouping changes historical ranking and export without rewriting time spans");
        var suggestion = new AppLink(work.Key, weixin.Key, LinkKind.Suggestion);
        Program.Check(UsageAppIdentity.Group(saved.Apps, new Dictionary<string, AppLink> { [work.Key] = suggestion })
            .Any(f => f.App.Key == work.Key), "unconfirmed suggestions do not change reports");
    }

    private static async Task VerifyUpgradeAsync(string file)
    {
        using (var connection = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE preferences(id INTEGER PRIMARY KEY, recording INTEGER, idle_minutes INTEGER);
                CREATE TABLE categories(id TEXT PRIMARY KEY, name TEXT, color INTEGER);
                CREATE TABLE apps(key TEXT PRIMARY KEY, name TEXT, category_id TEXT, idle_minutes INTEGER);
                CREATE TABLE spans(id TEXT PRIMARY KEY, app_key TEXT, start_ticks INTEGER, end_ticks INTEGER);
                INSERT INTO preferences VALUES(1, 1, 5);
                INSERT INTO categories VALUES('legacy', '旧分类', 3);
                INSERT INTO apps VALUES('exe:legacy', 'Legacy', 'legacy', 30);
                INSERT INTO spans VALUES('00000000000000000000000000000001', 'exe:legacy', $start, $end);
                PRAGMA user_version=1;
                """;
            var start = new DateTimeOffset(2026, 12, 10, 1, 0, 0, TimeSpan.Zero);
            command.Parameters.AddWithValue("$start", start.UtcTicks);
            command.Parameters.AddWithValue("$end", start.AddMinutes(5).UtcTicks);
            command.ExecuteNonQuery();
        }
        var store = new UsageStore(file);
        var result = await store.LoadAsync();
        var history = await store.ReadSpansAsync(new UsageRange(new(2026, 12, 10), 1, TimeZoneInfo.Utc));
        Program.Check(result.Preferences == new UsagePreferences(RecordingPreference.Enabled, 5)
            && result.Apps.Single() == new UsageApp("exe:legacy", "Legacy", "legacy", 30)
            && result.Categories.Single() == new UsageCategory("legacy", "旧分类", 3)
            && history.Single().Duration == TimeSpan.FromMinutes(5),
            "upgrading a v2.1 database preserves consent, preferences, categories and real history");
    }
}
