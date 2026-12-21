using System.IO;
using System.Xml.Linq;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.UsageProbe;

internal static class ReminderChecks
{
    internal static async Task RunAsync(string file)
    {
        var store = new UsageStore(file);
        var todos = new TodoService(store);
        var zone = TimeZoneInfo.Utc;
        var start = new DateTimeOffset(2027, 3, 15, 10, 0, 0, TimeSpan.Zero);
        var day = DateOnly.FromDateTime(start.DateTime);
        var draft = new TodoDraft("复习 <材料>", "", day, new(10, 0), new(11, 0), TodoPriority.High);
        var options = new TodoOptions();
        var id = Guid.NewGuid();
        await todos.SaveAsync(id, draft);
        var item = todos.Items.Single();
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                ALTER TABLE TodoItems DROP COLUMN sort_position;
                DROP INDEX TodoOccurrence;
                ALTER TABLE TodoItems DROP COLUMN series_id;
                ALTER TABLE TodoItems DROP COLUMN occurrence_day;
                ALTER TABLE TodoItems DROP COLUMN advanced;
                ALTER TABLE TodoItems DROP COLUMN skipped_ticks;
                DROP TABLE TodoSeries;
                DROP TABLE TodoSteps;
                DROP TABLE TodoItemTags;
                ALTER TABLE TodoItems DROP COLUMN category_id;
                DROP TABLE TodoCategories;
                DROP TABLE TodoTags;
                PRAGMA user_version=4;
                """;
            command.ExecuteNonQuery();
            await VerifyReleaseUpgradeAsync(connection, Path.GetDirectoryName(file)!, item);
            command.CommandText = """
                ALTER TABLE TodoItems DROP COLUMN archived_ticks;
                ALTER TABLE TodoItems DROP COLUMN last_reminder_ticks;
                ALTER TABLE TodoItems DROP COLUMN snooze_ticks;
                ALTER TABLE TodoItems DROP COLUMN reminder_offset;
                PRAGMA user_version=3;
                """;
            command.ExecuteNonQuery();
        }
        await todos.LoadAsync();
        Program.Check(todos.Items.Single() == item, "the reminder migration preserves original tasks from the first Todo preview");
        foreach (var offset in TodoOptions.SnoozeMinutes)
        {
            var withOffset = item with { Draft = draft with { ReminderOffset = offset } };
            Program.Check(ReminderService.Due(withOffset, options, start.AddMinutes(-offset).AddTicks(-1), zone) is null
                && ReminderService.Due(withOffset, options, start.AddMinutes(-offset), zone) is not null,
                $"{offset}-minute reminders trigger exactly at the configured lead time");
        }
        Program.Check(ReminderService.Due(item with { Draft = draft with { ReminderOffset = -1 } }, options, start, zone) is null
            && ReminderService.Due(item with { Draft = draft with { Start = null, End = null } }, options, start, zone) is null,
            "disabling or omitting a start time never generates a reminder");
        Program.Check(ReminderService.Due(item with { SnoozeUntil = start.AddHours(2), LastReminderAt = start },
            options, start.AddHours(2), zone) is { Snoozed: true }, "an explicit snooze still rings once if the task's planned end has passed");

        var service = new ReminderService(todos);
        var night = options with { QuietEnabled = true, QuietStart = 22 * 60, QuietEnd = 10 * 60 };
        Program.Check(night.IsQuiet(new(2027, 3, 15, 23, 5, 0)) && night.IsQuiet(start.AddMinutes(-1).DateTime)
            && !night.IsQuiet(start.DateTime), "cross-midnight quiet hours suppress late and early checks");
        Program.Check((await service.CheckAsync(night, start.AddMinutes(-10), zone)).Count == 0,
            "quiet hours defer a due reminder");
        var second = Guid.NewGuid();
        await todos.SaveAsync(second, draft with { Title = "第二项" });
        var due = await service.CheckAsync(night, start, zone);
        Program.Check(due.Count == 2 && (await service.CheckAsync(night, start, zone)).Count == 0,
            "quiet hours return one catch-up batch and immediately persist the claims");
        var single = due.First(reminder => reminder.Item.Id == id);
        var xml = XElement.Parse(WindowsTodoToast.BuildXml([single], start, zone));
        Program.Check(xml.Descendants("action").Count() == 4 && xml.Descendants("selection").Count() == 4
            && xml.Descendants("text").First().Value == draft.Title
            && TodoToastAction.Parse(xml.Descendants("action").First().Attribute("arguments")!.Value, "15") is { Name: "open", Delay: 15 },
            "native notification payload escapes titles and declares all actions and snooze choices");
        await todos.SnoozeAsync(id, start.AddMinutes(15), single.Token);
        await todos.SnoozeAsync(id, start.AddMinutes(30), single.Token);
        var reloaded = new TodoService(new UsageStore(file));
        await reloaded.LoadAsync();
        var restarted = new ReminderService(reloaded);
        Program.Check((await restarted.CheckAsync(options, start.AddMinutes(14), zone)).Count == 0
            && (await restarted.CheckAsync(options, start.AddMinutes(15), zone)).Single().Snoozed
            && reloaded.Items.Single(x => x.Id == id).Draft == draft, "snooze persists, never duplicates and keeps the original schedule");

        await reloaded.SaveAsync(id, draft with { Date = day.AddDays(1) });
        Program.Check(reloaded.Items.Single(x => x.Id == id).LastReminderAt is null
            && (await restarted.CheckAsync(options, start.AddDays(1).AddMinutes(-10), zone)).Single().Item.Id == id,
            "replanning recalculates reminders");
        await reloaded.SetCompletedAsync(id, true);
        await reloaded.ArchiveAsync(id);
        var archived = reloaded.Items.Single(x => x.Id == id);
        Program.Check(archived.InArchive(DateTimeOffset.Now) && !archived.IsOverdue(start.AddDays(2).DateTime)
            && (await restarted.CheckAsync(options, start.AddDays(1), zone)).Count == 0, "completion cancels reminders and archived history stays accessible");
        await reloaded.SetCompletedAsync(id, false);
        Program.Check(!reloaded.Items.Single(x => x.Id == id).InArchive(DateTimeOffset.Now)
            && reloaded.Items.Single(x => x.Id == id).IsOverdue(start.AddDays(1).AddHours(1).DateTime)
            && (item with { Draft = draft with { Date = null, Start = null, End = null } }).IsOverdue(start.DateTime) == false,
            "reopening clears archive status and overdue remains a calculated property");
        await reloaded.DeleteAsync(id);
        Program.Check(reloaded.Items.All(x => x.Id != id), "deleting a task removes it from all task data");
    }

    private static async Task VerifyReleaseUpgradeAsync(SqliteConnection previous, string folder, TodoItem item)
    {
        var path = Path.Combine(folder, "v2.3", "usage.db");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using (var db = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            db.Open();
            previous.BackupDatabase(db);
            using var command = db.CreateCommand();
            command.CommandText = "UPDATE TodoItems SET reminder_offset=15, last_reminder_ticks=100000, snooze_ticks=200000";
            command.ExecuteNonQuery();
        }
        var store = new UsageStore(path);
        var upgraded = (await store.ReadTodosAsync()).Single();
        Program.Check(upgraded.Id == item.Id && upgraded.Draft == (item.Draft with { ReminderOffset = 15 })
            && upgraded.LastReminderAt?.UtcTicks == 100000 && upgraded.SnoozeUntil?.UtcTicks == 200000,
            "upgrading the v2.3 schema preserves the reminder token, snooze time and task fields");
        var backup = UsageStore.ListBackups(store.Backups).Single();
        using var stage = await store.PrepareRestoreAsync(backup.FileName);
        Program.Check(backup.Kind == BackupKind.Upgrade && (await new UsageStore(stage.Database).ReadTodosAsync()).Single() == upgraded,
            "the pre-migration snapshot of v2.3 can be reopened and upgraded in isolation");
    }
}
