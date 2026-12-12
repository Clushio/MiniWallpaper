using MiniWallpaper.Usage;

namespace MiniWallpaper.Todo;

internal sealed class TodoService(UsageStore store)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    internal IReadOnlyList<TodoItem> Items { get; private set; } = [];
    internal TodoLabel[] Labels { get; private set; } = [];
    internal event Action? Changed;
    internal Task SaveLabelAsync(TodoLabel label) => RefreshAsync(() => store.SaveLabelAsync(label));
    internal Task DeleteLabelAsync(TodoLabel label) => RefreshAsync(() => store.DeleteLabelAsync(label));

    internal Task LoadAsync() => RefreshAsync();

    internal Task SaveAsync(Guid id, TodoDraft draft) => SaveEditorAsync(id, draft, false, null, null);

    internal Task SaveSeriesAsync(Guid id, TodoDraft draft, TodoRepeat? rule) =>
        SaveEditorAsync(id, draft, true, rule, null);

    internal Task SaveEditorAsync(Guid id, TodoDraft draft, bool replaceSeries, TodoRepeat? rule, bool? completed)
    {
        if (draft.ValidationError() is { } error)
            throw new ArgumentException(error, nameof(draft));
        return RefreshAsync(() => store.SaveTodoAsync(id, draft, DateTimeOffset.UtcNow, replaceSeries, rule, completed));
    }

    internal Task MoveAsync(Guid id, Guid target, bool after) => RefreshAsync(() => store.MoveTodoAsync(id, target, after));
    internal Task SkipAsync(Guid id) => RefreshAsync(() => store.SkipTodoAsync(id, DateTimeOffset.UtcNow));

    internal Task SetCompletedAsync(Guid id, bool completed) =>
        RefreshAsync(() => store.SetTodoCompletedAsync(id, completed, DateTimeOffset.UtcNow));

    internal Task DeleteAsync(Guid id) => RefreshAsync(() => store.DeleteTodoAsync(id));
    internal Task ArchiveAsync(Guid id) => RefreshAsync(() => store.ArchiveTodoAsync(id, DateTimeOffset.UtcNow));
    internal Task SnoozeAsync(Guid id, DateTimeOffset until, long notification) =>
        RefreshAsync(() => store.SnoozeTodoAsync(id, until, notification));

    internal Task RescheduleAsync(Guid id, DateOnly date, TimeOnly? start, TimeOnly? end)
    {
        if (new TodoDraft("待办", "", date, start, end, TodoPriority.Medium).ValidationError() is { } error)
            throw new ArgumentException(error);
        return RefreshAsync(() => store.RescheduleTodoAsync(id, date, start, end, DateTimeOffset.UtcNow));
    }

    internal async Task<IReadOnlyList<Guid>> ClaimRemindersAsync(IReadOnlyList<TodoItem> items, DateTimeOffset now)
    {
        IReadOnlyList<Guid> ids = [];
        await RefreshAsync(async () => ids = await store.ClaimTodoRemindersAsync(items, now));
        return ids;
    }

    internal IEnumerable<TodoItem> On(DateOnly day) => Items.Where(item => item.SkippedAt is null && item.Draft.Date == day);

    internal Dictionary<DateOnly, int> PendingCounts(DateOnly first, int days) =>
        Items.Where(item => !item.Completed && item.Draft.Date is { } date
                && date.DayNumber - first.DayNumber >= 0 && date.DayNumber - first.DayNumber < days)
            .GroupBy(item => item.Draft.Date!.Value)
            .ToDictionary(group => group.Key, group => group.Count());

    private async Task RefreshAsync(Func<Task>? write = null)
    {
        await gate.WaitAsync();
        try
        {
            if (write is not null)
                await write();
            Labels = await store.ReadLabelsAsync();
            Items = await store.ReadTodosAsync();
        }
        finally
        {
            gate.Release();
        }
        Changed?.Invoke();
    }
}
