using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MiniWallpaper.Todo;
using System.Text;

namespace MiniWallpaper.Usage;

internal sealed record ExportRange(DateOnly Start, DateOnly End)
{
    internal bool Includes(DateOnly date) => date >= Start && date <= End;
    internal UsageRange Usage(TimeZoneInfo zone) => new(Start, End.DayNumber - Start.DayNumber + 1, zone);

    internal static ExportRange? Resolve(int index, DateOnly today, DateTime? start, DateTime? end) => index switch
    {
        0 => new(today, today),
        1 => new(today.AddDays(-6), today),
        2 => new(today.AddDays(-29), today),
        3 => null,
        4 when start.HasValue && end.HasValue && start <= end => new(DateOnly.FromDateTime(start.Value), DateOnly.FromDateTime(end.Value)),
        _ => throw new InvalidDataException("请检查起止日期，结束日期不能早于开始日期。"),
    };
}

internal static class DataExport
{
    internal static IReadOnlyList<UsageDayRow> AllUsage(IReadOnlyList<UsageSpan> stored, IReadOnlyList<UsageSpan> live,
        IReadOnlyDictionary<string, UsageApp> apps, IReadOnlyList<UsageCategory> categories,
        IReadOnlyDictionary<string, string> aliases, TimeZoneInfo zone)
    {
        if (stored.Count + live.Count == 0)
            return [];
        var spans = stored.Concat(live);
        var first = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(spans.Min(row => row.StartUtc), zone).DateTime);
        var last = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(spans.Max(row => row.EndUtc).AddTicks(-1), zone).DateTime);
        var range = new ExportRange(first, last).Usage(zone);
        return UsageReport.Build(range, stored, live, apps, categories, aliases).Days;
    }

    internal static void UsageCsv(string path, IEnumerable<UsageDayRow> rows) => Write(path, stream =>
    {
        using var writer = new StreamWriter(stream, new UTF8Encoding(true));
        writer.WriteLine("日期,应用,分类,秒数");
        foreach (var row in rows)
            writer.WriteLine(FormattableString.Invariant($"{row.Date:yyyy-MM-dd},{Csv(row.App.Name)},{Csv(row.Category?.Name ?? "未分类")},{row.Duration.TotalSeconds:F3}"));
    });

    internal static int Tasks(string path, bool json, ExportRange? range, IReadOnlyList<TodoItem> items,
        IReadOnlyList<TodoLabel> labels, DateTimeOffset now)
    {
        var selected = items.Where(item => range is null ||
            range.Includes(item.Draft.Date ?? DateOnly.FromDateTime(item.CreatedAt.LocalDateTime))).ToArray();
        var lookup = labels.ToDictionary(label => label.Id);
        TodoLabel? Category(TodoItem item) => lookup.GetValueOrDefault(item.Draft.CategoryId ?? "");
        IEnumerable<TodoLabel> Tags(TodoItem item) => item.Draft.TagIds.Where(lookup.ContainsKey).Select(id => lookup[id]);
        string Status(TodoItem item) => item.SkippedAt.HasValue ? "已跳过" : item.InArchive(now) ? "已归档"
            : item.Completed ? "已完成" : "待完成";
        Write(path, stream =>
        {
            if (json)
            {
                var options = new JsonSerializerOptions
                {
                    WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(System.Text.Unicode.UnicodeRanges.All),
                    Converters = { new JsonStringEnumConverter() },
                };
                var tasks = selected.Select(item => new
                {
                    item.Id, Status = Status(item), item.CompletedAt, item.ArchivedAt, item.SkippedAt,
                    item.CreatedAt, item.UpdatedAt, item.LastReminderAt, item.SnoozeUntil,
                    item.Draft, item.Series, item.Position,
                    Category = Category(item), Tags = Tags(item),
                });
                JsonSerializer.Serialize(stream, new { Format = 1, ExportedAt = now, Range = range, Tasks = tasks }, options);
                return;
            }

            using var writer = new StreamWriter(stream, new UTF8Encoding(true));
            writer.WriteLine("任务ID,标题,描述,状态,优先级,安排日期,开始,结束,分类,标签,重复规则,系列ID,原定日期,进度,子任务,创建时间,完成时间,归档时间,跳过时间,更新时间,提前提醒分钟,手动顺序");
            foreach (var item in selected)
            {
                var draft = item.Draft;
                var priority = draft.Priority switch { TodoPriority.High => "高", TodoPriority.Medium => "中", _ => "低" };
                string[] fields =
                [
                    item.Id.ToString("N"), draft.Title, draft.Description, Status(item), priority,
                    $"{draft.Date:yyyy-MM-dd}", $"{draft.Start:HH:mm}", $"{draft.End:HH:mm}", Category(item)?.Name ?? "未分类",
                    string.Join("、", Tags(item).Select(tag => tag.Name)), item.Series?.Rule.Label ?? "不重复",
                    item.Series?.Id ?? "", $"{item.Series?.Occurrence:yyyy-MM-dd}", draft.Progress,
                    string.Join("\n", draft.Steps.Select(step => (step.Done ? "[x] " : "[ ] ") + step.Title)),
                    Stamp(item.CreatedAt), Stamp(item.CompletedAt), Stamp(item.ArchivedAt), Stamp(item.SkippedAt), Stamp(item.UpdatedAt),
                    draft.ReminderOffset switch { null => "默认", -1 => "关闭", var minutes => minutes.Value.ToString() },
                    item.Position?.ToString() ?? "",
                ];
                writer.WriteLine(string.Join(",", fields.Select(Csv)));
            }
        });
        return selected.Length;

        static string Stamp(DateTimeOffset? value) => value?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz") ?? "";
    }

    private static string Csv(string value)
    {
        var first = value.TrimStart();
        if (first.Length > 0 && first[0] is '=' or '+' or '-' or '@')
            value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    private static void Write(string path, Action<Stream> save)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".export-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                save(stream);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
