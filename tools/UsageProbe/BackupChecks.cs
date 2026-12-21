using System.IO;
using System.IO.Compression;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.UsageProbe;

internal static class BackupChecks
{
    internal static async Task RunAsync(string root)
    {
        var db = Path.Combine(root, "backup", "usage.db");
        var store = new UsageStore(db);
        var id = Guid.NewGuid();
        await store.SaveTodoAsync(id, new("测试", "", null, null, null, TodoPriority.Low), DateTimeOffset.UtcNow);
        File.WriteAllText(store.SettingsFile, """{"volume":32}""");
        BackupEntry snapshot;
        using (var connection = new SqliteConnection($"Data Source={db};Pooling=False"))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode=WAL;
                PRAGMA wal_autocheckpoint=0;
                INSERT INTO categories VALUES('backup', '备份', 2);
                INSERT INTO apps(key,name,category_id) VALUES('key','中文','backup');
                INSERT INTO spans VALUES('00000000000000000000000000000003','key',500,1500);
                BEGIN IMMEDIATE;
                UPDATE TodoItems SET title='uncommitted';
                """;
            cmd.ExecuteNonQuery();
            snapshot = await store.BackupAsync(BackupKind.Manual);
            cmd.CommandText = "ROLLBACK";
            cmd.ExecuteNonQuery();
        }
        await store.DeleteTodoAsync(id);
        await store.ClearAsync();
        File.WriteAllText(store.SettingsFile, "{}");
        var bad = Path.Combine(root, "corrupted.mwbackup");
        File.Copy(snapshot.FileName, bad);
        using (var zip = ZipFile.Open(bad, ZipArchiveMode.Update))
        {
            zip.GetEntry("settings.json")!.Delete();
            using var entry = zip.CreateEntry("settings.json").Open();
            entry.Write("{}"u8);
        }
        try { using var unexpected = await store.PrepareRestoreAsync(bad); throw new Exception("Bad digest accepted"); }
        catch (InvalidDataException) { }
        Program.Check((await store.ReadTodosAsync()).Count == 0 && File.ReadAllText(store.SettingsFile) == "{}",
            "a corrupt backup is rejected without touching the live files");
        using (var stage = await store.PrepareRestoreAsync(snapshot.FileName))
        using (var blocker = new SqliteConnection($"Data Source={db};Pooling=False"))
        {
            blocker.Open();
            using var transaction = blocker.BeginTransaction(deferred: false);
            var restore = store.RestoreAsync(stage);
            if (await Task.WhenAny(restore, Task.Delay(TimeSpan.FromSeconds(12))) != restore)
            {
                transaction.Rollback();
                await restore;
                throw new Exception("Restore was supposed to reject a busy database");
            }
            try { await restore; throw new Exception("Overwrote a locked database"); }
            catch (SqliteException) { }
            transaction.Rollback();
        }
        Program.Check((await store.ReadTodosAsync()).Count == 0 && File.ReadAllText(store.SettingsFile) == "{}",
            "the original settings and rows survive a write lock during restore");
        BackupEntry before;
        using (var stage = await store.PrepareRestoreAsync(snapshot.FileName))
            before = await store.RestoreAsync(stage);
        Program.Check((await store.ReadTodosAsync()).Single().Draft.Title == "测试" &&
            (await store.LoadAsync()).Apps.Single().CategoryId == "backup" &&
            (await store.ReadSpansAsync(new UsageRange(DateOnly.MinValue, 1, TimeZoneInfo.Utc))).Count == 1 &&
            File.ReadAllText(store.SettingsFile).Contains("32"), "backup includes committed WAL rows, tasks, settings and categories but excludes the in-flight write");
        using (var stage = await store.PrepareRestoreAsync(before.FileName))
            await store.RestoreAsync(stage);
        Program.Check((await store.ReadTodosAsync()).Count == 0 && File.ReadAllText(store.SettingsFile) == "{}",
            "a pre-restore safety copy can undo a restore");
        for (var n = 0; n < 4; n++)
            await store.BackupAsync(BackupKind.Automatic, 2);
        var backups = UsageStore.ListBackups(store.Backups);
        var latest = backups.First(entry => entry.Kind == BackupKind.Automatic);
        var options = new BackupOptions(IntervalDays: 7);
        Program.Check(!options.IsDue(backups, latest.Created.AddDays(6)) && options.IsDue(backups, latest.Created.AddDays(7))
            && !new BackupOptions().IsDue([], DateTimeOffset.Now), "an overdue schedule catches up once and disabled backups stay off");
        Program.Check(backups.Count(entry => entry.Kind == BackupKind.Automatic) == 2 && File.Exists(snapshot.FileName)
            && File.Exists(before.FileName), "automatic retention keeps manual and safety snapshots");
    }
}
