namespace MiniWallpaper.Todo;

internal sealed record TodoStep(string Title, bool Done);

internal sealed record TodoLabel(string Id, string Name, int? Color)
{
    internal bool IsTag => Color is null;
}

internal enum TodoPriority { Low, Medium, High }

internal sealed record TodoDraft(string Title, string Description, DateOnly? Date, TimeOnly? Start, TimeOnly? End,
    TodoPriority Priority)
{
    internal static readonly DateOnly FirstSupportedDate = new(2000, 1, 1);
    internal static readonly DateOnly LastSupportedDate = new(9999, 11, 30);
    public TodoStep[] Steps { get; init; } = [];
    internal string Progress => Steps.Length == 0 ? "" : $"{Steps.Count(step => step.Done)}/{Steps.Length}";
    public string? CategoryId { get; init; }
    public string[] TagIds { get; init; } = [];
    public int? ReminderOffset { get; init; }

    internal string? ValidationError()
    {
        if (string.IsNullOrWhiteSpace(Title))
            return "请输入待办标题。";
        if (Date is { } date && (date < FirstSupportedDate || date > LastSupportedDate))
            return "请选择日历支持的日期。";
        if (ReminderOffset is int offset && !TodoOptions.ReminderOffsets.Contains(offset))
            return "请选择有效的提醒时间。";
        if (Start is null && End is null)
            return null;
        if (Date is null)
            return "请先选择日期，再填写时间段。";
        if (Start is null || End is null)
            return "请同时填写开始时间和结束时间。";
        if (Start.Value.Ticks % TimeSpan.TicksPerMinute != 0 || End.Value.Ticks % TimeSpan.TicksPerMinute != 0)
            return "时间段精确到分钟。";
        return End <= Start ? "结束时间必须晚于开始时间。待办时间段须在同一天内。" : null;
    }
}

internal sealed record TodoItem(Guid Id, TodoDraft Draft, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt)
{
    internal long? Position { get; init; }
    internal TodoSeries? Series { get; init; }
    internal DateTimeOffset? SkippedAt { get; init; }
    internal bool Completed => CompletedAt.HasValue || SkippedAt.HasValue;
    internal DateTimeOffset? ArchivedAt { get; init; }
    internal DateTimeOffset? SnoozeUntil { get; init; }
    internal DateTimeOffset? LastReminderAt { get; init; }

    internal bool IsOverdue(DateTime local) =>
        !Completed && Draft.Date is { } date
            && local >= (Draft.End is { } end ? date.ToDateTime(end) : date.AddDays(1).ToDateTime(TimeOnly.MinValue));

    internal bool InArchive(DateTimeOffset now) =>
        SkippedAt.HasValue || CompletedAt is { } completed && (ArchivedAt.HasValue || completed <= now.AddDays(-30));
}
