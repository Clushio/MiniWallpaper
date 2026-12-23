using System.IO;
using Microsoft.Data.Sqlite;

namespace MiniWallpaper.Usage;

internal enum RecordingPreference { Off, Enabled, Paused }

internal readonly record struct UsageRecordingWindow(int Start, int End)
{
    internal bool Contains(DateTime localTime)
    {
        var minutes = localTime.Hour * 60 + localTime.Minute;
        return Start < End ? minutes >= Start && minutes < End : minutes >= Start || minutes < End;
    }
}

internal sealed record UsagePreferences(RecordingPreference Recording = RecordingPreference.Off, int IdleMinutes = 3,
    bool HotkeyEnabled = false, UsageRecordingWindow? Schedule = null);
internal sealed record UsageCategory(string Id, string Name, int ColorIndex);
internal sealed record UsageApp(string Key, string Name, string? CategoryId = null, int? IdleMinutes = null, bool Excluded = false);
internal sealed record UsageCatalog(UsagePreferences Preferences, IReadOnlyList<UsageCategory> Categories, IReadOnlyList<UsageApp> Apps, IReadOnlyList<AppLink> Links);

internal sealed partial class UsageStore(string path)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    private static readonly UsageCategory[] InitialCategories =
    [
        new("study", "学习", 0), new("work", "办公", 1),
        new("leisure", "娱乐", 2), new("communication", "沟通", 3),
    ];

    internal static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniWallpaper", "Usage", "usage.db");

    internal string PathOnDisk => path;

    internal Task<UsageCatalog> LoadAsync() => RunAsync(() =>
    {
        if (!File.Exists(path))
            return new UsageCatalog(new(), InitialCategories, [], []);

        using var connection = Open();
        var categories = new List<UsageCategory>();
        var apps = new List<UsageApp>();
        using (var command = Create(connection, "SELECT id, name, color FROM categories ORDER BY rowid"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                categories.Add(new(reader.GetString(0), reader.GetString(1), reader.GetInt32(2)));

        using (var command = Create(connection, "SELECT key, name, category_id, idle_minutes, excluded FROM apps"))
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                apps.Add(new(reader.GetString(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.GetBoolean(4)));

        using var settings = Create(connection, "SELECT recording, idle_minutes, hotkey_enabled, schedule_start, schedule_end FROM preferences WHERE id=1");
        using var values = settings.ExecuteReader();
        var preferences = values.Read() ? new UsagePreferences((RecordingPreference)values.GetInt32(0), values.GetInt32(1),
            values.GetBoolean(2), values.IsDBNull(3) || values.IsDBNull(4) ? null : new(values.GetInt32(3), values.GetInt32(4))) : new();
        return new UsageCatalog(preferences, categories, apps, ReadLinks(connection));
    });

    internal Task SavePreferencesAsync(UsagePreferences settings) => WriteAsync(connection =>
        Execute(connection, """
            INSERT INTO preferences(id, recording, idle_minutes, hotkey_enabled, schedule_start, schedule_end)
            VALUES(1, $recording, $idle, $hotkey, $start, $end)
            ON CONFLICT(id) DO UPDATE SET recording=excluded.recording, idle_minutes=excluded.idle_minutes,
                hotkey_enabled=excluded.hotkey_enabled, schedule_start=excluded.schedule_start, schedule_end=excluded.schedule_end
            """, null, ("$recording", (int)settings.Recording), ("$idle", settings.IdleMinutes),
            ("$hotkey", settings.HotkeyEnabled), ("$start", settings.Schedule?.Start), ("$end", settings.Schedule?.End)));

    internal Task SaveUsageAsync(IReadOnlyList<UsageSpan> spans, IReadOnlyList<UsageApp> apps) =>
        WriteAsync(connection =>
        {
            using var transaction = connection.BeginTransaction();
            foreach (var app in apps)
                EnsureApp(connection, transaction, app);
            using var insert = Create(connection, """
                INSERT INTO spans(id, app_key, start_ticks, end_ticks) VALUES($id, $app, $start, $end)
                ON CONFLICT(id) DO UPDATE SET end_ticks=MAX(spans.end_ticks, excluded.end_ticks)
                """);
            insert.Transaction = transaction;
            var id = insert.Parameters.Add("$id", SqliteType.Text);
            var appKey = insert.Parameters.Add("$app", SqliteType.Text);
            var start = insert.Parameters.Add("$start", SqliteType.Integer);
            var end = insert.Parameters.Add("$end", SqliteType.Integer);
            foreach (var span in spans)
            {
                id.Value = span.Id.ToString("N");
                appKey.Value = span.Application;
                start.Value = span.StartUtc.UtcTicks;
                end.Value = span.EndUtc.UtcTicks;
                insert.ExecuteNonQuery();
            }
            transaction.Commit();
        });

    internal Task<IReadOnlyList<UsageSpan>> ReadSpansAsync(UsageRange range) => ReadSpansAsync([range]);

    internal Task<IReadOnlyList<UsageSpan>> ReadSpansAsync(IReadOnlyList<UsageRange> ranges) => RunAsync<IReadOnlyList<UsageSpan>>(() =>
    {
        if (!File.Exists(path))
            return [];

        using var connection = Open();
        var windows = ranges.Select(range => (Start: range.StartUtc.UtcTicks, End: range.EndUtc.UtcTicks)).Distinct().ToArray();
        var filters = string.Join(" OR ", windows.Select((_, index) => $"(start_ticks < $end{index} AND end_ticks > $start{index})"));
        using var command = Create(connection,
            $"SELECT id, app_key, start_ticks, end_ticks FROM spans WHERE {filters} ORDER BY start_ticks");
        for (var index = 0; index < windows.Length; index++)
        {
            command.Parameters.AddWithValue($"$start{index}", windows[index].Start);
            command.Parameters.AddWithValue($"$end{index}", windows[index].End);
        }
        using var reader = command.ExecuteReader();
        var spans = new List<UsageSpan>();
        while (reader.Read())
            spans.Add(new(reader.GetString(1), new(reader.GetInt64(2), TimeSpan.Zero), new(reader.GetInt64(3), TimeSpan.Zero))
                { Id = Guid.ParseExact(reader.GetString(0), "N") });
        return spans;
    });

    internal Task SaveCategoryAsync(UsageCategory category) => WriteAsync(connection =>
        Execute(connection, """
            INSERT INTO categories(id, name, color) VALUES($id, $name, $color)
            ON CONFLICT(id) DO UPDATE SET name=excluded.name, color=excluded.color
            """, null, ("$id", category.Id), ("$name", category.Name), ("$color", category.ColorIndex)));

    internal Task<DateTimeOffset?> ReadLastActiveAsync(IReadOnlyList<string> keys) => RunAsync<DateTimeOffset?>(() =>
    {
        if (!File.Exists(path))
            return null;
        using var connection = Open();
        var parameters = keys.Select((key, index) => (Name: $"$key{index}", Value: (object?)key)).ToArray();
        using var command = Create(connection,
            $"SELECT MAX(end_ticks) FROM spans WHERE app_key IN ({string.Join(", ", parameters.Select(parameter => parameter.Name))})",
            parameters);
        return command.ExecuteScalar() is long ticks ? new DateTimeOffset(ticks, TimeSpan.Zero) : null;
    });

    internal Task DeleteCategoryAsync(string id, IReadOnlyList<string>? aliases = null) => WriteAsync(connection =>
    {
        using var transaction = connection.BeginTransaction();
        Execute(connection, "DELETE FROM categories WHERE id=$id", transaction, ("$id", id));
        if (aliases is not null)
            foreach (var key in aliases)
                Execute(connection, "UPDATE apps SET category_id=NULL WHERE key=$key", transaction, ("$key", key));
        transaction.Commit();
    });

    internal Task AssignCategoryAsync(IReadOnlyList<UsageApp> apps, string? categoryId) =>
        UpdateAppsAsync(apps, "UPDATE apps SET category_id=$value WHERE key=$key", categoryId);

    internal Task SaveAppIdleAsync(UsageApp app, int? minutes) =>
        SaveAppIdleAsync([app], minutes);

    internal Task SaveAppIdleAsync(IReadOnlyList<UsageApp> apps, int? minutes) =>
        UpdateAppsAsync(apps, "UPDATE apps SET idle_minutes=$value WHERE key=$key", minutes);

    internal Task SaveAppExclusionAsync(UsageApp app, bool excluded) =>
        SaveAppExclusionAsync([app], excluded);

    internal Task SaveAppExclusionAsync(IReadOnlyList<UsageApp> apps, bool excluded) =>
        UpdateAppsAsync(apps, "UPDATE apps SET excluded=$value WHERE key=$key", excluded);

    internal Task ClearAsync() => WriteAsync(connection =>
        Execute(connection, "DELETE FROM spans", null));

    private Task UpdateAppsAsync(IReadOnlyList<UsageApp> apps, string sql, object? value) => WriteAsync(connection =>
    {
        using var transaction = connection.BeginTransaction();
        foreach (var app in apps)
        {
            EnsureApp(connection, transaction, app);
            Execute(connection, sql, transaction, ("$key", app.Key), ("$value", value));
        }
        transaction.Commit();
    });

    private static void EnsureApp(SqliteConnection connection, SqliteTransaction transaction, UsageApp app) =>
        Execute(connection, """
            INSERT INTO apps(key, name) VALUES($key, $name)
            ON CONFLICT(key) DO UPDATE SET name=excluded.name WHERE apps.name<>excluded.name
            """,
            transaction, ("$key", app.Key), ("$name", app.Name));

    private Task WriteAsync(Action<SqliteConnection> action) => RunAsync(() =>
    {
        using var connection = Open();
        action(connection);
        return true;
    });

    private async Task<T> RunAsync<T>(Func<T> operation)
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { return await Task.Run(operation).ConfigureAwait(false); }
        finally { gate.Release(); }
    }

    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var connection = Connect(path);
        try
        {
            var version = SchemaVersion(connection);
            if (version is < 0 or > CurrentSchema)
                throw new InvalidDataException("使用时间数据库版本较新。");
            if (version is > 0 and < CurrentSchema)
                Snapshot(connection, BackupKind.Upgrade, DefaultBackups);
            Upgrade(connection, version);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private const int CurrentSchema = 8;

    private static void Upgrade(SqliteConnection connection, long version)
    {
        if (version == 0)
            CreateSchema(connection);
        if (version < 2)
            MigratePrivacy(connection);
        if (version < 3)
            MigrateTodo(connection);
        if (version < 4)
            MigrateTodoReminders(connection);
        if (version < 5)
            MigrateLabels(connection);
        if (version < 6)
            MigrateSteps(connection);
        if (version < 7)
            MigrateSeries(connection);
        if (version < 8)
            MigrateOrder(connection);
    }

    private static void MigratePrivacy(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        Execute(connection, """
            ALTER TABLE apps ADD COLUMN excluded INTEGER NOT NULL DEFAULT 0 CHECK (excluded IN (0,1));
            ALTER TABLE preferences ADD COLUMN hotkey_enabled INTEGER NOT NULL DEFAULT 0 CHECK (hotkey_enabled IN (0,1));
            ALTER TABLE preferences ADD COLUMN schedule_start INTEGER CHECK (schedule_start BETWEEN 0 AND 1439);
            ALTER TABLE preferences ADD COLUMN schedule_end INTEGER CHECK (schedule_end BETWEEN 0 AND 1439 AND schedule_end != schedule_start);
            PRAGMA user_version=2;
            """, transaction);
        transaction.Commit();
    }

    private static void CreateSchema(SqliteConnection connection)
    {
        using var transaction = connection.BeginTransaction();
        Execute(connection, """
            CREATE TABLE preferences (
                id INTEGER PRIMARY KEY CHECK (id=1),
                recording INTEGER NOT NULL CHECK (recording IN (0,1,2)),
                idle_minutes INTEGER NOT NULL CHECK (idle_minutes IN (1,3,5))
            );
            CREATE TABLE categories (
                id TEXT PRIMARY KEY, name TEXT NOT NULL UNIQUE COLLATE NOCASE, color INTEGER NOT NULL
            );
            CREATE TABLE apps (
                key TEXT PRIMARY KEY, name TEXT NOT NULL,
                category_id TEXT REFERENCES categories(id) ON DELETE SET NULL,
                idle_minutes INTEGER CHECK (idle_minutes IN (10,30))
            );
            CREATE TABLE spans (
                id TEXT PRIMARY KEY, app_key TEXT NOT NULL REFERENCES apps(key),
                start_ticks INTEGER NOT NULL, end_ticks INTEGER NOT NULL CHECK (end_ticks > start_ticks)
            );
            CREATE INDEX spans_start ON spans(start_ticks);
            PRAGMA user_version=1;
            """, transaction);
        foreach (var category in InitialCategories)
            Execute(connection, "INSERT INTO categories(id, name, color) VALUES($id, $name, $color)", transaction,
                ("$id", category.Id), ("$name", category.Name), ("$color", category.ColorIndex));
        transaction.Commit();
    }

    private static SqliteCommand Create(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command;
    }

    private static void Execute(SqliteConnection connection, string sql, SqliteTransaction? transaction,
        params (string Name, object? Value)[] parameters)
    {
        using var command = Create(connection, sql, parameters);
        command.Transaction = transaction;
        command.ExecuteNonQuery();
    }
}
