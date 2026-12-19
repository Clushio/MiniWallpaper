using System.Windows;
using System.Windows.Controls;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class TodoView
{
    private void AttachCalendarTask(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            TodoDrag.Source(button, () => editing ? null : (button.DataContext as TaskRow)?.Item, null, AfterGesture);
    }

    private void ViewDay(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DayCell { Date: { } date } })
        {
            if (editing) RequestSlot(new(date));
            else DateRequested?.Invoke(date);
        }
    }

    private void OpenItem(TodoItem item)
    {
        if (editing)
        {
            if (item.Draft.Date is { } day) ChangeSlot?.Invoke(TodoSlot.For(item.Draft, day));
            return;
        }
        if (items.FirstOrDefault(x => x.Id == item.Id) is { } current)
            EditRequested?.Invoke(current);
    }

    private void RequestSlot(TodoSlot slot)
    {
        if (slot.Date < TodoDraft.FirstSupportedDate || slot.Date > TodoDraft.LastSupportedDate) return;
        selectedDate = slot.Date;
        if (editing) ChangeSlot?.Invoke(slot);
        else DetailsRequested?.Invoke(QuickDraft() with { Date = slot.Date, Start = slot.Start, End = slot.End });
    }

    internal void StartEditing(Action<TodoSlot> change)
    {
        previousDay = selectedDate;
        editing = timeline.PreviewingDraft = true;
        TodoScroll.ScrollToTop();
        ChangeSlot = change;
        QuickCard.Visibility = Visibility.Collapsed;
        LiveCard.Visibility = Visibility.Visible;
        NewTask.IsEnabled = TaskSort.IsEnabled = TaskPanel.IsEnabled = false;
        LayoutWorkspace(Workspace.ActualWidth);
    }

    internal void ShowDraft(TodoItem? original, Guid id, TodoDraft draft, string? repeat)
    {
        if (!editing) return;
        LiveTitle.Text = string.IsNullOrWhiteSpace(draft.Title) ? "新建待办" : draft.Title;
        LiveState.Text = original is null ? "草稿" : "编辑中";
        var info = draft.Date is { } date ? $"{date:M/d}" + (draft.Start is null ? "" : "  " + TimeLabel(draft)) : "未安排";
        if (repeat is not null) info += "  " + repeat;
        if (labels.GetValueOrDefault(draft.CategoryId ?? "") is { } category) info += "  " + category.Name;
        foreach (var tag in draft.TagIds)
            if (labels.TryGetValue(tag, out var label)) info += "  #" + label.Name;
        if (draft.Steps.Length > 0) info += "  " + draft.Progress;
        LiveMeta.Text = info + string.Concat(draft.Steps.Select(step => Environment.NewLine + (step.Done ? "☑  " : "☐  ") + step.Title));
        if (preview?.Draft.Date != draft.Date && draft.Date is { } day) selectedDate = day;
        var entering = preview is null;
        var valid = draft.Start is not null && draft.End > draft.Start;
        var copy = draft with { Title = LiveTitle.Text, Start = valid ? draft.Start : null, End = valid ? draft.End : null };
        preview = original is null ? new(id, copy, default, default, null) : original with { Draft = copy };
        if (entering) RenderTasks();
        RenderCalendar();
    }

    internal void StopEditing()
    {
        if (!editing) return;
        editing = timeline.PreviewingDraft = false;
        preview = null;
        ChangeSlot = null;
        QuickCard.Visibility = Visibility.Visible;
        LiveCard.Visibility = Visibility.Collapsed;
        NewTask.IsEnabled = TaskSort.IsEnabled = TaskPanel.IsEnabled = true;
        if (previousDay.HasValue) selectedDate = previousDay.Value;
        LayoutWorkspace(Workspace.ActualWidth);
        RenderTasks();
        RenderCalendar();
    }

    internal void RevealSaved(Guid id, bool created)
    {
        if (items.FirstOrDefault(item => item.Id == id) is not { } item) return;
        spotlight = id;
        selectedDate = item.Draft.Date ?? selectedDate;
        previousDay = selectedDate;
        if (created)
        {
            preview = null;
            RenderTasks();
            if (!TaskRows.Items.Cast<TaskRow>().Any(row => row.Item.Id == id))
            {
                ResetFilter();
                if (item.Completed) ApplyFilter(new(), 3);
            }
        }
        if (created && item.Draft.Steps.Length > 0) expanded.Add(id);
        RenderTasks();
        RenderCalendar();
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, () =>
        {
            var row = TaskRows.Items.Cast<TaskRow>().FirstOrDefault(row => row.Item.Id == id);
            if (row is not null && TaskRows.ItemContainerGenerator.ContainerFromItem(row) is FrameworkElement element)
                element.BringIntoView();
            if (item.Draft.Start is { } time && calendarMode != CalendarMode.Month)
                timeline.CenterTime(TodoPlan.Minute(time));
        });
    }
}
