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
        await tasks.DeleteLabelAsync(category);
        await tasks.DeleteLabelAsync(first);
        Program.Check(tasks.Items.Single().Draft is { CategoryId: null, TagIds: ["b"], Title: "论文" },
            "removing task labels detaches their links only");
    }
}
