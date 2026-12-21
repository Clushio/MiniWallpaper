using System.IO;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageStore
{
    private static void MigrateLabels(SqliteConnection connection)
    {
        using var tx = connection.BeginTransaction();
        Execute(connection, """
            CREATE TABLE TodoCategories (
                id TEXT PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE,
                color INTEGER NOT NULL CHECK(color BETWEEN 0 AND 7)
            );
            ALTER TABLE TodoItems ADD COLUMN category_id TEXT REFERENCES TodoCategories(id) ON DELETE SET NULL;
            CREATE TABLE TodoTags (id TEXT PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE);
            CREATE TABLE TodoItemTags (
                item_id TEXT NOT NULL REFERENCES TodoItems(id) ON DELETE CASCADE,
                tag_id TEXT NOT NULL REFERENCES TodoTags(id) ON DELETE CASCADE,
                PRIMARY KEY(item_id, tag_id)
            );
            PRAGMA user_version=5;
            """, tx);
        tx.Commit();
    }

    internal Task<TodoLabel[]> ReadLabelsAsync() => RunAsync<TodoLabel[]>(() =>
    {
        if (!System.IO.File.Exists(PathOnDisk))
            return [];
        using var connection = Open();
        using var cmd = Create(connection, """
            SELECT id, name, color FROM TodoCategories UNION ALL SELECT id, name, NULL FROM TodoTags ORDER BY name
            """);
        using var rows = cmd.ExecuteReader();
        var labels = new List<TodoLabel>();
        while (rows.Read())
            labels.Add(new(rows.GetString(0), rows.GetString(1), rows.IsDBNull(2) ? null : rows.GetInt32(2)));
        return labels.ToArray();
    });

    internal Task SaveLabelAsync(TodoLabel label) => WriteAsync(connection =>
    {
        var name = label.Name.Trim();
        if (name.Length is 0 or > 45)
            throw new InvalidDataException("请输入有效名称。");
        if (label.Color is { } color)
            Execute(connection, """
                INSERT INTO TodoCategories(id,name,color) VALUES ($id,$name,$color)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name, color=excluded.color
                """, null, ("$id", label.Id), ("$name", name), ("$color", color));
        else
            Execute(connection, """
                INSERT INTO TodoTags(id,name) VALUES ($id,$name)
                ON CONFLICT(id) DO UPDATE SET name=excluded.name
                """, null, ("$id", label.Id), ("$name", name));
    });

    internal Task DeleteLabelAsync(TodoLabel label) => WriteAsync(connection =>
        Execute(connection, label.IsTag ? "DELETE FROM TodoTags WHERE id=$id" : "DELETE FROM TodoCategories WHERE id=$id",
            null, ("$id", label.Id)));
}
