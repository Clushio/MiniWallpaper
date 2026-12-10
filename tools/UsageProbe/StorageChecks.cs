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
