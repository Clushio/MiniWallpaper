using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MiniWallpaper.Usage;

internal enum BackupKind { Manual, Automatic, Upgrade, BeforeRestore }

internal sealed record BackupOptions(string? Directory = null, int IntervalDays = 0, int Retain = 7)
{
    internal bool IsDue(IEnumerable<BackupEntry> entries, DateTimeOffset now) => IntervalDays > 0 &&
        !entries.Any(entry => entry.Kind == BackupKind.Automatic && entry.Created > now.AddDays(-IntervalDays));

    internal BackupOptions Validated() => this with
    {
        Directory = Path.IsPathFullyQualified(Directory ?? "") ? Directory : null,
        IntervalDays = IntervalDays is 1 or 7 or 30 ? IntervalDays : 0,
        Retain = Math.Clamp(Retain, 1, 100),
    };
}

internal sealed record BackupEntry(string FileName, DateTimeOffset Created, BackupKind Kind);

internal sealed partial class UsageStore
{
    private sealed record Manifest(int Format, long Schema, BackupKind Kind, DateTimeOffset Created, string Database, string Settings);
    private string DataDirectory => Path.GetDirectoryName(PathOnDisk)!;
    internal string SettingsFile { get; set; } = path + ".settings.json";
    internal string DefaultBackups => Path.Combine(DataDirectory, "Backups");
    internal string? BackupDirectory { get; set; }
    internal string Backups => BackupDirectory ?? DefaultBackups;

    private static SqliteConnection Connect(string file)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file, ForeignKeys = true, Pooling = false, DefaultTimeout = 3,
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch { connection.Dispose(); throw; }
    }

    private static long SchemaVersion(SqliteConnection connection)
    {
        using var command = Create(connection, "PRAGMA user_version");
        return (long)command.ExecuteScalar()!;
    }

    internal Task<BackupEntry> BackupAsync(BackupKind kind, int retain = 7) => RunAsync(() =>
    {
        using var connection = Open();
        var directory = Backups;
        var result = Snapshot(connection, kind, directory);
        if (kind == BackupKind.Automatic)
        {
            foreach (var older in ListBackups(directory).Where(b => b.Kind == BackupKind.Automatic)
                .Skip(Math.Clamp(retain, 1, 100)))
                File.Delete(older.FileName);
        }
        return result;
    });

    private BackupEntry Snapshot(SqliteConnection connection, BackupKind kind, string directory)
    {
        Directory.CreateDirectory(directory);
        var now = DateTimeOffset.UtcNow;
        var name = $"MiniWallpaper-{kind}-{now:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}.mwbackup";
        var destination = Path.Combine(directory, name);
        var temp = destination + ".tmp";
        var db = Path.Combine(DataDirectory, $".snapshot-{Guid.NewGuid():N}.db");
        try
        {
            using (var copy = Connect(db))
            {
                connection.BackupDatabase(copy);
                Execute(copy, "PRAGMA journal_mode=DELETE", null);
                CheckIntegrity(copy);
            }
            var settings = File.Exists(SettingsFile) ? File.ReadAllBytes(SettingsFile) : "{}"u8.ToArray();
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    zip.CreateEntryFromFile(db, "usage.db", CompressionLevel.Fastest);
                    using (var entry = zip.CreateEntry("settings.json").Open())
                        entry.Write(settings);
                    using var info = zip.CreateEntry("manifest.json").Open();
                    JsonSerializer.Serialize(info, new Manifest(1, SchemaVersion(connection), kind, now,
                        Digest(db), Convert.ToHexString(SHA256.HashData(settings))));
                }
                file.Flush(true);
            }
            File.Move(temp, destination);
            return new(destination, now, kind);
        }
        finally
        {
            File.Delete(temp);
            DeleteStage(db);
        }
    }

    private static void DeleteStage(string db)
    {
        foreach (var suffix in new[] { "", "-shm", "-wal", "-journal" })
            File.Delete(db + suffix);
    }

    private static string Digest(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static Manifest ReadManifest(ZipArchive zip)
    {
        var entry = zip.GetEntry("manifest.json");
        if (entry is null || entry.Length > 8192 || zip.Entries.Count != 3)
            throw new InvalidDataException("无法识别备份格式。");
        using var input = entry.Open();
        return JsonSerializer.Deserialize<Manifest>(input) is { Format: 1, Schema: >= 1 and <= CurrentSchema } info
            ? info : throw new InvalidDataException("备份版本不受支持。");
    }

    internal static IReadOnlyList<BackupEntry> ListBackups(string directory)
    {
        if (!Directory.Exists(directory))
            return [];
        var results = new List<BackupEntry>();
        foreach (var file in Directory.EnumerateFiles(directory, "MiniWallpaper-*.mwbackup"))
        {
            try
            {
                using var zip = ZipFile.OpenRead(file);
                var info = ReadManifest(zip);
                var prefix = $"MiniWallpaper-{info.Kind}-{info.Created:yyyyMMdd-HHmmss-fffffff}-";
                var stem = Path.GetFileNameWithoutExtension(file);
                if (stem.StartsWith(prefix, StringComparison.Ordinal) && Guid.TryParseExact(stem[prefix.Length..], "N", out _))
                    results.Add(new(file, info.Created, info.Kind));
            }
            catch (Exception e) when (e is InvalidDataException or IOException or JsonException or UnauthorizedAccessException) { }
        }
        return results.OrderByDescending(b => b.Created).ToArray();
    }

    private static void CheckIntegrity(SqliteConnection db)
    {
        using var check = Create(db, "PRAGMA integrity_check");
        using var foreign = Create(db, "PRAGMA foreign_key_check");
        if (check.ExecuteScalar() as string != "ok" || foreign.ExecuteScalar() is not null)
            throw new InvalidDataException("数据库完整性校验失败。");
    }

    // Validate and migrate an isolated copy. Never open a backup as the live database.
    internal async Task<RestoreStage> PrepareRestoreAsync(string file, Action<string>? validateSettings = null)
    {
        Directory.CreateDirectory(DataDirectory);
        var stage = new RestoreStage(Path.Combine(DataDirectory, $".restore-{Guid.NewGuid():N}.db"),
            SettingsFile + $".{Guid.NewGuid():N}.tmp");
        try
        {
            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(file);
                var manifest = ReadManifest(zip);
                var db = zip.GetEntry("usage.db");
                var config = zip.GetEntry("settings.json");
                if (db is null || config is null || config.Length > 8 * 1024 * 1024)
                    throw new InvalidDataException("备份文件不完整。");
                Directory.CreateDirectory(Path.GetDirectoryName(stage.Settings)!);
                db.ExtractToFile(stage.Database);
                config.ExtractToFile(stage.Settings);
                if (Digest(stage.Database) != manifest.Database || Digest(stage.Settings) != manifest.Settings)
                    throw new InvalidDataException("备份校验码不匹配。");
                using var document = JsonDocument.Parse(File.ReadAllBytes(stage.Settings));
                if (document.RootElement.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("备份中的设置无效。");
                validateSettings?.Invoke(stage.Settings);
                using var source = Connect(stage.Database);
                if (SchemaVersion(source) != manifest.Schema)
                    throw new InvalidDataException("备份数据库版本不匹配。");
                CheckIntegrity(source);
                Upgrade(source, manifest.Schema);
                CheckIntegrity(source);
                using var templates = Create(source, "SELECT template FROM TodoSeries");
                using (var rows = templates.ExecuteReader())
                    while (rows.Read())
                        ReadTemplate(rows.GetString(0));
                using var spans = Create(source, "SELECT id,app_key,start_ticks,end_ticks FROM spans LIMIT 0");
                spans.ExecuteNonQuery();
            }).ConfigureAwait(false);
            var staged = new UsageStore(stage.Database);
            await staged.LoadAsync().ConfigureAwait(false);
            await staged.ReadLabelsAsync().ConfigureAwait(false);
            var tasks = await staged.ReadTodosAsync().ConfigureAwait(false);
            if (tasks.Any(task => task.Draft.ValidationError() is not null))
                throw new InvalidDataException("待办数据无效。");
            return stage;
        }
        catch
        {
            stage.Dispose();
            throw;
        }
    }

    internal sealed class RestoreStage(string database, string settings) : IDisposable
    {
        internal string Database => database;
        internal string Settings => settings;
        public void Dispose()
        {
            DeleteStage(database);
            File.Delete(settings);
        }
    }

    // Run only after the sampler, reminder service and outstanding edits have stopped.
    internal Task<BackupEntry> RestoreAsync(RestoreStage stage) => RunAsync(() =>
    {
        using var source = Connect(stage.Database);
        CheckIntegrity(source);
        if (SchemaVersion(source) != CurrentSchema)
            throw new InvalidDataException("数据库版本无效。");
        using var live = Open();
        var safety = Snapshot(live, BackupKind.BeforeRestore, DefaultBackups);
        var rollback = stage.Settings + ".previous";
        var hadSettings = File.Exists(SettingsFile);
        if (hadSettings)
            File.Replace(stage.Settings, SettingsFile, rollback);
        else
            File.Move(stage.Settings, SettingsFile);
        try
        {
            // SQLite owns the destination transaction, including any WAL and rollback on failure.
            source.BackupDatabase(live);
        }
        catch
        {
            if (hadSettings)
                File.Move(rollback, SettingsFile, overwrite: true);
            else
                File.Delete(SettingsFile);
            throw;
        }
        try { File.Delete(rollback); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return safety;
    });
}
