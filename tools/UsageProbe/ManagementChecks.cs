using System.IO;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.UsageProbe;

internal static class ManagementChecks
{
    internal static async Task RunAsync(string directory)
    {
        var path = Path.Combine(directory, "management.db");
        var db = new UsageStore(path);
        var tasks = new TodoService(db);
        var date = new DateOnly(2027, 1, 31);
        var draft = new TodoDraft("论文", "补充实验", date, new(9, 0), new(10, 0), TodoPriority.High);
        var id = Guid.NewGuid();
        var category = new TodoLabel("study", "研究", 2);
        var first = new TodoLabel("a", "导师", null);
        var second = new TodoLabel("b", "实验", null);
        await tasks.SaveLabelAsync(category);
        await tasks.SaveLabelAsync(first);
        await tasks.SaveLabelAsync(second);
        await tasks.SaveAsync(id, draft with { CategoryId = category.Id, TagIds = ["a", "b"] });
        await tasks.SaveLabelAsync(category with { Name = "课题", Color = 3 });
        await tasks.SaveLabelAsync(first with { Name = "送审" });
        tasks = new(new UsageStore(path));
        await tasks.LoadAsync();
        Program.Check(tasks.Items.Single().Draft.TagIds.Length == 2 && tasks.Labels.Any(l => l.Name == "课题" && l.Color == 3)
            && (await db.LoadAsync()).Categories.Single(c => c.Id == "study").Name == "学习",
            "multiple tags and a colored category survive reopening without changing usage categories");
        var query = new TodoQuery("study", "a", TodoPriority.High, date);
        Program.Check(query.Apply(tasks.Items, "论文").Count() == 1 && query.Apply(tasks.Items, "实验").Count() == 1
            && !(query with { Priority = TodoPriority.Low }).Apply(tasks.Items, "").Any()
            && !(query with { Date = date.AddDays(1) }).Apply(tasks.Items, "").Any(),
            "title and description search combine with tag, category, priority and date");
        await tasks.DeleteLabelAsync(category);
        await tasks.DeleteLabelAsync(first);
        Program.Check(tasks.Items.Single().Draft is { CategoryId: null, TagIds: ["b"], Title: "论文" },
            "removing task labels detaches their links only");
        await tasks.SaveAsync(id, draft with { Steps = [new("摘要", true), new("实验", false), new("编译", false)] });
        var partial = tasks.Items.Single();
        Program.Check(!partial.Completed && partial.Draft.Progress == "1/3" && partial.Draft.Start == draft.Start,
            "partial checklist progress leaves the schedule and reminder active");
        await tasks.SaveAsync(id, draft with { Steps = [new("编译", true), new("摘要修订", true)] });
        await tasks.LoadAsync();
        Program.Check(tasks.Items.Single().Completed && tasks.Items.Single().Draft.Steps[0].Title == "编译",
            "reordering, editing and finishing the last step closes the task");
        await tasks.SetCompletedAsync(id, false);
        Program.Check(tasks.Items.Single().Draft.Progress == "1/2", "reopening preserves prior completed steps");
        await tasks.SetCompletedAsync(id, true);
        Program.Check(tasks.Items.Single().Draft.Progress == "2/2", "manual completion closes remaining steps");
        var daily = new TodoRepeat(RepeatUnit.Day, 3);
        var weekly = new TodoRepeat(RepeatUnit.Week, 2, (1 << (int)DayOfWeek.Monday) | (1 << (int)DayOfWeek.Friday));
        var monday = new DateOnly(2027, 2, 1);
        Program.Check(daily.Next(date, date) == date.AddDays(3) && weekly.Next(monday, monday) == monday.AddDays(4)
            && weekly.Next(monday, monday.AddDays(4)) == monday.AddDays(14)
            && new TodoRepeat(RepeatUnit.Year).Next(new(2028, 2, 29), new(2028, 2, 29)) == new DateOnly(2029, 2, 28),
            "custom day, multi-weekday intervals and leap year rules use calendar dates");
        var recurring = Guid.NewGuid();
        var original = draft with { ReminderOffset = 15, Steps = [new("摘要", false)], TagIds = ["b"] };
        var monthly = new TodoRepeat(RepeatUnit.Month, Until: new(2027, 3, 31));
        await tasks.SaveSeriesAsync(recurring, original, monthly);
        await tasks.SaveAsync(recurring, original with { Title = "仅本次", Date = date.AddDays(2) });
        await Task.WhenAll(tasks.SetCompletedAsync(recurring, true), tasks.SetCompletedAsync(recurring, true));
        tasks = new(new UsageStore(path));
        await tasks.LoadAsync();
        var feb = tasks.Items.Single(task => !task.Completed);
        Program.Check(feb.Series?.Rule == monthly && feb.Draft is { Title: "论文", TagIds: ["b"], Progress: "0/1", ReminderOffset: 15 }
            && feb.Draft.Date == new DateOnly(2027, 2, 28) && tasks.Items.Count == 3
            && ReminderService.Due(feb, new(), new DateTimeOffset(2027, 2, 28, 8, 45, 0, TimeSpan.Zero), TimeZoneInfo.Utc) is not null,
            "one-off edits preserve the template, anchor, fresh reminder and unique successor across retries and restart");
        await tasks.SetCompletedAsync(recurring, false);
        await tasks.SetCompletedAsync(recurring, true);
        await tasks.DeleteLabelAsync(second);
        await tasks.SkipAsync(feb.Id);
        await tasks.SkipAsync(feb.Id);
        var march = tasks.Items.Single(task => !task.Completed);
        Program.Check(march.Draft.Date == new DateOnly(2027, 3, 31) && march.Draft.TagIds.Length == 0
            && tasks.Items.Single(task => task.Id == feb.Id) is { CompletedAt: null, SkippedAt: not null },
            "skip has separate history, does not recreate deleted tags and recovers the original month-end");
        await tasks.SetCompletedAsync(march.Id, true);
        Program.Check(tasks.Items.Count == 4 && tasks.Items.All(task => task.Completed), "the repeat end date is inclusive");
        var edit = Guid.NewGuid();
        await tasks.SaveSeriesAsync(edit, draft, daily);
        await tasks.SaveSeriesAsync(edit, draft with { Title = "全系列" }, weekly);
        await tasks.SetCompletedAsync(edit, true);
        Program.Check(tasks.Items.Single(task => !task.Completed).Draft.Title == "全系列"
            && tasks.Items.Single(task => !task.Completed).Series?.Rule == weekly, "editing a series changes the template and next interval");
        await tasks.MoveAsync(edit, id, false);
        tasks = new(new UsageStore(path));
        await tasks.LoadAsync();
        Program.Check(TodoQuery.Sort(tasks.Items, TodoSort.Manual).First().Id == edit, "moving a row before another persists across restart");
        await tasks.MoveAsync(edit, march.Id, true);
        var ordered = TodoQuery.Sort(tasks.Items, TodoSort.Manual).Select(task => task.Id).ToList();
        Program.Check(ordered.IndexOf(march.Id) + 1 == ordered.IndexOf(edit) && ordered.Distinct().Count() == tasks.Items.Count
            && !TodoQuery.Sort(tasks.Items, TodoSort.State).First().Completed, "manual moves after a target do not duplicate tasks and state sorting puts active tasks first");
        await tasks.ArchiveAsync(id);
        var json = Path.ChangeExtension(path, "json");
        var csv = Path.ChangeExtension(path, "csv");
        var now = DateTimeOffset.Now;
        DataExport.Tasks(json, true, null, tasks.Items, tasks.Labels, now);
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(json));
        var exported = document.RootElement.GetProperty("tasks").EnumerateArray().ToArray();
        Program.Check(exported.Length == tasks.Items.Count && exported.Any(task => task.GetProperty("status").GetString() == "已归档")
            && exported.Any(task => task.GetProperty("status").GetString() == "已跳过")
            && exported.Any(task => task.GetProperty("series").ValueKind == System.Text.Json.JsonValueKind.Object
                && task.GetProperty("draft").GetProperty("steps").GetArrayLength() == 1),
            "Todo JSON preserves series, steps, active items and archived or skipped history");
        var count = DataExport.Tasks(csv, false, new(date, date), tasks.Items, tasks.Labels, now);
        Program.Check(count == tasks.On(date).Count() && File.ReadAllText(csv).Contains("[x] 摘要修订")
            && File.ReadAllText(csv).Contains("已归档"), "Todo CSV filters by inclusive schedule date and includes checklist state");
        var firstMonth = Guid.NewGuid();
        await tasks.SaveEditorAsync(firstMonth, draft, true, monthly, true);
        var middle = tasks.Items.Single(t => t.Series?.Id == tasks.Items.Single(old => old.Id == firstMonth).Series?.Id && !t.Completed);
        await tasks.SaveEditorAsync(middle.Id, middle.Draft with { Title = "复核月报", Steps = [new("复核", false)] }, true, monthly, true);
        Program.Check(tasks.Items.Single(t => t.Id == middle.Id).Draft.Progress == "1/1"
            && tasks.Items.Any(t => !t.Completed && t.Draft.Title == "复核月报" && t.Draft.Date == new DateOnly(2027, 3, 31)),
            "completion saves pending checklist edits and editing the series in February retains the original month-end");
    }
}
