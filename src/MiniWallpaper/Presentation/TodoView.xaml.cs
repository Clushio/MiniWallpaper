using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Globalization;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

public partial class TodoView : UserControl
{
    private enum Filter { Unscheduled, Today, All, Completed, Overdue, Archive }
    private enum CalendarMode { Month, Week, Day }
    private TodoQuery query = new();
    internal event Action<TodoQuery>? FilterRequested;
    private Filter filter = Filter.All;
    private CalendarMode calendarMode;
    private DateOnly today = DateOnly.FromDateTime(DateTime.Today);
    private DateOnly selectedDate;
    private DateOnly Month => new(selectedDate.Year, selectedDate.Month, 1);
    private readonly TodoTimeline timeline;
    private TodoOptions calendarOptions = new();
    private Dictionary<string, TodoLabel> labels = [];
    private IReadOnlyList<TodoItem> items = [];

    private sealed record TaskRow(TodoItem Item, string Subtitle, Brush Accent, bool Expanded = false)
    {
        public string Title => Item.Draft.Title;
        public string Help => $"{Title}，{Subtitle}" + (Item.Series is { } series ? $"　{series.Rule.Label}" : "");
        public string StateAction => $"{(Item.Completed ? "恢复" : "完成")} {Title}";
        public string StateGlyph => Item.Completed ? "↶" : "○";
        public string Progress => Item.Draft.Progress + (Expanded ? "  ⌄" : "  ›");
        public Visibility ShowProgress => Expanded || Item.Draft.Steps.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        public DoubleCollection Arc => new() { 6 * Math.PI * Item.Draft.Steps.Count(s => s.Done) / Math.Max(1, Item.Draft.Steps.Length), 24 };
        public Visibility Flag => Item.Draft.Priority == TodoPriority.High ? Visibility.Visible : Visibility.Collapsed;
        public Visibility Dot => Item.Draft.CategoryId is null ? Visibility.Collapsed : Visibility.Visible;
        public string Repeat => Item.Series is null ? "" : "↻  ";
        public string When { get; init; } = "";
        public Brush? WhenInk { get; init; }
        public string Labels { get; init; } = "";
        public double Opacity => Item.Completed ? .65 : 1;
        public TextDecorationCollection? Decoration => Item.Completed ? TextDecorations.Strikethrough : null;
    }

    private sealed record DayCell(DateOnly? Date, TaskRow[] Entries, int Count, bool IsToday)
    {
        public bool HasDate => Date.HasValue;
        public string Number => Date?.Day.ToString() ?? "";
        public string Help => $"{Date:yyyy 年 M 月 d 日}　{Count} 项";
        public string More => $"+{Count - Entries.Length}";
        public Visibility MoreVisibility => Count > Entries.Length ? Visibility.Visible : Visibility.Collapsed;
    }

    public TodoView()
    {
        selectedDate = today;
        timeline = new TodoTimeline { ViewportHost = this };
        InitializeComponent();
        noticeTimer.Tick += (_, _) => ClearNotice();
        ConfigureDrag();
        TimelineHost.Content = timeline;
        timeline.DateRequested += date =>
        {
            selectedDate = date;
            if (editing) RequestSlot(new(date));
            else DateRequested?.Invoke(date);
        };
        timeline.ItemRequested += item => OpenItem(item);
        timeline.SlotRequested += slot => RequestSlot(slot);
        timeline.ScheduleRequested += (id, slot) =>
        {
            if (editing) return;
            monthOrigin = null;
            ScheduleRequested?.Invoke(id, slot);
        };
        timeline.GestureEnded += AfterGesture;
    }

    internal event Action<TodoItem>? EditRequested;
    internal event Action<TodoItem>? StateRequested;
    internal event Action<DateOnly>? DateRequested;
    internal event Action<Guid, TodoSlot>? ScheduleRequested;

    internal void ApplyCalendarOptions(TodoOptions options)
    {
        if (calendarOptions == options)
            return;
        calendarOptions = options;
        ShowCompleted.IsChecked = options.ShowCompleted;
        RenderCalendar();
    }

    internal void MoveClock(DateTime local) => timeline.MoveClock(local);

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsInitialized)
            return;
        SearchHint.Visibility = TaskSearch.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearch.Visibility = TaskSearch.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        RenderTasks();
    }

    private void ClearTaskSearch(object sender, RoutedEventArgs e) => TaskSearch.Clear();
    private void ChooseFilter(object sender, RoutedEventArgs e) => FilterRequested?.Invoke(query);

    internal void ApplyFilter(TodoQuery selected, int state)
    {
        query = selected;
        if (state > 0)
        {
            var button = state switch { 3 => CompletedFilter, 4 => OverdueFilter, 5 => ArchiveFilter, _ => AllTasks };
            button.IsChecked = true;
            filter = Enum.Parse<Filter>((string)button.Tag);
        }
        RenderTasks();
    }

    internal void ResetFilter()
    {
        filter = Filter.All;
        AllTasks.IsChecked = true;
        query = new();
        TaskSearch.Clear();
        TodoScroll.ScrollToTop();
        RenderTasks();
    }

    internal void Present(IReadOnlyList<TodoItem> tasks, DateOnly now, string? error, TodoLabel[] taskLabels)
    {
        labels = taskLabels.ToDictionary(label => label.Id);
        if (query.Category is { Length: > 0 } key && !labels.ContainsKey(key))
            query = query with { Category = null };
        if (query.Tag is { } tag && !labels.ContainsKey(tag))
            query = query with { Tag = null };
        expanded.RemoveWhere(id => !tasks.Any(item => item.Id == id));
        if (selectedDate == today)
            selectedDate = now;
        items = tasks;
        today = now;
        TodoError.Text = error ?? "";
        TodoError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        RenderTasks();
        RenderCalendar();
    }

    private void RenderTasks()
    {
        if (TodoDrag.InProgress || timeline.IsResizing)
            return;
        var now = DateTimeOffset.Now;
        OverdueFilter.Visibility = filter == Filter.Overdue ? Visibility.Visible : Visibility.Collapsed;
        ArchiveFilter.Visibility = filter == Filter.Archive ? Visibility.Visible : Visibility.Collapsed;
        AllTasks.Content = $"全部 {items.Count(item => !item.Completed)}";
        var late = items.Where(item => item.IsOverdue(now.DateTime)).ToArray();
        OverdueFilter.Content = late.Length > 0 ? $"逾期 {late.Length}" : "逾期";
        FilterButton.Foreground = (Brush)FindResource(query == new TodoQuery() ? "SecondaryInkBrush" : "AccentBrush");
        var shown = filter switch
        {
            Filter.Unscheduled => items.Where(item => !item.Completed && item.Draft.Date is null),
            Filter.Today => items.Where(item => !item.Completed && item.Draft.Date == today),
            Filter.Completed => items.Where(item => item.Completed && !item.InArchive(now)).OrderByDescending(item => item.CompletedAt),
            Filter.Archive => items.Where(item => item.InArchive(now)).OrderByDescending(item => item.CompletedAt),
            Filter.Overdue => late,
            Filter.All when query.IncludeHistory => items,
            _ => items.Where(item => !item.Completed),
        };
        shown = TodoQuery.Sort(query.Apply(shown, TaskSearch.Text), sort);
        var rows = shown.Where(item => item.Id != preview?.Id).Select(item =>
        {
            var overdue = item.IsOverdue(now.DateTime);
            var draft = item.Draft;
            var day = draft.Date;
            var date = day is null ? "未安排" : day == today ? "今天" : day == today.AddDays(1) ? "明天"
                : day == today.AddDays(-1) ? "昨天" : day.Value.ToString(day.Value.Year == today.Year ? "M月d日" : "yyyy年M月d日");
            var when = item.SkippedAt is { } skipped ? $"已跳过 {skipped.ToLocalTime():M/d HH:mm}" : item.CompletedAt is { } completed
                ? $"完成于 {completed.ToLocalTime():M/d HH:mm}"
                : (overdue ? "逾期 · " : "") + date + (draft.Start is null ? "" : " " + TimeLabel(draft));
            var category = labels.GetValueOrDefault(draft.CategoryId ?? "");
            var names = string.Join("  ", draft.TagIds.Where(labels.ContainsKey).Select(id => "#" + labels[id].Name));
            if (category is not null) names = (category.Name + "  " + names).TrimEnd();
            var accent = category?.Color is int color ? UsageChart.ColorAt(color) : PriorityBrush(draft.Priority);
            return new TaskRow(item, (when + " " + names).TrimEnd(), accent, expanded.Contains(item.Id))
            {
                When = when, Labels = names,
                WhenInk = (Brush)FindResource(overdue ? "TaskLate" : day == today ? "AccentBrush" : "SecondaryInkBrush")
            };
        }).ToArray();
        if (!TaskRows.Items.Cast<TaskRow>().SequenceEqual(rows))
            TaskRows.ItemsSource = rows;
        EmptyTasks.Text = filter switch { Filter.Unscheduled => "暂无未安排待办。", Filter.Today => "今天没有待完成的事项。",
            Filter.Completed => "最近 30 天暂无已完成事项。", Filter.Archive => "暂无归档事项。",
            Filter.Overdue => "暂无逾期待办。", _ => "暂无待完成的事项。" };
        if (query != new TodoQuery() || !string.IsNullOrWhiteSpace(TaskSearch.Text))
            EmptyTasks.Text = "没有符合条件的待办。";
        EmptyTasks.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RenderCalendar(bool duringDrag = false)
    {
        if ((!duringDrag && TodoDrag.InProgress) || timeline.IsResizing)
            return;
        var monthly = calendarMode == CalendarMode.Month;
        MonthWeekdays.Visibility = TodoDates.Visibility = monthly ? Visibility.Visible : Visibility.Collapsed;
        TimelineHost.Visibility = monthly ? Visibility.Collapsed : Visibility.Visible;
        var first = calendarMode switch
        {
            CalendarMode.Month => Month,
            CalendarMode.Week => TodoPlan.WeekStart(selectedDate, calendarOptions.FirstDay),
            _ => selectedDate,
        };
        var days = calendarMode switch { CalendarMode.Month => DateTime.DaysInMonth(first.Year, first.Month), CalendarMode.Week => 7, _ => 1 };
        var last = first.AddDays(days - 1);
        PreviousMonth.IsEnabled = first > TodoDraft.FirstSupportedDate;
        NextMonth.IsEnabled = last < TodoDraft.LastSupportedDate;
        MonthLabel.Text = calendarMode switch
        {
            CalendarMode.Month => $"{first:yyyy 年 M 月}",
            CalendarMode.Week => $"{first:M 月 d 日} – {last:M 月 d 日}",
            _ => $"{first:M 月 d 日}　{first.ToDateTime(TimeOnly.MinValue).ToString("ddd", CultureInfo.GetCultureInfo("zh-CN"))}",
        };
        var planned = preview is null ? items : items.Where(item => item.Id != preview.Id).Prepend(preview).ToArray();
        if (!monthly)
        {
            timeline.Present(first, days, selectedDate, planned, calendarOptions, DateTime.Now);
            return;
        }
        RenderMonth(first, days, planned);
    }

    private void RenderMonth(DateOnly month, int count, IReadOnlyList<TodoItem> planned)
    {
        var leading = (7 + (int)month.DayOfWeek - (int)calendarOptions.FirstDay) % 7;
        for (var i = 0; i < 7; i++)
            ((TextBlock)MonthWeekdays.Children[i]).Text = "周" + "日一二三四五六"[((int)calendarOptions.FirstDay + i) % 7];
        var scheduled = planned.Where(item => item.SkippedAt is null && (!item.Completed || calendarOptions.ShowCompleted)
            && item.Draft.Date is not null).ToLookup(item => item.Draft.Date!.Value);
        var cells = new DayCell[((leading + count + 6) / 7) * 7];
        for (var index = 0; index < cells.Length; index++)
        {
            var offset = index - leading;
            if (offset < 0 || offset >= count)
            {
                cells[index] = new(null, [], 0, false);
                continue;
            }
            var date = month.AddDays(offset);
            var tasks = scheduled[date].OrderByDescending(item => item == preview || item.Id == spotlight)
                .ThenBy(item => item.Completed).ToArray();
            var entries = tasks.Take(2).Select(item => new TaskRow(item, TimeLabel(item.Draft),
                labels.GetValueOrDefault(item.Draft.CategoryId ?? "")?.Color is int color
                    ? UsageChart.CategoryInk(color) : PriorityBrush(item.Draft.Priority))).ToArray();
            cells[index] = new(date, entries, tasks.Length, date == today);
        }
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
        LayoutWorkspace();
    }

    private void LayoutWorkspace()
    {
        // A calendar can make the vertical scrollbar appear. Use the outer width so
        // that hiding the calendar cannot make the layout immediately switch back.
        var width = TodoScroll.ActualWidth - PageBody.Margin.Left - PageBody.Margin.Right
            - SystemParameters.VerticalScrollBarWidth;
        var wide = width >= (editing ? 720 : 810);
        var height = TodoScroll.ActualHeight;
        TaskList.MaxHeight = wide ? Math.Max(300, height - 286) : double.PositiveInfinity;
        TaskPanel.MinHeight = wide ? Math.Max(0, height - 107) : 0;
        TodoDates.MinHeight = Math.Max(0, height - 256);
        timeline.Height = Math.Max(380, height - 233);
        TaskColumn.MaxWidth = wide ? 640 : double.PositiveInfinity;
        MonthPanel.Visibility = editing && !wide ? Visibility.Collapsed : Visibility.Visible;
        TaskColumn.Width = new(wide ? (editing ? 1.8 : 1.32) : 1, GridUnitType.Star);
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
            query = query with { IncludeHistory = false };
            RenderTasks();
        }
    }

    private void StepMonth(object sender, RoutedEventArgs e)
    {
        if (sender is Button { IsEnabled: false })
            return;
        var direction = ReferenceEquals(sender, PreviousMonth) ? -1 : 1;
        var date = calendarMode == CalendarMode.Month ? selectedDate.AddMonths(direction)
            : selectedDate.AddDays(calendarMode == CalendarMode.Week ? 7 * direction : direction);
        selectedDate = date < TodoDraft.FirstSupportedDate ? TodoDraft.FirstSupportedDate
            : date > TodoDraft.LastSupportedDate ? TodoDraft.LastSupportedDate : date;
        RenderCalendar();
    }

    private void JumpToToday(object sender, RoutedEventArgs e)
    {
        selectedDate = today;
        RenderCalendar();
        timeline.CenterTime(DateTime.Now.TimeOfDay.TotalMinutes);
    }

    private void CreateTodo(object sender, RoutedEventArgs e) => OpenQuick(sender, e);

    private void AttachTaskDrag(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
        {
            TodoDrag.Source(button, () => (button.DataContext as TaskRow)?.Item, null, AfterGesture,
                allowHistory: () => sort == TodoSort.Manual);
            SetReorderTarget(button);
        }
    }

    private void OpenTask(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: TaskRow row } button && TodoDrag.CanOpen(button))
            OpenItem(row.Item);
    }

    private void AttachDateDrop(object sender, RoutedEventArgs e)
    {
        if (sender is not Grid button || button.ReadLocalValue(AllowDropProperty) != DependencyProperty.UnsetValue)
            return;
        TodoDrag.Target(button, (state, _) => button.DataContext is DayCell { Date: { } day }
                ? TodoSlot.For(state.Item.Draft, day) : null, (_, _) => HoverDate(button),
            () => { if (hoveredDate == button) StopHover(); },
            (id, slot) => ScheduleRequested?.Invoke(id, slot));
    }

    private void AfterGesture()
    {
        StopHover();
        ReturnToMonth();
        DragCard.Visibility = Visibility.Collapsed;
        timeline.StopScrolling();
        RenderTasks();
        RenderCalendar();
    }

    private void ToggleTask(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskRow row })
            StateRequested?.Invoke(row.Item);
    }

    private void OpenDate(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DayCell { Date: { } date } })
        {
            selectedDate = date;
            RequestSlot(new(date));
        }
    }

    private void SelectCalendarMode(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && Enum.TryParse<CalendarMode>(tag, out var selected))
        {
            calendarMode = selected;
            RenderCalendar();
            if (selected != CalendarMode.Month && (selectedDate == today ||
                selected == CalendarMode.Week && TodoPlan.WeekStart(selectedDate, calendarOptions.FirstDay) == TodoPlan.WeekStart(today, calendarOptions.FirstDay)))
                timeline.CenterTime(DateTime.Now.TimeOfDay.TotalMinutes);
        }
    }
}
