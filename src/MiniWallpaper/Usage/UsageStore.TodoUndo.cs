using System.IO;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageStore
{
    internal Task UnarchiveTodoAsync(Guid id) => WriteAsync(db =>
        Execute(db, "UPDATE TodoItems SET archived_ticks=NULL WHERE id=$id", null, ("$id", id.ToString("N"))));

    // Restore only the affected row and the successor created by this action.
    internal Task UndoTodoAsync(TodoUndo undo) => WriteAsync(db =>
    {
        using var tx = db.BeginTransaction();
        var current = ReadTodos(db, tx).ToDictionary(item => item.Id);
        foreach (var id in undo.Affected)
        {
            var actual = current.GetValueOrDefault(id);
            var expected = undo.After.GetValueOrDefault(id);
            if (actual?.UpdatedAt != expected?.UpdatedAt || actual?.LastReminderAt != expected?.LastReminderAt
                || actual?.SnoozeUntil != expected?.SnoozeUntil || actual?.Position != expected?.Position
                || actual?.ArchivedAt != expected?.ArchivedAt || actual?.Series != expected?.Series)
                throw new InvalidDataException("待办已变更，无法撤销。");
        }
        foreach (var id in undo.Affected)
        {
            var key = id.ToString("N");
            if (!undo.Before.TryGetValue(id, out var item))
            {
                Execute(db, "DELETE FROM TodoItems WHERE id=$id", tx, ("$id", key));
                continue;
            }
            if (undo.OrderOnly)
            {
                Execute(db, "UPDATE TodoItems SET sort_position=$position WHERE id=$id", tx,
                    ("$position", item.Position), ("$id", key));
                continue;
            }
            if (item.Series is { } series && undo.Template is { } template)
            {
                Execute(db, """
                    INSERT OR IGNORE INTO TodoSeries(id,anchor_day,unit,frequency,weekdays,until_day,template)
                    VALUES($id,$anchor,$unit,$every,$days,$until,$template)
                    """, tx, ("$id", series.Id), ("$anchor", series.Anchor.DayNumber), ("$unit", (int)series.Rule.Unit),
                    ("$every", series.Rule.Every), ("$days", series.Rule.Weekdays), ("$until", series.Rule.Until?.DayNumber),
                    ("$template", template));
            }
            WriteTodo(db, tx, id, item.Draft, item.CreatedAt);
            Execute(db, """
                UPDATE TodoItems SET updated_ticks=$updated,completed_ticks=$completed,archived_ticks=$archived,
                    snooze_ticks=$snooze,last_reminder_ticks=$last,series_id=$series,occurrence_day=$day,
                    advanced=$advanced,skipped_ticks=$skipped,sort_position=$position WHERE id=$id
                """, tx, ("$updated", item.UpdatedAt.UtcTicks), ("$completed", item.CompletedAt?.UtcTicks),
                ("$archived", item.ArchivedAt?.UtcTicks), ("$snooze", item.SnoozeUntil?.UtcTicks),
                ("$last", item.LastReminderAt?.UtcTicks), ("$series", item.Series?.Id),
                ("$day", item.Series?.Occurrence.DayNumber), ("$advanced", item.Series?.Advanced ?? false),
                ("$skipped", item.SkippedAt?.UtcTicks), ("$position", item.Position), ("$id", key));
        }
        PruneSeries(db, tx);
        tx.Commit();
    });
}
