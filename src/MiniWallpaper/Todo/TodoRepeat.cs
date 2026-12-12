namespace MiniWallpaper.Todo;

internal enum RepeatUnit { Day, Week, Month, Year }

internal sealed record TodoRepeat(RepeatUnit Unit, int Every = 1, int Weekdays = 0, DateOnly? Until = null)
{
    internal bool Valid(DateOnly anchor) => Enum.IsDefined(Unit) && Every is >= 1 and <= 999
        && Weekdays is >= 0 and < 128 && (Until is null || Until >= anchor && Until <= TodoDraft.LastSupportedDate);

    internal DateOnly? Next(DateOnly anchor, DateOnly occurrence)
    {
        if (!Valid(anchor) || occurrence < anchor)
            return null;
        var limit = Until ?? TodoDraft.LastSupportedDate;
        if (occurrence >= limit)
            return null;
        if (Unit == RepeatUnit.Day)
            return occurrence.DayNumber + Every <= limit.DayNumber ? occurrence.AddDays(Every) : null;
        if (Unit == RepeatUnit.Week)
        {
            var mask = Weekdays == 0 ? 1 << (int)anchor.DayOfWeek : Weekdays;
            var monday = TodoPlan.WeekStart(anchor, DayOfWeek.Monday).DayNumber;
            var from = occurrence.DayNumber + 1;
            var week = (from - monday) / 7;
            var start = monday + (week + (Every - week % Every) % Every) * 7;
            for (var attempt = 0; attempt < 2; attempt++, start += Every * 7)
                for (var day = Math.Max(start, from); day <= Math.Min(start + 6, limit.DayNumber); day++)
                {
                    var candidate = DateOnly.FromDayNumber(day);
                    if ((mask & (1 << (int)candidate.DayOfWeek)) != 0)
                        return candidate;
                }
            return null;
        }
        // Always anchor to the original day, so Jan 31 → Feb 28 → Mar 31.
        var months = (occurrence.Year - anchor.Year) * 12 + occurrence.Month - anchor.Month
            + Every * (Unit == RepeatUnit.Year ? 12 : 1);
        if (months > (limit.Year - anchor.Year) * 12 + limit.Month - anchor.Month)
            return null;
        var next = anchor.AddMonths(months);
        return next <= limit ? next : null;
    }

    internal string Label
    {
        get
        {
            var unit = Unit switch { RepeatUnit.Day => "天", RepeatUnit.Week => "周", RepeatUnit.Month => "月", _ => "年" };
            var result = Every == 1 ? "每" + unit : $"每 {Every} {unit}";
            if (Unit == RepeatUnit.Week && Weekdays != 0)
                result += " " + string.Join("、", Enumerable.Range(1, 7).Where(i => (Weekdays & (1 << (i % 7))) != 0)
                    .Select(i => "日一二三四五六"[i % 7]));
            return Until is { } last ? $"{result} · 至 {last:yyyy/M/d}" : result;
        }
    }
}

internal sealed record TodoSeries(string Id, DateOnly Anchor, TodoRepeat Rule, DateOnly Occurrence, bool Advanced);
