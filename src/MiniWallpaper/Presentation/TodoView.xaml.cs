using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class TodoView : UserControl
{
    private enum Filter { Unscheduled, Today, All, Completed, Overdue, Archive }
    private Filter filter = Filter.All;
    private DateOnly today = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly month;
    private IReadOnlyList<TodoItem> items = [];

    private sealed record TaskRow(TodoItem Item, string Subtitle, Brush Accent)
    {
        public string Title => Item.Draft.Title;
        public string Help => $"{Title}，{Subtitle}";
        public string StateAction => $"{(Item.Completed ? "恢复" : "完成")} {Title}";
        public string StateGlyph => Item.Completed ? "↶" : "✓";
    }

    private sealed record DayCell(DateOnly? Date, string Pending, Brush? Accent, bool IsToday)
    {
        public bool HasDate => Date.HasValue;
        public string Number => Date?.Day.ToString() ?? "";
        public string Help => $"{Date:yyyy 年 M 月 d 日} {Pending}";
    }

    public TodoView()
    {
        month = new(today.Year, today.Month, 1);
        InitializeComponent();
    }

    internal event Action? CreateRequested;
    internal event Action<TodoItem>? EditRequested;
    internal event Action<TodoItem>? StateRequested;
    internal event Action<DateOnly>? DateRequested;

    internal void ResetFilter()
    {
        filter = Filter.All;
        AllTasks.IsChecked = true;
        TodoScroll.ScrollToTop();
    }

    internal void Present(IReadOnlyList<TodoItem> tasks, DateOnly now, string? error)
    {
        if (today != now && month == new DateOnly(today.Year, today.Month, 1))
            month = new(now.Year, now.Month, 1);
        items = tasks;
        today = now;
        TodoError.Text = error ?? "";
        TodoError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        RenderTasks();
        RenderMonth();
    }

    private void RenderTasks()
    {
        var now = DateTimeOffset.Now;
        var late = items.Where(item => item.IsOverdue(now.DateTime)).ToArray();
        OverdueFilter.Content = late.Length > 0 ? $"逾期 {late.Length}" : "逾期";
        var shown = filter switch
        {
            Filter.Unscheduled => items.Where(item => !item.Completed && item.Draft.Date is null),
            Filter.Today => items.Where(item => !item.Completed && item.Draft.Date == today),
            Filter.Completed => items.Where(item => item.Completed && !item.InArchive(now)).OrderByDescending(item => item.CompletedAt),
            Filter.Archive => items.Where(item => item.InArchive(now)).OrderByDescending(item => item.CompletedAt),
            Filter.Overdue => late,
            _ => items.Where(item => !item.Completed),
        };
        var rows = shown.Select(item =>
        {
            var overdue = item.IsOverdue(now.DateTime);
            var subtitle = item.CompletedAt is { } completed
                ? $"完成于 {completed.ToLocalTime():M/d HH:mm}"
                : item.Draft.Date is { } date ? $"{(overdue ? "逾期　" : "")}{date:M/d}　{TimeLabel(item.Draft)}" : "未安排";
            return new TaskRow(item, subtitle, overdue ? (Brush)FindResource("WarningInkBrush") : PriorityBrush(item.Draft.Priority));
        }).ToArray();
        if (!TaskRows.Items.Cast<TaskRow>().SequenceEqual(rows))
            TaskRows.ItemsSource = rows;
        EmptyTasks.Text = filter switch { Filter.Unscheduled => "暂无未安排待办。", Filter.Today => "今天没有待完成的事项。",
            Filter.Completed => "最近 30 天暂无已完成事项。", Filter.Archive => "暂无归档事项。",
            Filter.Overdue => "暂无逾期待办。", _ => "暂无待完成的事项。" };
        EmptyTasks.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderMonth()
    {
        MonthLabel.Text = $"{month:yyyy 年 M 月}";
        PreviousMonth.IsEnabled = month > TodoDraft.FirstSupportedDate;
        NextMonth.IsEnabled = month.Year < TodoDraft.LastSupportedDate.Year || month.Month < TodoDraft.LastSupportedDate.Month;
        var leading = ((int)month.DayOfWeek + 6) % 7;
        var count = DateTime.DaysInMonth(month.Year, month.Month);
        var pending = items.Where(item => !item.Completed && item.Draft.Date is { } date
                && date.DayNumber - month.DayNumber >= 0 && date.DayNumber - month.DayNumber < count)
            .ToLookup(item => item.Draft.Date!.Value);
        var cells = new DayCell[((leading + count + 6) / 7) * 7];
        for (var index = 0; index < cells.Length; index++)
        {
            var offset = index - leading;
            if (offset < 0 || offset >= count)
            {
                cells[index] = new(null, "", null, false);
                continue;
            }
            var date = month.AddDays(offset);
            var tasks = pending[date].ToArray();
            cells[index] = new(date, tasks.Length == 0 ? "" : $"{tasks.Length} 项",
                PriorityBrush(tasks.Select(item => item.Draft.Priority).DefaultIfEmpty(TodoPriority.Low).Max()),
                date == today);
        }
        if (!TodoDates.Items.Cast<DayCell>().SequenceEqual(cells))
            TodoDates.ItemsSource = cells;
    }

    internal Brush PriorityBrush(TodoPriority priority) => (Brush)FindResource(priority switch
    {
        TodoPriority.High => "DangerInkBrush",
        TodoPriority.Medium => "AccentBrush",
        _ => "SecondaryInkBrush",
    });

    internal static string TimeLabel(TodoDraft draft) => draft.Start is { } start && draft.End is { } end
        ? $"{start:HH:mm}–{end:HH:mm}" : "未指定时间";

    private void ArrangeWorkspace(object sender, SizeChangedEventArgs e)
    {
        var wide = e.NewSize.Width >= 720;
        TaskColumn.Width = new(wide ? 1.05 : 1, GridUnitType.Star);
        WorkspaceGutter.Width = new(wide ? 12 : 0);
        MonthColumn.Width = wide ? new(2, GridUnitType.Star) : new(0);
        Grid.SetColumn(MonthPanel, wide ? 2 : 0);
        Grid.SetRow(MonthPanel, wide ? 0 : 1);
        MonthPanel.Margin = wide ? new Thickness(0) : new Thickness(0, 12, 0, 0);
    }

    private void SelectFilter(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<Filter>(tag, out var choice))
        {
            filter = choice;
            RenderTasks();
        }
    }

    private void StepMonth(object sender, RoutedEventArgs e)
    {
        month = month.AddMonths(ReferenceEquals(sender, PreviousMonth) ? -1 : 1);
        RenderMonth();
    }

    private void JumpToToday(object sender, RoutedEventArgs e)
    {
        month = new(today.Year, today.Month, 1);
        RenderMonth();
    }

    private void CreateTodo(object sender, RoutedEventArgs e) => CreateRequested?.Invoke();

    private void OpenTask(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskRow row })
            EditRequested?.Invoke(row.Item);
    }

    private void ToggleTask(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskRow row })
            StateRequested?.Invoke(row.Item);
    }

    private void OpenDate(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DayCell { Date: { } date } })
            DateRequested?.Invoke(date);
    }
}
