using System.Globalization;

namespace MiniWallpaper.Usage;

internal readonly record struct UsageRange(
    DateOnly FirstDay, int Days, TimeZoneInfo Zone, DateTimeOffset? Through = null, DateTimeOffset? From = null)
{
    internal bool IncludeTracks { get; init; }
    internal const int WeekDays = 7;
    internal const int MonthDays = 30;

    internal DateTimeOffset StartUtc => From ?? LocalTimeUtc(FirstDay.ToDateTime(TimeOnly.MinValue));
    internal DateTimeOffset EndUtc => Through ?? LocalTimeUtc(FirstDay.AddDays(Days).ToDateTime(TimeOnly.MinValue));

    internal static UsageRange Current(int days, DateTimeOffset utcNow, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(utcNow, zone).DateTime);
        return new(today.AddDays(1 - days), days, zone);
    }

    internal DateTimeOffset LocalTimeUtc(DateTime time)
    {
        while (Zone.IsInvalidTime(time))
            time = time.AddMinutes(1);
        var offset = Zone.IsAmbiguousTime(time) ? Zone.GetAmbiguousTimeOffsets(time).Max() : Zone.GetUtcOffset(time);
        return new DateTimeOffset(time, offset).ToUniversalTime();
    }

    internal UsageRange Previous(int? shiftDays = null)
    {
        var shift = shiftDays ?? Days;
        var localEnd = TimeZoneInfo.ConvertTime(EndUtc, Zone).DateTime;
        var localStart = From is { } start ? TimeZoneInfo.ConvertTime(start, Zone).DateTime : (DateTime?)null;
        return new(FirstDay.AddDays(-shift), Days, Zone, LocalTimeUtc(localEnd.AddDays(-shift)),
            localStart is { } firstTime ? LocalTimeUtc(firstTime.AddDays(-shift)) : null);
    }

    internal static DateOnly Monday(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % WeekDays));
    internal static UsageRange CalendarMonth(DateOnly date, TimeZoneInfo zone) =>
        new(new(date.Year, date.Month, 1), DateTime.DaysInMonth(date.Year, date.Month), zone);

    internal static UsageRange WeekToDate(DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var monday = Monday(today);
        return new(monday, today.DayNumber - monday.DayNumber + 1, zone, now);
    }
}

internal sealed record UsageRank(UsageApp App, UsageCategory? Category, TimeSpan Duration);
internal sealed record UsageGroup(UsageCategory? Category, TimeSpan Duration);
internal sealed record UsageDayRow(DateOnly Date, UsageApp App, UsageCategory? Category, TimeSpan Duration);
internal sealed record UsageHourRow(DateOnly Day, IReadOnlyList<IReadOnlyList<UsageGroup>> Hours);
internal sealed record UsageCalendarDay(DateOnly Date, TimeSpan Duration);

internal sealed record UsageColumn(string Label, string Detail, IReadOnlyList<UsageGroup> Groups)
{
    internal long Ticks => Groups.Sum(group => group.Duration.Ticks);
}

internal sealed record UsageReport(
    UsageRange Range, TimeSpan Total, IReadOnlyList<UsageColumn> Columns,
    IReadOnlyList<UsageRank> Rankings, IReadOnlyList<UsageDayRow> Days)
{
    internal sealed record Quarter(TimeSpan Duration, UsageCategory? Category);
    internal Quarter?[] Tracks { get; init; } = [];
    internal IReadOnlyList<UsageHourRow> Hours { get; init; } = [];
    internal IReadOnlyList<UsageGroup> Categories => Rankings.GroupBy(row => row.Category)
        .Select(group => new UsageGroup(group.Key, TimeSpan.FromTicks(group.Sum(row => row.Duration.Ticks))))
        .OrderByDescending(group => group.Duration).ToArray();

    internal IReadOnlyList<UsageColumn> DailyTrend(Func<UsageDayRow, bool> include)
    {
        var daily = Days.Where(include).ToLookup(row => row.Date);
        return Enumerable.Range(0, Range.Days).Select(index =>
        {
            var date = Range.FirstDay.AddDays(index);
            return new UsageColumn($"{date:M/d}", $"{date:M 月 d 日}", daily[date].GroupBy(row => row.Category)
                .Select(group => new UsageGroup(group.Key, TimeSpan.FromTicks(group.Sum(row => row.Duration.Ticks))))
                .ToArray());
        }).ToArray();
    }

    internal IReadOnlyList<UsageCalendarDay?> Calendar()
    {
        var leading = ((int)Range.FirstDay.DayOfWeek + 6) % UsageRange.WeekDays;
        var occupied = leading + Range.Days;
        var weeks = (occupied + UsageRange.WeekDays - 1) / UsageRange.WeekDays;
        var days = new UsageCalendarDay?[weeks * UsageRange.WeekDays];
        for (var day = 0; day < Range.Days; day++)
            days[leading + day] = new(Range.FirstDay.AddDays(day), Range.Days == 1 ? Total : TimeSpan.FromTicks(Columns[day].Ticks));
        return days;
    }

    internal static UsageReport Build(UsageRange range, IReadOnlyList<UsageSpan> stored, IReadOnlyList<UsageSpan> live,
        IReadOnlyDictionary<string, UsageApp> apps, IReadOnlyList<UsageCategory> categories,
        IReadOnlyDictionary<string, string>? aliases = null)
    {
        var spans = stored.ToDictionary(span => span.Id);
        foreach (var span in live)
            if (!spans.TryGetValue(span.Id, out var previous) || previous.EndUtc < span.EndUtc)
                spans[span.Id] = span;

        var start = range.StartUtc;
        var end = range.EndUtc;
        var byDate = range.Days > 1;
        var showHours = range.Days <= UsageRange.WeekDays;
        var chart = Enumerable.Range(0, byDate ? range.Days : 24).Select(_ => new Dictionary<string, long>()).ToArray();
        // Only the home range needs quarter-hour resolution. Use the same
        // clipped, deduplicated spans and local offset boundaries as the charts.
        var tracks = range.IncludeTracks ? new Dictionary<string, long>?[range.Days * 96] : [];
        var hourBuckets = new Dictionary<(int Day, int Hour), Dictionary<string, long>>();
        var categoryMap = categories.ToDictionary(category => category.Id);
        var byApp = new Dictionary<string, long>();
        var byDay = new Dictionary<(DateOnly Day, string App), long>();

        foreach (var span in spans.Values)
        {
            var from = span.StartUtc < start ? start : span.StartUtc;
            var to = span.EndUtc > end ? end : span.EndUtc;
            var key = aliases?.GetValueOrDefault(span.Application) ?? UsageAppIdentity.KeyFor(span.Application);
            if (to <= from || !apps.TryGetValue(key, out var app) || app.Excluded)
                continue;

            byApp[app.Key] = byApp.GetValueOrDefault(app.Key) + (to - from).Ticks;
            var cursor = from;
            foreach (var slice in UsageTimeline.SplitByLocalHour(span with { StartUtc = from, EndUtc = to }, range.Zone))
            {
                var dayIndex = slice.Day.DayNumber - range.FirstDay.DayNumber;
                var startOfSlice = cursor;
                cursor += slice.Duration;
                if (dayIndex < 0 || dayIndex >= range.Days)
                    continue;
                var slot = chart[byDate ? dayIndex : slice.Hour];
                var category = app.CategoryId ?? "";
                slot[category] = slot.GetValueOrDefault(category) + slice.Duration.Ticks;
                if (tracks.Length != 0)
                {
                    const long step = TimeSpan.TicksPerMinute * 15;
                    long time = TimeZoneInfo.ConvertTime(startOfSlice, range.Zone).TimeOfDay.Ticks;
                    long limit = time + slice.Duration.Ticks;
                    while (time < limit)
                    {
                        var index = dayIndex * 96 + (int)(time / step);
                        var bucket = tracks[index] ??= new();
                        var endOfSlot = Math.Min(limit, time - time % step + step);
                        bucket[category] = bucket.GetValueOrDefault(category) + endOfSlot - time;
                        time = endOfSlot;
                    }
                }
                if (showHours)
                {
                    var coordinate = (dayIndex, slice.Hour);
                    if (!hourBuckets.TryGetValue(coordinate, out var hour))
                        hourBuckets.Add(coordinate, hour = []);
                    hour[category] = hour.GetValueOrDefault(category) + slice.Duration.Ticks;
                }
                var dayKey = (slice.Day, app.Key);
                byDay[dayKey] = byDay.GetValueOrDefault(dayKey) + slice.Duration.Ticks;
            }
        }

        UsageCategory? FindCategory(string? id) => id is null ? null : categoryMap.GetValueOrDefault(id);
        IReadOnlyList<UsageGroup> GroupsByCategory(Dictionary<string, long> groups) => groups.Select(pair =>
            new UsageGroup(FindCategory(pair.Key), TimeSpan.FromTicks(pair.Value)))
            .OrderBy(group => group.Category?.ColorIndex ?? int.MaxValue).ThenBy(group => group.Category?.Id).ToArray();

        var columns = chart.Select((groups, index) =>
        {
            var day = range.FirstDay.AddDays(byDate ? index : 0);
            var label = byDate ? day.ToString("M/d", CultureInfo.InvariantCulture) : $"{index:00}";
            var detail = byDate ? day.ToString("M 月 d 日", CultureInfo.InvariantCulture) : $"{index:00}:00–{index + 1:00}:00";
            return new UsageColumn(label, detail, GroupsByCategory(groups));
        }).ToArray();
        var rankings = byApp.Select(pair => new UsageRank(apps[pair.Key], FindCategory(apps[pair.Key].CategoryId), TimeSpan.FromTicks(pair.Value)))
            .OrderByDescending(row => row.Duration).ThenBy(row => row.App.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var days = byDay.Select(pair =>
        {
            var app = apps[pair.Key.App];
            return new UsageDayRow(pair.Key.Day, app, FindCategory(app.CategoryId), TimeSpan.FromTicks(pair.Value));
        }).OrderBy(row => row.Date).ThenByDescending(row => row.Duration).ToArray();
        return new(range, TimeSpan.FromTicks(byApp.Values.Sum()), columns, rankings, days)
        {
            Tracks = tracks.Select(slot => slot is null ? null : new Quarter(
                TimeSpan.FromTicks(slot.Values.Sum()), FindCategory(slot.MaxBy(x => x.Value).Key))).ToArray(),
            Hours = showHours ? Enumerable.Range(0, range.Days).Select(day => new UsageHourRow(range.FirstDay.AddDays(day),
                Enumerable.Range(0, 24).Select(hour => hourBuckets.TryGetValue((day, hour), out var groups)
                    ? GroupsByCategory(groups) : Array.Empty<UsageGroup>()).ToArray())).ToArray() : [],
        };
    }
}
