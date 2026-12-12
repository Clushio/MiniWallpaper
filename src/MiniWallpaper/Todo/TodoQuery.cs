namespace MiniWallpaper.Todo;

internal enum TodoSort { Default, Manual, Due, Priority, Created, State }

internal sealed record TodoQuery(string? Category = null, string? Tag = null, TodoPriority? Priority = null,
    DateOnly? Date = null, bool IncludeHistory = false)
{
    internal IEnumerable<TodoItem> Apply(IEnumerable<TodoItem> source, string search)
    {
        var term = search.Trim();
        return source.Where(item =>
            (term.Length == 0 || item.Draft.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                || item.Draft.Description.Contains(term, StringComparison.OrdinalIgnoreCase))
            && (Category is null || (item.Draft.CategoryId ?? "") == Category)
            && (Tag is null || item.Draft.TagIds.Contains(Tag))
            && (Priority is null || item.Draft.Priority == Priority)
            && (Date is null || item.Draft.Date == Date));
    }

    internal static IEnumerable<TodoItem> Sort(IEnumerable<TodoItem> tasks, TodoSort mode) => mode switch
    {
        TodoSort.Manual => tasks.OrderBy(item => item.Position ?? long.MaxValue).ThenBy(item => item.CreatedAt).ThenBy(item => item.Id),
        TodoSort.Due => tasks.OrderBy(item => item.Draft.Date ?? DateOnly.MaxValue)
            .ThenBy(item => item.Draft.End ?? TimeOnly.MaxValue),
        TodoSort.Priority => tasks.OrderByDescending(item => item.Draft.Priority),
        TodoSort.Created => tasks.OrderByDescending(item => item.CreatedAt),
        TodoSort.State => tasks.OrderBy(item => item.Completed).ThenBy(item => item.SkippedAt is not null)
            .ThenByDescending(item => item.CompletedAt),
        _ => tasks,
    };
}
