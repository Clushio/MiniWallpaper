using System.Globalization;

namespace MiniWallpaper.Usage;

internal readonly record struct UsageRange(DateOnly FirstDay, int Days, TimeZoneInfo Zone)
{
    internal DateTimeOffset StartUtc => MidnightUtc(FirstDay);
    internal DateTimeOffset EndUtc => MidnightUtc(FirstDay.AddDays(Days));

    internal static UsageRange Current(int days, DateTimeOffset utcNow, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, zone).DateTime);
        return new(today.AddDays(1 - days), days, zone);
    }

    private DateTimeOffset MidnightUtc(DateOnly day)
    {
        var time = day.ToDateTime(TimeOnly.MinValue);
        while (Zone.IsInvalidTime(time))
            time = time.AddMinutes(1);
        var offset = Zone.IsAmbiguousTime(time) ? Zone.GetAmbiguousTimeOffsets(time).Max() : Zone.GetUtcOffset(time);
        return new DateTimeOffset(time, offset).ToUniversalTime();
    }
}

internal sealed record UsageRank(UsageApp App, UsageCategory? Category, TimeSpan Duration);
internal sealed record UsageGroup(UsageCategory? Category, TimeSpan Duration);
internal sealed record UsageDayRow(DateOnly Date, UsageApp App, UsageCategory? Category, TimeSpan Duration);
internal sealed record UsageColumn(string Label, string Detail, IReadOnlyList<UsageGroup> Groups)
{
    internal long Ticks => Groups.Sum(group => group.Duration.Ticks);
}

internal sealed record UsageReport(
    UsageRange Range, TimeSpan Total, IReadOnlyList<UsageColumn> Columns,
    IReadOnlyList<UsageRank> Rankings, IReadOnlyList<UsageDayRow> Days)
{
    internal static UsageReport Build(UsageRange range, IReadOnlyList<UsageSpan> stored, IReadOnlyList<UsageSpan> live,
        IReadOnlyDictionary<string, UsageApp> apps, IReadOnlyList<UsageCategory> categories)
    {
        var spans = stored.ToDictionary(span => span.Id);
        foreach (var span in live)
            if (!spans.TryGetValue(span.Id, out var previous) || previous.EndUtc < span.EndUtc)
                spans[span.Id] = span;

        var start = range.StartUtc;
        var end = range.EndUtc;
        var week = range.Days > 1;
        var chart = Enumerable.Range(0, week ? range.Days : 24).Select(_ => new Dictionary<string, long>()).ToArray();
        var categoryMap = categories.ToDictionary(category => category.Id);
        var byApp = new Dictionary<string, long>();
        var byDay = new Dictionary<(DateOnly Day, string App), long>();

        foreach (var span in spans.Values)
        {
            var from = span.StartUtc < start ? start : span.StartUtc;
            var to = span.EndUtc > end ? end : span.EndUtc;
            if (to <= from || !apps.TryGetValue(span.Application, out var app))
                continue;

            byApp[app.Key] = byApp.GetValueOrDefault(app.Key) + (to - from).Ticks;
            foreach (var slice in UsageTimeline.SplitByLocalHour(span with { StartUtc = from, EndUtc = to }, range.Zone))
            {
                var dayIndex = slice.Day.DayNumber - range.FirstDay.DayNumber;
                if (dayIndex < 0 || dayIndex >= range.Days)
                    continue;
                var slot = chart[week ? dayIndex : slice.Hour];
                var category = app.CategoryId ?? "";
                slot[category] = slot.GetValueOrDefault(category) + slice.Duration.Ticks;
                var key = (slice.Day, app.Key);
                byDay[key] = byDay.GetValueOrDefault(key) + slice.Duration.Ticks;
            }
        }

        UsageCategory? FindCategory(string? id) => id is null ? null : categoryMap.GetValueOrDefault(id);
        var columns = chart.Select((groups, index) =>
        {
            var day = range.FirstDay.AddDays(week ? index : 0);
            var label = week ? day.ToString("M/d", CultureInfo.InvariantCulture) : $"{index:00}";
            var detail = week ? day.ToString("M 月 d 日", CultureInfo.InvariantCulture) : $"{index:00}:00–{index + 1:00}:00";
            return new UsageColumn(label, detail, groups.Select(pair =>
                new UsageGroup(FindCategory(pair.Key), TimeSpan.FromTicks(pair.Value)))
                .OrderBy(group => group.Category?.ColorIndex ?? int.MaxValue).ThenBy(group => group.Category?.Id).ToArray());
        }).ToArray();
        var rankings = byApp.Select(pair => new UsageRank(apps[pair.Key], FindCategory(apps[pair.Key].CategoryId), TimeSpan.FromTicks(pair.Value)))
            .OrderByDescending(row => row.Duration).ThenBy(row => row.App.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var days = byDay.Select(pair =>
        {
            var app = apps[pair.Key.App];
            return new UsageDayRow(pair.Key.Day, app, FindCategory(app.CategoryId), TimeSpan.FromTicks(pair.Value));
        }).OrderBy(row => row.Date).ThenByDescending(row => row.Duration).ToArray();
        return new(range, TimeSpan.FromTicks(byApp.Values.Sum()), columns, rankings, days);
    }
}
