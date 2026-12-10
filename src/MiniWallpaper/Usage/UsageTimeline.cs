namespace MiniWallpaper.Usage;

internal readonly record struct UsageClock(DateTimeOffset Utc, TimeSpan Elapsed);

internal readonly record struct UsageSpan(string Application, DateTimeOffset StartUtc, DateTimeOffset EndUtc)
{
    internal Guid Id { get; init; }
    internal TimeSpan Duration => EndUtc - StartUtc;
}

internal readonly record struct HourUsage(DateOnly Day, int Hour, TimeSpan Duration);

internal sealed class UsageTimeline
{
    private static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan MaximumSampleGap = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(1);
    private readonly List<UsageSpan> spans = [];
    private Observation? previous;

    internal IReadOnlyList<UsageSpan> Spans => spans;

    internal void Observe(UsageClock clock, string? application, TimeSpan? idle, TimeSpan? idleLimit = null)
    {
        if (previous is { } last)
        {
            var elapsed = clock.Elapsed - last.Clock.Elapsed;
            var projected = last.Clock.Utc + elapsed;
            if (elapsed > TimeSpan.Zero && elapsed <= MaximumSampleGap
                && (clock.Utc - projected).Duration() <= ClockTolerance)
            {
                if (last.Application is { } activeApp && last.Idle is { } lastIdle
                    && lastIdle >= TimeSpan.Zero && lastIdle < last.IdleLimit)
                {
                    var credited = TimeSpan.FromTicks(Math.Min(elapsed.Ticks, (last.IdleLimit - lastIdle).Ticks));
                    Append(new UsageSpan(activeApp, last.Clock.Utc, last.Clock.Utc + credited));
                }

                // Keep consecutive timestamps on the same monotonic clock until the wall clock jumps.
                clock = clock with { Utc = projected };
            }
        }
        previous = new Observation(clock, application, idle, idleLimit ?? IdleLimit);
    }

    internal void Interrupt(UsageClock clock) => Observe(clock, null, null);
    internal void Discontinue() => previous = null;

    internal UsageSpan[] Drain()
    {
        var result = spans.ToArray();
        spans.Clear();
        return result;
    }

    private void Append(UsageSpan span)
    {
        if (spans.Count > 0 && spans[^1] is var last
            && last.Application == span.Application && last.EndUtc == span.StartUtc)
        {
            spans[^1] = last with { EndUtc = span.EndUtc };
            return;
        }
        spans.Add(span with { Id = Guid.NewGuid() });
    }

    internal static IEnumerable<HourUsage> SplitByLocalHour(UsageSpan span, TimeZoneInfo zone)
    {
        var cursor = span.StartUtc;
        while (cursor < span.EndUtc)
        {
            var local = TimeZoneInfo.ConvertTime(cursor, zone);
            var remaining = TimeSpan.TicksPerHour - local.TimeOfDay.Ticks % TimeSpan.TicksPerHour;
            var boundary = cursor.AddTicks(remaining);
            var end = boundary < span.EndUtc ? boundary : span.EndUtc;
            end = LimitToOffsetChange(cursor, end, local.Offset, zone);
            yield return new HourUsage(DateOnly.FromDateTime(local.DateTime), local.Hour, end - cursor);
            cursor = end;
        }
    }

    private static DateTimeOffset LimitToOffsetChange(DateTimeOffset start, DateTimeOffset end, TimeSpan offset, TimeZoneInfo zone)
    {
        if (zone.GetUtcOffset(end.AddTicks(-1)) == offset)
            return end;

        var low = start.UtcTicks + 1;
        var high = end.UtcTicks - 1;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (zone.GetUtcOffset(new DateTimeOffset(middle, TimeSpan.Zero)) == offset)
                low = middle + 1;
            else
                high = middle;
        }
        return new DateTimeOffset(low, TimeSpan.Zero);
    }

    private readonly record struct Observation(UsageClock Clock, string? Application, TimeSpan? Idle, TimeSpan IdleLimit);
}
