using System.IO;
using Microsoft.Data.Sqlite;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.UsageProbe;

internal static class TodoChecks
{
    internal static async Task RunAsync(string file)
    {
        var store = new UsageStore(file);
        var todo = new TodoService(store);
        await todo.LoadAsync();
        Program.Check(todo.Items.Count == 0 && !File.Exists(file), "opening an empty task list has no database side effects");

        var day = new DateOnly(2026, 12, 11);
        var next = day.AddDays(1);
        var app = new UsageApp("exe:test", "Test", "work");
        var start = new DateTimeOffset(2026, 12, 11, 8, 0, 0, TimeSpan.Zero);
        var span = new UsageSpan(app.Key, start, start.AddMinutes(7)) { Id = Guid.NewGuid() };
        var preferences = new UsagePreferences(RecordingPreference.Paused, 5, true);
        await store.SavePreferencesAsync(preferences);
        await store.SaveUsageAsync([span], [app]);
        await store.AssignCategoryAsync([app], "work");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE TodoSteps; DROP TABLE TodoItemTags; DROP TABLE TodoCategories; DROP TABLE TodoTags; DROP TABLE TodoItems; DROP TABLE TodoSeries; PRAGMA user_version=2;";
            command.ExecuteNonQuery();
        }
        await todo.LoadAsync();
        var range = new UsageRange(day, 1, TimeZoneInfo.Utc);
        Program.Check((await store.ReadSpansAsync(range)).SequenceEqual([span])
            && (await store.LoadAsync()) is { Apps: var apps, Preferences: var saved }
            && apps.Single().CategoryId == "work" && saved == preferences,
            "migrating v2.2 adds tasks without changing activity, classification or preferences");

        var unscheduled = new TodoDraft(" Read ", "", null, null, null, TodoPriority.Low);
        var scheduled = new TodoDraft("Review", "Bring the notes", day, new(9, 15), new(10, 45), TodoPriority.High);
        Program.Check((unscheduled with { Title = " " }).ValidationError() is not null
            && (scheduled with { Date = null }).ValidationError() is not null
            && (scheduled with { End = null }).ValidationError() is not null
            && (scheduled with { Start = new(23, 30), End = new(0, 30) }).ValidationError() is not null,
            "task validation rejects blank titles, incomplete times and overnight periods");

        var alpha = Guid.NewGuid();
        var beta = Guid.NewGuid();
        var gamma = Guid.NewGuid();
        var notified = 0;
        todo.Changed += () => notified++;
        await todo.SaveAsync(alpha, unscheduled);
        await todo.SaveAsync(beta, scheduled with { Start = null, End = null });
        await todo.SaveAsync(gamma, scheduled);
        Program.Check(todo.PendingCounts(day, 2).GetValueOrDefault(day) == 2 && todo.Items.Single(item => item.Id == alpha).Draft.Title == "Read"
            && todo.On(day).Select(item => item.Id).SequenceEqual([gamma, beta]) && notified == 3,
            "date-only and timed tasks count once, sort by time and notify after persistence");
        await todo.SaveAsync(gamma, scheduled with { Date = next });
        Program.Check(todo.PendingCounts(day, 2).GetValueOrDefault(day) == 1
            && todo.PendingCounts(day, 2).GetValueOrDefault(next) == 1,
            "rescheduling moves an incomplete task between dates");
        await todo.SetCompletedAsync(beta, true);
        var completed = todo.On(day).Single().CompletedAt;
        await todo.SetCompletedAsync(beta, true);
        Program.Check(completed is not null && !todo.PendingCounts(day, 2).ContainsKey(day) && todo.On(day).Single().CompletedAt == completed,
            "completion hides the marker and retains the original completion time on retry");

        var reopened = new TodoService(new UsageStore(file));
        await reopened.LoadAsync();
        Program.Check(reopened.Items.Count == 3 && reopened.On(day).Single().CompletedAt == completed
            && reopened.On(next).Single().Draft == (scheduled with { Date = next }),
            "tasks, local dates, times, priority and completion history persist across restart");
        await reopened.SetCompletedAsync(beta, false);
        await store.ClearAsync();
        Program.Check(reopened.PendingCounts(day, 2).GetValueOrDefault(day) == 1
            && reopened.On(day).Single().CompletedAt is null && (await store.ReadTodosAsync()).Count == 3,
            "restoring a task restores its marker and clearing usage history preserves tasks");
    }
}
