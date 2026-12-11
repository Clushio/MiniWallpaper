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
                created_ticks, updated_ticks, completed_ticks
            FROM TodoItems
            ORDER BY scheduled_day IS NULL, scheduled_day, start_minute IS NULL, start_minute, created_ticks DESC, id
            """);
        using var reader = command.ExecuteReader();
        var items = new List<TodoItem>();
        while (reader.Read())
        {
            var draft = new TodoDraft(reader.GetString(1), reader.GetString(2),
                reader.IsDBNull(3) ? null : DateOnly.FromDayNumber(reader.GetInt32(3)),
                ReadTime(reader, 4), ReadTime(reader, 5), (TodoPriority)reader.GetInt32(6));
            items.Add(new(Guid.ParseExact(reader.GetString(0), "N"), draft,
                new(reader.GetInt64(7), TimeSpan.Zero), new(reader.GetInt64(8), TimeSpan.Zero),
                reader.IsDBNull(9) ? null : new(reader.GetInt64(9), TimeSpan.Zero)));
        }
        return items;
    });

    internal Task SaveTodoAsync(Guid id, TodoDraft draft, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, """
            INSERT INTO TodoItems(id, title, description, scheduled_day, start_minute, end_minute, priority, created_ticks, updated_ticks)
            VALUES($id, $title, $description, $day, $start, $end, $priority, $now, $now)
            ON CONFLICT(id) DO UPDATE SET title=excluded.title, description=excluded.description,
                scheduled_day=excluded.scheduled_day, start_minute=excluded.start_minute,
                end_minute=excluded.end_minute, priority=excluded.priority, updated_ticks=excluded.updated_ticks
            """, null, ("$id", id.ToString("N")), ("$title", draft.Title.Trim()), ("$description", draft.Description.Trim()),
            ("$day", draft.Date?.DayNumber), ("$start", Minutes(draft.Start)), ("$end", Minutes(draft.End)),
            ("$priority", (int)draft.Priority), ("$now", now.UtcTicks)));

    internal Task SetTodoCompletedAsync(Guid id, bool completed, DateTimeOffset now) => WriteAsync(connection =>
        Execute(connection, """
            UPDATE TodoItems SET completed_ticks=$completed, updated_ticks=$now
            WHERE id=$id AND ((completed_ticks IS NULL) != ($completed IS NULL))
            """, null, ("$id", id.ToString("N")), ("$completed", completed ? now.UtcTicks : null), ("$now", now.UtcTicks)));

    private static int? Minutes(TimeOnly? time) => time is { } value ? value.Hour * 60 + value.Minute : null;

    private static TimeOnly? ReadTime(SqliteDataReader reader, int column) =>
        reader.IsDBNull(column) ? null : TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(reader.GetInt32(column)));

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
