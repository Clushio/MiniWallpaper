namespace MiniWallpaper.Todo;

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
}
