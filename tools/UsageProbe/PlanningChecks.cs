using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.UsageProbe;

internal static class PlanningChecks
{
    internal static async Task RunAsync(string path)
    {
        var date = new DateOnly(2026, 12, 11);
        var next = date.AddDays(1);
        var store = new TodoService(new UsageStore(path));
        var id = Guid.NewGuid();
        var draft = new TodoDraft("复习", "材料", null, null, null, TodoPriority.High) { ReminderOffset = 15 };
        await store.SaveAsync(id, draft);
        var item = store.Items.Single();
        Program.Check(TodoPlan.WeekStart(date, DayOfWeek.Monday) == date.AddDays(-4)
            && TodoPlan.WeekStart(date, DayOfWeek.Sunday) == date.AddDays(-5),
            "week timelines use the configured weekday without changing the selected date");
        await store.RescheduleAsync(id, date, null, null);
        Program.Check(store.Items.Single().Draft == (draft with { Date = date }),
            "a date-only drop preserves the task and doesn't assign a clock time");
        var planned = TodoPlan.Place(item, date, 14 * 60 + 6, 45);
        Program.Check(planned == new TodoSlot(date, new(14, 0), new(14, 45)), "timeline drops snap to fifteen minutes using the configured duration");
        await store.RescheduleAsync(id, date, planned.Start, planned.End);
        item = store.Items.Single();
        var moved = TodoPlan.Place(item, next, 16 * 60 + 12, 30);
        Program.Check(moved == new TodoSlot(next, new(16, 15), new(17, 0))
            && TodoPlan.Place(item, next, 1440, 30) is { Start.Hour: 23, End.Hour: 23 },
            "moving a timed block preserves duration across days and within the final same-day slot");
        var resized = TodoPlan.Resize(item, true, 14 * 60 + 44);
        Program.Check(resized == new TodoSlot(date, new(14, 30), new(14, 45))
            && TodoPlan.Resize(item, false, 15 * 60 + 13) == new TodoSlot(date, new(14, 0), new(15, 15)),
            "both resize edges snap and maintain the minimum fifteen-minute duration");
        var overlap = item with { Id = Guid.NewGuid(), Draft = item.Draft with { Start = new(14, 30), End = new(15, 0) } };
        var adjacent = overlap with { Id = Guid.NewGuid(), Draft = overlap.Draft with { Start = new(15, 0), End = new(15, 30) } };
        var finished = overlap with { Id = Guid.NewGuid(), CompletedAt = DateTimeOffset.UtcNow };
        Program.Check(TodoPlan.Conflicts([item, overlap, adjacent, finished], item.Id, planned).Select(row => row.Id).SequenceEqual([overlap.Id])
            && TodoPlan.Layout([item, overlap, adjacent]) is [ { Columns: 2 }, { Columns: 2 }, { Columns: 1 } ],
            "time conflicts exclude adjacent and completed tasks and assign overlapping blocks to parallel lanes");
        await store.RescheduleAsync(id, next, moved.Start, moved.End);
        await store.SetCompletedAsync(id, true);
        await store.RescheduleAsync(id, date, null, null);
        var reloaded = new TodoService(new UsageStore(path));
        await reloaded.LoadAsync();
        Program.Check(reloaded.Items.Single() is { Completed: true, Draft: var persisted }
            && persisted == (draft with { Date = next, Start = moved.Start, End = moved.End }),
            "rescheduling writes only the schedule, survives restart and ignores completed targets");
    }
}
