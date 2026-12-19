using MiniWallpaper.Usage;

namespace MiniWallpaper.Todo;

internal sealed record TodoReminder(TodoItem Item, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool Snoozed)
{
    internal static string Summary(IReadOnlyList<TodoReminder> due)
    {
        var late = due.Count(item => item.Overdue);
        return late == 0 ? $"{due.Count} 项待办需要提醒" : late == due.Count ? $"{late} 项待办已逾期"
            : $"{due.Count} 项待办提醒，其中 {late} 项已逾期";
    }

    internal bool Overdue { get; init; }
    internal long Token => Item.LastReminderAt?.UtcTicks ?? 0;
}

internal sealed class ReminderService(TodoService todo, DateTimeOffset? startup = null)
{
    private bool checking;
    private DateTimeOffset? catchUpBefore = startup;

    internal static TodoReminder? Due(TodoItem item, TodoOptions settings, DateTimeOffset now, TimeZoneInfo zone, DateTimeOffset? startup = null)
    {
        if (!settings.RemindersEnabled || item.Completed || item.Draft.Date is not { } date)
            return null;
        var offset = item.Draft.ReminderOffset ?? settings.DefaultReminder;
        if (offset < 0)
            return null;
        var range = new UsageRange(date, 1, zone);
        var starts = range.LocalTimeUtc(date.ToDateTime(item.Draft.Start ?? TimeOnly.MinValue));
        var ends = range.LocalTimeUtc(item.Draft.End is { } end ? date.ToDateTime(end) : date.AddDays(1).ToDateTime(TimeOnly.MinValue));
        // A pre-start reminder does not count as the one missed-deadline notification.
        if (startup is { } launch && item.SnoozeUntil is null && ends <= launch && ends <= now
            && (item.LastReminderAt is null || item.LastReminderAt < ends))
            return new(item, starts, ends, false) { Overdue = true };
        if (!item.Draft.Start.HasValue && !item.SnoozeUntil.HasValue)
            return null;
        var due = item.SnoozeUntil ?? starts.AddMinutes(-offset);
        if (now < due || (item.SnoozeUntil is null && (now >= ends || item.LastReminderAt.HasValue)))
            return null;
        return new(item, starts, ends, item.SnoozeUntil.HasValue);
    }

    internal async Task<IReadOnlyList<TodoReminder>> CheckAsync(TodoOptions settings, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (checking)
            return [];
        checking = true;
        try
        {
            await todo.AdvanceOverdueAsync(now, zone);
            if (!settings.RemindersEnabled) catchUpBefore = null;
            if (!settings.RemindersEnabled || settings.IsQuiet(TimeZoneInfo.ConvertTime(now, zone).DateTime))
                return [];
            var due = todo.Items.Select(item => Due(item, settings, now, zone, catchUpBefore)).OfType<TodoReminder>()
                .OrderBy(reminder => reminder.StartsAt).ToArray();
            if (due.Length == 0)
            {
                catchUpBefore = null;
                return [];
            }
            var claimed = (await todo.ClaimRemindersAsync(due.Select(reminder => reminder.Item).ToArray(), now)).ToHashSet();
            if (claimed.Count == due.Length) catchUpBefore = null;
            return due.Where(reminder => claimed.Contains(reminder.Item.Id)
                    && todo.Items.Any(item => item.Id == reminder.Item.Id && !item.Completed && item.LastReminderAt == now))
                .Select(reminder => reminder with { Item = reminder.Item with { LastReminderAt = now } }).ToArray();
        }
        finally { checking = false; }
    }
}
