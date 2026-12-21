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
        return ReadTodos(connection);
    });

    private static List<TodoItem> ReadTodos(SqliteConnection connection, SqliteTransaction? tx = null, string? only = null)
    {
        var steps = ReadSteps(connection, tx, only);
        using var command = Create(connection, """
            SELECT TodoItems.id, title, description, scheduled_day, start_minute, end_minute, priority,
                created_ticks, updated_ticks, completed_ticks, reminder_offset, snooze_ticks, last_reminder_ticks, archived_ticks,
                category_id, (SELECT group_concat(tag_id) FROM TodoItemTags WHERE item_id=TodoItems.id),
                series_id, occurrence_day, advanced, skipped_ticks, s.anchor_day, s.unit, s.frequency, s.weekdays, s.until_day, sort_position
            FROM TodoItems LEFT JOIN TodoSeries s ON s.id=series_id WHERE $only IS NULL OR TodoItems.id=$only
            ORDER BY scheduled_day IS NULL, scheduled_day, start_minute IS NULL, start_minute, created_ticks DESC, TodoItems.id
            """, ("$only", only));
        command.Transaction = tx;
        using var reader = command.ExecuteReader();
        var items = new List<TodoItem>();
        while (reader.Read())
        {
            var draft = new TodoDraft(reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : DateOnly.FromDayNumber(reader.GetInt32(3)),
                ReadTime(reader, 4), ReadTime(reader, 5), (TodoPriority)reader.GetInt32(6))
            {
                Steps = steps.GetValueOrDefault(reader.GetString(0)) ?? [],
                CategoryId = reader.IsDBNull(14) ? null : reader.GetString(14),
                TagIds = reader.IsDBNull(15) ? [] : reader.GetString(15).Split(','),
                ReminderOffset = reader.IsDBNull(10) ? null : reader.GetInt32(10),
            };
            items.Add(new(Guid.ParseExact(reader.GetString(0), "N"), draft,
                new(reader.GetInt64(7), TimeSpan.Zero), new(reader.GetInt64(8), TimeSpan.Zero),
                ReadInstant(reader, 9))
            {
                Position = reader.IsDBNull(25) ? null : reader.GetInt64(25),
                Series = reader.IsDBNull(16) ? null : new(reader.GetString(16), DateOnly.FromDayNumber(reader.GetInt32(20)),
                    new((RepeatUnit)reader.GetInt32(21), reader.GetInt32(22), reader.GetInt32(23),
                        reader.IsDBNull(24) ? null : DateOnly.FromDayNumber(reader.GetInt32(24))),
                    DateOnly.FromDayNumber(reader.GetInt32(17)), reader.GetBoolean(18)),
                SkippedAt = ReadInstant(reader, 19),
                SnoozeUntil = ReadInstant(reader, 11),
                LastReminderAt = ReadInstant(reader, 12),
                ArchivedAt = ReadInstant(reader, 13),
            });
        }
        return items;
    }

    internal Task SaveTodoAsync(Guid id, TodoDraft draft, DateTimeOffset now,
        bool replaceSeries = false, TodoRepeat? rule = null, bool? completed = null) => WriteAsync(connection =>
    {
        using var tx = connection.BeginTransaction();
        WriteTodo(connection, tx, id, draft, now);
        if (replaceSeries)
            ChangeRule(connection, tx, id.ToString("N"), draft, rule);
        if (completed.HasValue)
            ChangeCompletion(connection, tx, id, completed.Value, now);
        else if (draft.Steps.Length > 0)
            ChangeCompletion(connection, tx, id, draft.Steps.All(step => step.Done), now, fromSteps: true);
        tx.Commit();
    });

    private static void WriteTodo(SqliteConnection connection, SqliteTransaction tx, Guid id, TodoDraft draft, DateTimeOffset now)
    {
        Execute(connection, """
            INSERT INTO TodoItems(id, title, description, scheduled_day, start_minute, end_minute, priority, created_ticks, updated_ticks, reminder_offset, category_id)
            VALUES($id, $title, $description, $day, $start, $end, $priority, $now, $now, $offset, $category)
            ON CONFLICT(id) DO UPDATE SET title=excluded.title, description=excluded.description,
                scheduled_day=excluded.scheduled_day, start_minute=excluded.start_minute,
                end_minute=excluded.end_minute, priority=excluded.priority, updated_ticks=excluded.updated_ticks,
                reminder_offset=excluded.reminder_offset, category_id=excluded.category_id,
                snooze_ticks=CASE WHEN scheduled_day IS NOT $day OR start_minute IS NOT $start OR end_minute IS NOT $end
                    OR reminder_offset IS NOT $offset THEN NULL ELSE snooze_ticks END,
                last_reminder_ticks=CASE WHEN scheduled_day IS NOT $day OR start_minute IS NOT $start OR end_minute IS NOT $end
                    OR reminder_offset IS NOT $offset THEN NULL ELSE last_reminder_ticks END
            """, tx, ("$category", draft.CategoryId), ("$id", id.ToString("N")), ("$title", draft.Title.Trim()), ("$description", draft.Description.Trim()),
            ("$day", draft.Date?.DayNumber), ("$start", Minutes(draft.Start)), ("$end", Minutes(draft.End)),
            ("$priority", (int)draft.Priority), ("$now", now.UtcTicks), ("$offset", draft.ReminderOffset));
        Execute(connection, "DELETE FROM TodoItemTags WHERE item_id=$id", tx, ("$id", id.ToString("N")));
        foreach (var tag in draft.TagIds.Distinct())
            Execute(connection, "INSERT INTO TodoItemTags(item_id,tag_id) VALUES($id,$tag)", tx,
                ("$id", id.ToString("N")), ("$tag", tag));
        Execute(connection, "DELETE FROM TodoSteps WHERE item_id=$id", tx, ("$id", id.ToString("N")));
        for (var position = 0; position < draft.Steps.Length; position++)
            Execute(connection, "INSERT INTO TodoSteps(item_id,position,title,done) VALUES($id,$position,$title,$done)", tx,
                ("$id", id.ToString("N")), ("$position", position), ("$title", draft.Steps[position].Title), ("$done", draft.Steps[position].Done));
    }

    internal Task SetTodoCompletedAsync(Guid id, bool completed, DateTimeOffset now) => WriteAsync(connection =>
    {
        using var tx = connection.BeginTransaction();
        ChangeCompletion(connection, tx, id, completed, now);
        tx.Commit();
    });

    private static void ChangeCompletion(SqliteConnection connection, SqliteTransaction tx, Guid id, bool completed, DateTimeOffset now, bool fromSteps = false)
    {
        var key = id.ToString("N");
        using var update = Create(connection, """
            UPDATE TodoItems SET completed_ticks=$completed, skipped_ticks=NULL, updated_ticks=$now, snooze_ticks=NULL, archived_ticks=NULL
            WHERE id=$id AND (NOT $fromSteps OR skipped_ticks IS NULL) AND ((completed_ticks IS NULL AND skipped_ticks IS NULL) != ($completed IS NULL))
            """, ("$fromSteps", fromSteps), ("$id", key), ("$completed", completed ? now.UtcTicks : null), ("$now", now.UtcTicks));
        update.Transaction = tx;
        if (update.ExecuteNonQuery() == 0)
            return;
        if (completed)
        {
            Execute(connection, "UPDATE TodoSteps SET done=1 WHERE item_id=$id", tx, ("$id", key));
            AdvanceSeries(connection, tx, key, now);
        }
        else
            Execute(connection, """
                UPDATE TodoSteps SET done=0 WHERE item_id=$id
                    AND position=(SELECT MAX(position) FROM TodoSteps WHERE item_id=$id)
                    AND NOT EXISTS(SELECT 1 FROM TodoSteps WHERE item_id=$id AND done=0)
                """, tx, ("$id", key));
    }

    private static int? Minutes(TimeOnly? time) => time is { } value ? value.Hour * 60 + value.Minute : null;

    private static TimeOnly? ReadTime(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(reader.GetInt32(column)));

    private static DateTimeOffset? ReadInstant(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : new(reader.GetInt64(column), TimeSpan.Zero);

    internal Task DeleteTodoAsync(Guid id, TodoUndo? undo = null) => WriteAsync(connection =>
    {
        using var tx = connection.BeginTransaction();
        if (undo?.Before.GetValueOrDefault(id)?.Series is { } series)
        {
            using var command = Create(connection, "SELECT template FROM TodoSeries WHERE id=$id", ("$id", series.Id));
            command.Transaction = tx;
            undo.Template = command.ExecuteScalar() as string;
        }
        Execute(connection, "DELETE FROM TodoItems WHERE id=$id", tx, ("$id", id.ToString("N")));
        PruneSeries(connection, tx);
        tx.Commit();
    });

    internal Task ArchiveTodoAsync(Guid id, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, "UPDATE TodoItems SET archived_ticks=$now WHERE id=$id AND completed_ticks IS NOT NULL", null,
            ("$id", id.ToString("N")), ("$now", now.UtcTicks)));

    internal Task RescheduleTodoAsync(Guid id, DateOnly date, TimeOnly? start, TimeOnly? end, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, """
            UPDATE TodoItems SET scheduled_day=$day, start_minute=$start, end_minute=$end, updated_ticks=$now,
                snooze_ticks=NULL, last_reminder_ticks=NULL
            WHERE id=$id AND skipped_ticks IS NULL AND completed_ticks IS NULL AND
                (scheduled_day IS NOT $day OR start_minute IS NOT $start OR end_minute IS NOT $end)
            """, null, ("$id", id.ToString("N")), ("$day", date.DayNumber), ("$start", Minutes(start)), ("$end", Minutes(end)), ("$now", now.UtcTicks)));

    internal Task SnoozeTodoAsync(Guid id, DateTimeOffset until, long notification) => WriteAsync(connection =>
        Execute(connection, """
            UPDATE TodoItems SET snooze_ticks=$until
            WHERE id=$id AND skipped_ticks IS NULL AND completed_ticks IS NULL AND last_reminder_ticks=$notification AND snooze_ticks IS NULL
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
                    WHERE id=$id AND skipped_ticks IS NULL AND completed_ticks IS NULL AND updated_ticks=$updated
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
