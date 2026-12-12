using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageStore
{
    private static void MigrateOrder(SqliteConnection db)
    {
        using var tx = db.BeginTransaction();
        Execute(db, """
            ALTER TABLE TodoItems ADD COLUMN sort_position INTEGER;
            PRAGMA user_version=8;
            """, tx);
        tx.Commit();
    }

    internal Task MoveTodoAsync(Guid moving, Guid target, bool after) => WriteAsync(db =>
    {
        if (moving == target)
            return;
        using var tx = db.BeginTransaction();
        var ordered = TodoQuery.Sort(ReadTodos(db, tx), TodoSort.Manual).ToList();
        var item = ordered.FirstOrDefault(row => row.Id == moving);
        if (item is null)
            return;
        ordered.Remove(item);
        var index = ordered.FindIndex(row => row.Id == target);
        if (index < 0)
            return;
        ordered.Insert(index + (after ? 1 : 0), item);
        using var command = Create(db, "UPDATE TodoItems SET sort_position=$position WHERE id=$id");
        command.Transaction = tx;
        var key = command.Parameters.Add("$id", SqliteType.Text);
        var rank = command.Parameters.Add("$position", SqliteType.Integer);
        for (var i = 0; i < ordered.Count; i++)
        {
            if (ordered[i].Position == i)
                continue;
            key.Value = ordered[i].Id.ToString("N");
            rank.Value = i;
            command.ExecuteNonQuery();
        }
        tx.Commit();
    });
}
