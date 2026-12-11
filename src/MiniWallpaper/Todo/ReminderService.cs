using MiniWallpaper.Usage;

namespace MiniWallpaper.Todo;

internal sealed record TodoReminder(TodoItem Item, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool Snoozed)
{
    internal long Token => Item.LastReminderAt?.UtcTicks ?? 0;
}

internal sealed class ReminderService(TodoService todo)
{
    private bool checking;

    internal static TodoReminder? Due(TodoItem item, TodoOptions settings, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (!settings.RemindersEnabled || item.Completed || item.Draft.Date is not { } date
            || item.Draft.Start is not { } start || item.Draft.End is not { } end)
            return null;
        var offset = item.Draft.ReminderOffset ?? settings.DefaultReminder;
        if (offset < 0)
            return null;
        var range = new UsageRange(date, 1, zone);
        var starts = range.LocalTimeUtc(date.ToDateTime(start));
        var ends = range.LocalTimeUtc(date.ToDateTime(end));
        var due = item.SnoozeUntil ?? starts.AddMinutes(-offset);
        if (now < due || (item.SnoozeUntil is null && (now >= ends || item.LastReminderAt.HasValue)))
            return null;
        return new(item, starts, ends, item.SnoozeUntil.HasValue);
    }

    internal async Task<IReadOnlyList<TodoReminder>> CheckAsync(TodoOptions settings, DateTimeOffset now, TimeZoneInfo zone)
    {
        if (checking || !settings.RemindersEnabled || settings.IsQuiet(TimeZoneInfo.ConvertTime(now, zone).DateTime))
            return [];
        checking = true;
        try
        {
            var due = todo.Items.Select(item => Due(item, settings, now, zone)).OfType<TodoReminder>()
                .OrderBy(reminder => reminder.StartsAt).ToArray();
            if (due.Length == 0)
                return [];
            var claimed = (await todo.ClaimRemindersAsync(due.Select(reminder => reminder.Item).ToArray(), now)).ToHashSet();
            return due.Where(reminder => claimed.Contains(reminder.Item.Id)
                    && todo.Items.Any(item => item.Id == reminder.Item.Id && !item.Completed && item.LastReminderAt == now))
                .Select(reminder => reminder with { Item = reminder.Item with { LastReminderAt = now } }).ToArray();
        }
        finally { checking = false; }
    }
}
