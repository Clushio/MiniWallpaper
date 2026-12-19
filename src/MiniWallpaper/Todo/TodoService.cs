using MiniWallpaper.Usage;

namespace MiniWallpaper.Todo;

internal sealed class TodoUndo(IReadOnlyList<TodoItem> before, Guid? target)
{
    internal Dictionary<Guid, TodoItem> Before { get; } = before.ToDictionary(item => item.Id);
    internal Dictionary<Guid, TodoItem> After { get; private set; } = [];
    internal bool OrderOnly => target is null;
    internal Guid[] Affected { get; private set; } = [];
    internal string? Template { get; set; }

    internal void Record(IReadOnlyList<TodoItem> after)
    {
        After = after.ToDictionary(item => item.Id);
        if (target is not { } id)
            Affected = Before.Keys.Where(key => After.TryGetValue(key, out var row) && row.Position != Before[key].Position).ToArray();
        else
        {
            Affected = [id];
            if (Before.GetValueOrDefault(id)?.Series is { Advanced: false } series
                && After.GetValueOrDefault(id)?.Series?.Advanced == true)
                Affected = [id, .. after.Where(x => x.Series?.Id == series.Id && !Before.ContainsKey(x.Id)).Select(x => x.Id)];
        }
    }
}

internal sealed class TodoService(UsageStore store)
{
    private readonly SemaphoreSlim gate = new(1, 1);

    internal IReadOnlyList<TodoItem> Items { get; private set; } = [];
    internal TodoLabel[] Labels { get; private set; } = [];
    internal event Action? Changed;
    internal Task SaveLabelAsync(TodoLabel label) => RefreshAsync(() => store.SaveLabelAsync(label));
    internal Task DeleteLabelAsync(TodoLabel label) => RefreshAsync(() => store.DeleteLabelAsync(label));

    internal Task LoadAsync() => RefreshAsync();

    internal Task AdvanceOverdueAsync(DateTimeOffset now, TimeZoneInfo zone)
    {
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        var ids = Items.Where(item => item.Series is { Advanced: false } && item.IsOverdue(local))
            .Select(item => item.Id).ToArray();
        return ids.Length == 0 ? Task.CompletedTask : RefreshAsync(() => store.AdvanceOverdueAsync(ids, now, local));
    }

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

    internal Task DeleteAsync(Guid id, TodoUndo? undo = null) => RefreshAsync(() => store.DeleteTodoAsync(id, undo));
    internal Task UndoAsync(TodoUndo undo) => RefreshAsync(() => store.UndoTodoAsync(undo));
    internal Task UnarchiveAsync(Guid id) => RefreshAsync(() => store.UnarchiveTodoAsync(id));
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
