namespace MiniWallpaper.Todo;

internal sealed record TodoSlot(DateOnly Date, TimeOnly? Start = null, TimeOnly? End = null)
{
    internal static TodoSlot For(TodoDraft draft, DateOnly date) => new(date, draft.Start, draft.End);
}

internal sealed record TodoLane(TodoItem Item, int Index, int Columns);

internal static class TodoPlan
{
    internal const int QuarterHour = 15;
    internal const int LastMinute = 1439;

    internal static DateOnly WeekStart(DateOnly date, DayOfWeek first) =>
        date.AddDays(-(((int)date.DayOfWeek - (int)first + 7) % 7));

    internal static IEnumerable<DateOnly> Dates(DateOnly first, int count) =>
        Enumerable.Range(0, count).Select(first.AddDays);

    internal static int Minute(TimeOnly time) => time.Hour * 60 + time.Minute;
    private static TimeOnly Time(int minute) => new(minute / 60, minute % 60);
    private static int Snap(double minute) => (int)Math.Round(minute / QuarterHour, MidpointRounding.AwayFromZero) * QuarterHour;
    private static int Floor(int minute) => minute / QuarterHour * QuarterHour;
    private static int Ceiling(int minute) => (minute + QuarterHour - 1) / QuarterHour * QuarterHour;

    internal static TodoSlot Place(TodoItem item, DateOnly date, double minute, int defaultDuration)
    {
        var duration = item.Draft.Start is { } start && item.Draft.End is { } end ? Minute(end) - Minute(start) : defaultDuration;
        // The current store uses same-day times. The latest position must leave space for the original duration.
        var from = Math.Clamp(Snap(minute), 0, Floor(LastMinute - duration));
        return new(date, Time(from), Time(from + duration));
    }

    internal static TodoSlot? Resize(TodoItem item, bool upperEdge, double minute)
    {
        if (item.Draft is not { Date: { } date, Start: { } start, End: { } end })
            return null;
        var first = Minute(start);
        var last = Minute(end);
        if (upperEdge && last >= QuarterHour)
            return new(date, Time(Math.Clamp(Snap(minute), 0, Floor(last - QuarterHour))), end);
        if (!upperEdge && first <= LastMinute - QuarterHour)
        {
            var lower = Ceiling(first + QuarterHour);
            var snapped = lower > LastMinute ? LastMinute : Math.Clamp(Snap(minute), lower, LastMinute);
            return new(date, start, Time(snapped));
        }
        return null;
    }

    internal static TodoItem[] Conflicts(IEnumerable<TodoItem> items, Guid moving, TodoSlot slot) =>
        slot is { Start: { } from, End: { } to } ? items.Where(other =>
            other.Id != moving && !other.Completed && other.Draft.Date == slot.Date
            && other.Draft.Start is { } start && other.Draft.End is { } end && from < end && start < to).ToArray() : [];

    internal static IReadOnlyList<TodoLane> Layout(IEnumerable<TodoItem> items)
    {
        var sorted = items.Where(item => item.Draft.Start.HasValue && item.Draft.End.HasValue)
            .OrderBy(item => item.Draft.Start).ThenByDescending(item => item.Draft.End).ThenBy(item => item.Id).ToArray();
        var result = new List<TodoLane>(sorted.Length);
        var from = 0;
        while (from < sorted.Length)
        {
            var lanes = new List<TimeOnly>();
            var groupEnd = sorted[from].Draft.End!.Value;
            var index = from;
            for (; index < sorted.Length; index++)
            {
                var item = sorted[index];
                var start = item.Draft.Start!.Value;
                var end = item.Draft.End!.Value;
                if (index > from && start >= groupEnd)
                    break;
                var lane = lanes.FindIndex(ending => ending <= start);
                if (lane < 0)
                {
                    lane = lanes.Count;
                    lanes.Add(end);
                }
                else
                    lanes[lane] = end;
                if (end > groupEnd)
                    groupEnd = end;
                result.Add(new(item, lane, 0));
            }
            for (var lane = from; lane < index; lane++)
                result[lane] = result[lane] with { Columns = lanes.Count };
            from = index;
        }
        return result;
    }
}
