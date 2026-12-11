using MiniWallpaper.Usage;

namespace MiniWallpaper.Todo;

internal sealed class TodoService(UsageStore store)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    internal IReadOnlyList<TodoItem> Items { get; private set; } = [];
    internal event Action? Changed;

    internal Task LoadAsync() => RefreshAsync();

    internal Task SaveAsync(Guid id, TodoDraft draft)
    {
        if (draft.ValidationError() is { } error)
            throw new ArgumentException(error, nameof(draft));
        return RefreshAsync(() => store.SaveTodoAsync(id, draft, DateTimeOffset.UtcNow));
    }

    internal Task SetCompletedAsync(Guid id, bool completed) =>
        RefreshAsync(() => store.SetTodoCompletedAsync(id, completed, DateTimeOffset.UtcNow));

    internal IEnumerable<TodoItem> On(DateOnly day) => Items.Where(item => item.Draft.Date == day);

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
            Items = await store.ReadTodosAsync();
        }
        finally
        {
            gate.Release();
        }
        Changed?.Invoke();
    }
}
