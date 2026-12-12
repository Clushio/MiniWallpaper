using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageStore
{
    private static void MigrateSteps(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        Execute(connection, """
            CREATE TABLE TodoSteps (
                item_id TEXT NOT NULL REFERENCES TodoItems(id) ON DELETE CASCADE,
                position INTEGER NOT NULL, title TEXT NOT NULL CHECK(length(trim(title))>0),
                done INTEGER NOT NULL CHECK(done IN (0,1)),
                PRIMARY KEY(item_id, position)
            );
            PRAGMA user_version=6;
            """, tx);
        tx.Commit();
    }

    private static Dictionary<string, TodoStep[]> ReadSteps(SqliteConnection connection, SqliteTransaction? tx, string? only)
    {
        using var command = Create(connection, """
            SELECT item_id,title,done FROM TodoSteps WHERE $id IS NULL OR item_id=$id ORDER BY item_id,position
            """, ("$id", only));
        command.Transaction = tx;
        using var reader = command.ExecuteReader();
        var rows = new Dictionary<string, List<TodoStep>>();
        while (reader.Read())
        {
            var key = reader.GetString(0);
            if (!rows.TryGetValue(key, out var list))
                rows[key] = list = [];
            list.Add(new(reader.GetString(1), reader.GetBoolean(2)));
        }
        return rows.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray());
    }
}
