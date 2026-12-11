using System.IO;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageStore
{
    internal Task<IReadOnlyList<TodoItem>> ReadTodosAsync() => RunAsync<IReadOnlyList<TodoItem>>(() =>
    {
        if (!File.Exists(PathOnDisk))
            return [];

        using var connection = Open();
        using var command = Create(connection, """
            SELECT id, title, description, scheduled_day, start_minute, end_minute, priority,
                created_ticks, updated_ticks, completed_ticks, reminder_offset, snooze_ticks, last_reminder_ticks, archived_ticks
            FROM TodoItems
            ORDER BY scheduled_day IS NULL, scheduled_day, start_minute IS NULL, start_minute, created_ticks DESC, id
            """);
        using var reader = command.ExecuteReader();
        var items = new List<TodoItem>();
        while (reader.Read())
        {
            var draft = new TodoDraft(reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : DateOnly.FromDayNumber(reader.GetInt32(3)),
                ReadTime(reader, 4), ReadTime(reader, 5), (TodoPriority)reader.GetInt32(6))
            {
                ReminderOffset = reader.IsDBNull(10) ? null : reader.GetInt32(10),
            };
            items.Add(new(Guid.ParseExact(reader.GetString(0), "N"), draft,
                new(reader.GetInt64(7), TimeSpan.Zero), new(reader.GetInt64(8), TimeSpan.Zero),
                ReadInstant(reader, 9))
            {
                SnoozeUntil = ReadInstant(reader, 11),
                LastReminderAt = ReadInstant(reader, 12),
                ArchivedAt = ReadInstant(reader, 13),
            });
        }
        return items;
    });

    internal Task SaveTodoAsync(Guid id, TodoDraft draft, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, """
            INSERT INTO TodoItems(id, title, description, scheduled_day, start_minute, end_minute, priority, created_ticks, updated_ticks, reminder_offset)
            VALUES($id, $title, $description, $day, $start, $end, $priority, $now, $now, $offset)
            ON CONFLICT(id) DO UPDATE SET title=excluded.title, description=excluded.description,
                scheduled_day=excluded.scheduled_day, start_minute=excluded.start_minute,
                end_minute=excluded.end_minute, priority=excluded.priority, updated_ticks=excluded.updated_ticks,
                reminder_offset=excluded.reminder_offset,
                snooze_ticks=CASE WHEN scheduled_day IS NOT $day OR start_minute IS NOT $start OR end_minute IS NOT $end
                    OR reminder_offset IS NOT $offset THEN NULL ELSE snooze_ticks END,
                last_reminder_ticks=CASE WHEN scheduled_day IS NOT $day OR start_minute IS NOT $start OR end_minute IS NOT $end
                    OR reminder_offset IS NOT $offset THEN NULL ELSE last_reminder_ticks END
            """, null, ("$id", id.ToString("N")), ("$title", draft.Title.Trim()), ("$description", draft.Description.Trim()),
            ("$day", draft.Date?.DayNumber), ("$start", Minutes(draft.Start)), ("$end", Minutes(draft.End)),
            ("$priority", (int)draft.Priority), ("$now", now.UtcTicks), ("$offset", draft.ReminderOffset)));

    internal Task SetTodoCompletedAsync(Guid id, bool completed, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, """
            UPDATE TodoItems SET completed_ticks=$completed, updated_ticks=$now, snooze_ticks=NULL, archived_ticks=NULL
            WHERE id=$id AND ((completed_ticks IS NULL) != ($completed IS NULL))
            """, null, ("$id", id.ToString("N")), ("$completed", completed ? now.UtcTicks : null), ("$now", now.UtcTicks)));

    private static int? Minutes(TimeOnly? time) => time is { } value ? value.Hour * 60 + value.Minute : null;

    private static TimeOnly? ReadTime(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(reader.GetInt32(column)));

    private static DateTimeOffset? ReadInstant(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : new(reader.GetInt64(column), TimeSpan.Zero);

    internal Task DeleteTodoAsync(Guid id) => WriteAsync(connection =>
        Execute(connection, "DELETE FROM TodoItems WHERE id=$id", null, ("$id", id.ToString("N"))));

    internal Task ArchiveTodoAsync(Guid id, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, "UPDATE TodoItems SET archived_ticks=$now WHERE id=$id AND completed_ticks IS NOT NULL", null,
            ("$id", id.ToString("N")), ("$now", now.UtcTicks)));

    internal Task RescheduleTodoAsync(Guid id, DateOnly date, TimeOnly? start, TimeOnly? end, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, """
            UPDATE TodoItems SET scheduled_day=$day, start_minute=$start, end_minute=$end, updated_ticks=$now,
                snooze_ticks=NULL, last_reminder_ticks=NULL
            WHERE id=$id AND completed_ticks IS NULL AND
                (scheduled_day IS NOT $day OR start_minute IS NOT $start OR end_minute IS NOT $end)
            """, null, ("$id", id.ToString("N")), ("$day", date.DayNumber), ("$start", Minutes(start)), ("$end", Minutes(end)), ("$now", now.UtcTicks)));

    internal Task SnoozeTodoAsync(Guid id, DateTimeOffset until, long notification) => WriteAsync(connection =>
        Execute(connection, """
            UPDATE TodoItems SET snooze_ticks=$until
            WHERE id=$id AND completed_ticks IS NULL AND last_reminder_ticks=$notification AND snooze_ticks IS NULL
            """, null, ("$id", id.ToString("N")), ("$until", until.UtcTicks), ("$notification", notification)));

    internal async Task<IReadOnlyList<Guid>> ClaimTodoRemindersAsync(IReadOnlyList<TodoItem> candidates, DateTimeOffset now)
    {
        var claimed = new List<Guid>();
        await WriteAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var item in candidates)
            {
                using var command = Create(connection, """
                    UPDATE TodoItems SET last_reminder_ticks=$now, snooze_ticks=NULL
                    WHERE id=$id AND completed_ticks IS NULL AND updated_ticks=$updated
                        AND last_reminder_ticks IS $last AND snooze_ticks IS $snooze
                    """, ("$id", item.Id.ToString("N")), ("$now", now.UtcTicks), ("$updated", item.UpdatedAt.UtcTicks),
                    ("$last", item.LastReminderAt?.UtcTicks), ("$snooze", item.SnoozeUntil?.UtcTicks));
                command.Transaction = transaction;
                if (command.ExecuteNonQuery() > 0)
                    claimed.Add(item.Id);
            }
            transaction.Commit();
        }).ConfigureAwait(false);
        return claimed;
    }

    private static void MigrateTodoReminders(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        Execute(connection, """
            ALTER TABLE TodoItems ADD COLUMN reminder_offset INTEGER CHECK (reminder_offset IN (-1,5,10,15,30));
            ALTER TABLE TodoItems ADD COLUMN snooze_ticks INTEGER;
            ALTER TABLE TodoItems ADD COLUMN last_reminder_ticks INTEGER;
            ALTER TABLE TodoItems ADD COLUMN archived_ticks INTEGER;
            PRAGMA user_version=4;
            """, transaction);
        transaction.Commit();
    }

    private static void MigrateTodo(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        Execute(connection, """
            CREATE TABLE TodoItems (
                id TEXT NOT NULL PRIMARY KEY,
                title TEXT NOT NULL CHECK (length(trim(title)) > 0),
                description TEXT NOT NULL,
                scheduled_day INTEGER CHECK (scheduled_day BETWEEN 0 AND 3652058),
                start_minute INTEGER CHECK (start_minute BETWEEN 0 AND 1439),
                end_minute INTEGER CHECK (end_minute BETWEEN 0 AND 1439),
                priority INTEGER NOT NULL CHECK (priority IN (0,1,2)),
                created_ticks INTEGER NOT NULL,
                updated_ticks INTEGER NOT NULL,
                completed_ticks INTEGER,
                CHECK ((start_minute IS NULL AND end_minute IS NULL)
                    OR (scheduled_day IS NOT NULL AND start_minute IS NOT NULL AND end_minute IS NOT NULL AND end_minute > start_minute))
            );
            PRAGMA user_version=3;
            """, transaction);
        transaction.Commit();
    }
}
