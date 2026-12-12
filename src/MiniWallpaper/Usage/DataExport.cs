using System.IO;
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
