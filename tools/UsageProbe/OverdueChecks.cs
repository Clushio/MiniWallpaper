using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.UsageProbe;

internal static class OverdueChecks
{
    internal static async Task RunAsync(string file)
    {
        var day = new DateOnly(2026, 12, 16);
        var zone = TimeZoneInfo.CreateCustomTimeZone("local", TimeSpan.FromHours(8), "local", "local");
        var start = new DateTimeOffset(2026, 12, 16, 1, 0, 0, TimeSpan.Zero);
        var draft = new TodoDraft("复盘", "", day, new(9, 0), new(10, 0), TodoPriority.Medium)
            { Steps = [new("读", true), new("写", false)] };
        var todo = new TodoService(new UsageStore(file));
        var id = Guid.NewGuid();
        await todo.SaveSeriesAsync(id, draft, new(RepeatUnit.Day, Until: day.AddDays(3)));
        var live = new ReminderService(todo, start);
        Program.Check((await live.CheckAsync(new(), start, zone)).Single().Item.Id == id, "normal pre-deadline reminder");
        var restart = start.AddDays(2).AddMinutes(-30);
        var reopened = new TodoService(new UsageStore(file));
        await reopened.LoadAsync();
        var service = new ReminderService(reopened, restart);
        Program.Check((await service.CheckAsync(new() { QuietEnabled = true, QuietEnd = 9 * 60 }, restart, zone)).Count == 0
            && reopened.Items.Count == 3 && reopened.Items.All(x => !x.Completed)
            && reopened.Items.Count(x => x.Series?.Advanced == false) == 1
            && reopened.Items.Last().Draft.Steps.All(step => !step.Done),
            "multiple missed days continue through quiet hours without completing old tasks or copying checks");
        var due = await service.CheckAsync(new(), restart.AddMinutes(20), zone);
        Program.Check(due.Count(x => x.Overdue) == 2 && due.Any(x => x.Item.Id == id && x.Overdue)
            && WindowsTodoToast.BuildXml([due.First(x => x.Overdue)], restart, zone).Contains("已逾期")
            && (await service.CheckAsync(new(), restart.AddMinutes(21), zone)).Count == 0,
            "missed deadlines notify once after quiet hours even if a lead reminder was delivered");
        var again = new TodoService(new UsageStore(file));
        await again.LoadAsync();
        var second = new ReminderService(again, restart.AddMinutes(22));
        Program.Check((await second.CheckAsync(new(), restart.AddMinutes(22), zone)).Count == 0,
            "startup catch-up persists across launches");
        await again.SetCompletedAsync(id, true);
        await again.SetCompletedAsync(id, false);
        await again.SetCompletedAsync(id, true);
        Program.Check(again.Items.Count == 3, "finishing an overdue occurrence never duplicates the successor");
        await second.CheckAsync(new() { RemindersEnabled = false }, start.AddDays(2).AddHours(1), zone);
        Program.Check(again.Items.Count == 4 && again.Items.Last().Draft.Date == day.AddDays(3),
            "at the local end minute a series advances even when notifications are disabled");
        await second.CheckAsync(new(), start.AddDays(6), zone);
        Program.Check(again.Items.Count == 4 && again.Items.All(x => x.Series!.Advanced), "recurrence honors inclusive last day");
        var seriesId = Guid.NewGuid();
        await again.SaveSeriesAsync(seriesId, draft, new(RepeatUnit.Day));
        var undo = new TodoUndo(again.Items, seriesId);
        await again.SetCompletedAsync(seriesId, true);
        undo.Record(again.Items);
        await again.UndoAsync(undo);
        var restored = again.Items.Single(x => x.Id == seriesId);
        Program.Check(again.Items.Count == 5 && !restored.Completed && restored.Series is { Advanced: false }
            && restored.Draft.Steps.SequenceEqual(draft.Steps), "undo restores steps and removes only the generated successor");
        var deletion = new TodoUndo(again.Items, seriesId);
        await again.DeleteAsync(seriesId, deletion);
        deletion.Record(again.Items);
        await again.UndoAsync(deletion);
        await again.SkipAsync(seriesId);
        Program.Check(again.Items.Count == 6 && again.Items.Any(x => x.Series?.Id == restored.Series?.Id
            && x.Draft.Date == day.AddDays(1)), "undoing deletion restores the original recurrence template");
        var move = new TodoUndo(again.Items, null);
        await again.MoveAsync(seriesId, id, false);
        move.Record(again.Items);
        await again.UndoAsync(move);
        Program.Check(again.Items.All(x => x.Position == move.Before[x.Id].Position), "undo restores previous manual ordering");
        var allDay = new TodoItem(Guid.NewGuid(), draft with { Start = null, End = null }, start, start, null);
        Program.Check(ReminderService.Due(allDay, new(), restart, zone, restart) is { Overdue: true }
            && ReminderService.Due(allDay with { CompletedAt = start }, new(), restart, zone, restart) is null
            && ReminderService.Due(allDay with { SnoozeUntil = restart.AddHours(1) }, new(), restart, zone, restart) is null
            && ReminderService.Due(allDay with { Draft = allDay.Draft with { ReminderOffset = -1 } }, new(), restart, zone, restart) is null,
            "date-only tasks catch up at midnight, respecting completion, snooze and opt-out");
    }
}
