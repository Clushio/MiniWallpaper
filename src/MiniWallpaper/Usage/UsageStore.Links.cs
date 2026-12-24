using Microsoft.Data.Sqlite;

namespace MiniWallpaper.Usage;

internal enum LinkKind { Suggestion, Automatic, Manual, Separate }
internal sealed record AppLink(string Source, string Target, LinkKind Kind);

internal sealed partial class UsageStore
{
    // Optional metadata, so v2.5 can still open the same database. Never rewrite spans.
    private static List<AppLink> ReadLinks(SqliteConnection db)
    {
        List<AppLink> links = [];
        using var check = Create(db, "SELECT 1 FROM sqlite_master WHERE type='table' AND name='app_links'");
        if (check.ExecuteScalar() is null) return links;
        using var command = Create(db, "SELECT source, target, kind FROM app_links");
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            var link = new AppLink(rows.GetString(0), rows.GetString(1), (LinkKind)rows.GetInt32(2));
            if (Enum.IsDefined(link.Kind) && (link.Kind == LinkKind.Separate) == (link.Source == link.Target))
                links.Add(link);
        }
        return links;
    }

    internal Task SaveLinkAsync(AppLink link, UsageApp source, UsageApp target) => WriteAsync(db =>
    {
        using var transaction = db.BeginTransaction();
        EnsureApp(db, transaction, source);
        EnsureApp(db, transaction, target);
        Execute(db, """
            CREATE TABLE IF NOT EXISTS app_links (
                source TEXT PRIMARY KEY REFERENCES apps(key), target TEXT NOT NULL REFERENCES apps(key),
                kind INTEGER NOT NULL CHECK(kind BETWEEN 0 AND 3)
            );
            INSERT INTO app_links(source, target, kind) VALUES($source, $target, $kind)
            ON CONFLICT(source) DO UPDATE SET target=excluded.target, kind=excluded.kind
            """, transaction, ("$source", link.Source), ("$target", link.Target), ("$kind", (int)link.Kind));
        transaction.Commit();
    });
}
