using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageStore
{
    private static void MigrateSeries(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        Execute(connection, """
            CREATE TABLE TodoSeries (
                id TEXT PRIMARY KEY, anchor_day INTEGER NOT NULL,
                unit INTEGER NOT NULL CHECK(unit BETWEEN 0 AND 3),
                frequency INTEGER NOT NULL CHECK(frequency BETWEEN 1 AND 999),
                weekdays INTEGER NOT NULL CHECK(weekdays BETWEEN 0 AND 127),
                until_day INTEGER CHECK(until_day >= anchor_day),
                template TEXT NOT NULL CHECK(json_valid(template))
            );
            ALTER TABLE TodoItems ADD COLUMN series_id TEXT REFERENCES TodoSeries(id);
            ALTER TABLE TodoItems ADD COLUMN occurrence_day INTEGER;
            ALTER TABLE TodoItems ADD COLUMN advanced INTEGER NOT NULL DEFAULT 0 CHECK(advanced IN (0,1));
            ALTER TABLE TodoItems ADD COLUMN skipped_ticks INTEGER;
            CREATE UNIQUE INDEX TodoOccurrence ON TodoItems(series_id, occurrence_day) WHERE series_id IS NOT NULL;
            PRAGMA user_version=7;
            """, tx);
        tx.Commit();
    }

    private static void ChangeRule(SqliteConnection db, SqliteTransaction tx, string key, TodoDraft draft, TodoRepeat? rule)
    {
        var series = rule is null ? null : Guid.NewGuid().ToString("N");
        var occurrence = draft.Date;
        if (rule is not null)
        {
            if (draft.Date is not { } anchor || !rule.Valid(anchor))
                throw new InvalidDataException("请检查重复周期和结束日期。");
            var prior = ReadTodos(db, tx, key).Single().Series;
            if (prior is not null && prior.Rule == rule && prior.Occurrence == anchor)
                anchor = prior.Anchor;
            var template = draft with { Steps = draft.Steps.Select(step => step with { Done = false }).ToArray() };
            Execute(db, """
                INSERT INTO TodoSeries(id,anchor_day,unit,frequency,weekdays,until_day,template)
                VALUES($id,$anchor,$unit,$every,$weekdays,$until,$template)
                """, tx, ("$id", series), ("$anchor", anchor.DayNumber), ("$unit", (int)rule.Unit),
                ("$every", rule.Every), ("$weekdays", rule.Weekdays), ("$until", rule.Until?.DayNumber),
                ("$template", JsonSerializer.Serialize(template)));
        }
        using var command = Create(db, """
            UPDATE TodoItems SET series_id=$series, occurrence_day=$day
                WHERE id=$key AND advanced=0 AND completed_ticks IS NULL AND skipped_ticks IS NULL
            """, ("$key", key), ("$series", series), ("$day", rule is null ? null : occurrence?.DayNumber));
        command.Transaction = tx;
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidDataException("本期已结束，请编辑最新一期。");
        PruneSeries(db, tx);
    }

    private static void PruneSeries(SqliteConnection db, SqliteTransaction tx) =>
        Execute(db, "DELETE FROM TodoSeries WHERE NOT EXISTS (SELECT 1 FROM TodoItems WHERE series_id=TodoSeries.id)", tx);

    internal Task AdvanceOverdueAsync(Guid[] ids, DateTimeOffset now, DateTime local) => WriteAsync(db =>
    {
        using var tx = db.BeginTransaction();
        foreach (var id in ids)
        {
            var item = ReadTodos(db, tx, id.ToString("N")).SingleOrDefault();
            if (item?.Series is { Advanced: false } && item.IsOverdue(local))
                AdvanceSeries(db, tx, id.ToString("N"), now, local);
        }
        tx.Commit();
    });

    private static void AdvanceSeries(SqliteConnection db, SqliteTransaction tx, string key, DateTimeOffset now, DateTime? catchUp = null)
    {
        var item = ReadTodos(db, tx, key).SingleOrDefault();
        if (item?.Series is not { Advanced: false } series)
            return;
        Execute(db, "UPDATE TodoItems SET advanced=1 WHERE id=$key", tx, ("$key", key));
        if (series.Rule.Next(series.Anchor, series.Occurrence) is not { } next)
            return;
        using var command = Create(db, "SELECT template FROM TodoSeries WHERE id=$id", ("$id", series.Id));
        command.Transaction = tx;
        var template = ReadTemplate((string)command.ExecuteScalar()!);
        // Labels can be removed independently of a series. Never recreate deleted labels.
        using var labels = Create(db, "SELECT id FROM TodoCategories UNION SELECT id FROM TodoTags");
        labels.Transaction = tx;
        var existing = new HashSet<string>();
        using (var reader = labels.ExecuteReader())
            while (reader.Read()) existing.Add(reader.GetString(0));
        var draft = template with { CategoryId = existing.Contains(template.CategoryId ?? "") ? template.CategoryId : null,
            TagIds = template.TagIds.Where(existing.Contains).ToArray() };
        // Keep missed occurrences actionable. Only the last occurrence can advance again.
        while (true)
        {
            var id = Guid.NewGuid();
            draft = draft with { Date = next };
            var missed = catchUp is { } local && new TodoItem(id, draft, now, now, null).IsOverdue(local);
            WriteTodo(db, tx, id, draft, now);
            Execute(db, "UPDATE TodoItems SET series_id=$series, occurrence_day=$day, advanced=$advanced WHERE id=$id", tx,
                ("$series", series.Id), ("$day", next.DayNumber), ("$advanced", missed), ("$id", id.ToString("N")));
            if (!missed || series.Rule.Next(series.Anchor, next) is not { } following)
                break;
            next = following;
        }
    }

    private static TodoDraft ReadTemplate(string json)
    {
        var draft = JsonSerializer.Deserialize<TodoDraft>(json);
        if (draft is not { Steps: not null, TagIds: not null, Date: not null } || draft.ValidationError() is not null)
            throw new InvalidDataException("无效的重复任务模板。");
        return draft;
    }

    internal Task SkipTodoAsync(Guid id, DateTimeOffset now) => WriteAsync(connection =>
    {
        using var tx = connection.BeginTransaction();
        var key = id.ToString("N");
        using var cmd = Create(connection, """
            UPDATE TodoItems SET skipped_ticks=$now,updated_ticks=$now,snooze_ticks=NULL
            WHERE id=$id AND series_id IS NOT NULL AND completed_ticks IS NULL AND skipped_ticks IS NULL
            """, ("$now", now.UtcTicks), ("$id", key));
        cmd.Transaction = tx;
        if (cmd.ExecuteNonQuery() == 1)
            AdvanceSeries(connection, tx, key, now);
        tx.Commit();
    });
}
