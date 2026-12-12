using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private readonly TodoService todo;
    private DateOnly? lastTodoDay;
    private string? todoError;

    private void ConfigureTodoPage()
    {
        todo.Changed += PresentTodos;
        TodoPage.ConfigureSort(settings.Todo.Sort);
        TodoPage.SortRequested += sort => ChangeSettings(settings with { Todo = settings.Todo with { Sort = sort } });
        TodoPage.ReorderRequested += (id, target, after) =>
            Dispatcher.BeginInvoke(new Action(async () => await SaveTodoChangeAsync(() => todo.MoveAsync(id, target, after))));
        TodoPage.FilterRequested += ChooseTodoFilter;
        TodoPage.CreateRequested += () => ShowTodoEditor(null);
        TodoPage.EditRequested += item => ShowTodoEditor(item);
        TodoPage.DateRequested += ShowTodoDate;
        HomePage.TodayTasks.CreateRequested += () => ShowTodoEditor(null, Today);
        HomePage.TodayTasks.EditRequested += item => ShowTodoEditor(item);
        HomePage.TodayTasks.AllRequested += OpenTodoPage;
        TodoPage.StateRequested += async item =>
        {
            if (todo.Items.FirstOrDefault(task => task.Id == item.Id) is { } current
                && current.Completed == item.Completed)
                await SaveTodoChangeAsync(() => todo.SetCompletedAsync(item.Id, !item.Completed));
        };
    }

    private async Task LoadTodosAsync()
    {
        try
        {
            await todo.LoadAsync();
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            todoError = "无法读取本地待办。";
            PresentTodos();
        }
    }

    private void PresentTodos()
    {
        if (closed)
            return;
        var today = Today;
        lastTodoDay = today;
        overdueCount = todo.Items.Count(item => item.IsOverdue(DateTime.Now));
        PruneReminders();
        TodoPage.Present(todo.Items, today, todoError, todo.Labels);
        HomePage.TodayTasks.Present(todo.On(today).ToArray(),
            todo.Items.Count(item => !item.Completed && item.Draft.Date is null), overdueCount, todoError);
        if (currentUsageReport is { } report && report.Range == UsagePeriod)
        {
            DisplayUsageTodos(report);
            UpdateUsagePeriodLabel(report.Range);
        }
    }

    private async Task<bool> SaveTodoChangeAsync(Func<Task> save, TextBlock? feedback = null)
    {
        try
        {
            await save();
            if (todoError is not null)
            {
                todoError = null;
                PresentTodos();
            }
            return true;
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            const string message = "无法写入本地待办，请重试。";
            if (feedback is not null)
                feedback.Text = message;
            else
            {
                todoError = message;
                PresentTodos();
            }
            return false;
        }
    }

    private async void ShowTodoDate(DateOnly day)
    {
        await PresentDrawerAsync(TodoDateTitle(day), () =>
        {
            var body = new StackPanel();
            AddDateTodos(body, day, () => ShowTodoDate(day));
            return Task.FromResult(body);
        });
    }

    private static string TodoDateTitle(DateOnly day) =>
        $"{day:M 月 d 日}　{day.ToDateTime(TimeOnly.MinValue).ToString("ddd", ClockCulture)}";

    private void AddDateTodos(Panel panel, DateOnly day, Action reopen)
    {
        var items = todo.On(day).ToArray();
        var pending = items.Where(item => !item.Completed).ToArray();
        var finished = items.Where(item => item.Completed).OrderByDescending(item => item.CompletedAt).ToArray();
        AddSection(panel, "待办事项");
        if (todoError is not null)
            panel.Children.Add(DrawerNote(todoError));
        AddValueRow(panel, "待完成", $"{pending.Length} 项");
        if (pending.Length == 0)
            panel.Children.Add(DrawerNote("当天没有待完成的事项。"));
        var feedback = TodoFeedback();
        var request = drawerRequest;
        foreach (var item in pending)
            AddTaskRow(item);
        if (finished.Length > 0)
        {
            AddSection(panel, "已完成");
            foreach (var item in finished)
                AddTaskRow(item);
        }
        panel.Children.Add(feedback);
        panel.Children.Add(DrawerButton("新建当天待办", () => ShowTodoEditor(null, day, reopen)));

        void AddTaskRow(TodoItem item)
        {
            var row = new DockPanel();
            var action = item.Completed ? "恢复" : "完成";
            var toggle = new Button
            {
                Content = action, Style = (Style)FindResource("FlatButton"),
                Margin = new(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(toggle, $"{action} {item.Draft.Title}");
            DockPanel.SetDock(toggle, Dock.Right);
            row.Children.Add(toggle);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = item.Draft.Title, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = FontWeights.SemiBold });
            var time = TodoView.TimeLabel(item.Draft);
            var details = $"{time}　{PriorityLabel(item.Draft.Priority)}　{item.Draft.Progress}";
            if (item.CompletedAt is { } completed)
                details += $"　完成于 {completed.ToLocalTime():M/d HH:mm}";
            else if (item.IsOverdue(DateTime.Now))
                details = $"逾期　{details}";
            text.Children.Add(DrawerNote(details));
            row.Children.Add(DrawerRow(text, item.Draft.Title, () => ShowTodoEditor(item, back: reopen)));
            panel.Children.Add(row);
            toggle.Click += async (_, _) =>
            {
                toggle.IsEnabled = false;
                var changed = await SaveTodoChangeAsync(() => todo.SetCompletedAsync(item.Id, !item.Completed), feedback);
                if (!closed && request == drawerRequest && changed)
                    reopen();
                else
                    toggle.IsEnabled = true;
            };
        }
    }

    private async void ShowTodoEditor(TodoItem? item, DateOnly? date = null, Action? back = null)
    {
        var id = item?.Id ?? Guid.NewGuid();
        if (date < TodoDraft.FirstSupportedDate)
            date = null;
        var draft = item?.Draft ?? new("", "", date, null, null, TodoPriority.Medium);
        TextBox? focus = null;
        await PresentDrawerAsync(item is null ? "新建待办" : "待办详情", () =>
        {
            var body = new StackPanel();
            var request = drawerRequest;
            var title = TodoTextField("标题", draft.Title, 160);
            focus = title;
            AddTodoField(body, "标题", title);
            var description = TodoTextField("描述（可选）", draft.Description, 4000);
            description.AcceptsReturn = true;
            description.TextWrapping = TextWrapping.Wrap;
            description.MinHeight = 70;
            description.MaxHeight = 155;
            description.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            AddTodoField(body, "描述（可选）", description);

            var schedule = new TodoScheduleEditor(draft, settings.Todo);
            body.Children.Add(schedule);

            var priority = new ComboBox
            {
                ItemsSource = Enum.GetValues<TodoPriority>().Select(PriorityLabel),
                SelectedIndex = (int)draft.Priority, Style = (Style)FindResource("UsageCombo"),
            };
            AutomationProperties.SetName(priority, "优先级");
            AddTodoField(body, "优先级", priority);
            var offset = TodoChoice("开始前提醒", new[] { "使用默认设置" }.Concat(TodoOptions.ReminderOffsets.Select(ReminderOffsetLabel)),
                draft.ReminderOffset is int minutes ? Array.IndexOf(TodoOptions.ReminderOffsets, minutes) + 1 : 0);
            AddTodoField(body, "开始前提醒", offset);
            var labels = AddTodoLabels(body, draft);
            var repeat = AddTodoRepeat(body, item, schedule);
            var steps = AddTodoSteps(body, draft);
            if (item?.SkippedAt is { } skipped)
                body.Children.Add(DrawerNote($"跳过于 {skipped.ToLocalTime():yyyy/M/d HH:mm}"));
            else if (item?.CompletedAt is { } completed)
                body.Children.Add(DrawerNote($"完成于 {completed.ToLocalTime():yyyy/M/d HH:mm}"));
            else if (item?.IsOverdue(DateTime.Now) == true)
            {
                var overdue = DrawerNote("已逾期");
                overdue.Foreground = (Brush)FindResource("WarningInkBrush");
                body.Children.Add(overdue);
            }
            var feedback = TodoFeedback();
            title.TextChanged += (_, _) => feedback.Text = "";
            schedule.Changed += () => feedback.Text = "";
            body.Children.Add(feedback);
            var actions = new WrapPanel { Margin = new(0, 10, 0, 0) };
            var save = new Button { Content = "保存", Style = (Style)FindResource("AccentButton"), Margin = new(0, 0, 8, 0) };
            actions.Children.Add(save);
            if (item is not null)
            {
                var state = new Button
                {
                    Content = item.Completed ? "恢复为待完成" : "标为已完成",
                    Style = (Style)FindResource("FlatButton"), Margin = new(0, 0, 8, 0),
                };
                actions.Children.Add(state);
                state.Click += async (_, _) => await SaveEdits(!item.Completed);
                if (item.Completed && !item.InArchive(DateTimeOffset.Now))
                    AddAction("归档", () => todo.ArchiveAsync(id));
                if (!item.Completed && item.Draft.Date is not null)
                    AddAction("推迟到明天", () => PostponeTodoAsync(item));
                if (!item.Completed && item.Series is { Advanced: false })
                    AddAction("跳过本次", () => todo.SkipAsync(id));
                AddAction("删除…", () => todo.DeleteAsync(id), confirmDelete: true);
            }
            if (back is not null)
            {
                var cancel = new Button { Content = "返回当天", Style = (Style)FindResource("FlatButton") };
                actions.Children.Add(cancel);
                cancel.Click += (_, _) => back();
            }
            body.Children.Add(actions);
            save.Click += async (_, _) => await SaveEdits(null);
            return Task.FromResult(body);

            async Task SaveEdits(bool? completed)
            {
                if (!schedule.ReadTimes(out var first, out var last))
                {
                    feedback.Text = "请输入有效时间，例如 09:30。";
                    return;
                }
                var updated = new TodoDraft(title.Text, description.Text,
                    schedule.Date, first, last, (TodoPriority)priority.SelectedIndex)
                {
                    Steps = steps(),
                    CategoryId = labels.Category, TagIds = [.. labels.Tags],
                    ReminderOffset = offset.SelectedIndex > 0 ? TodoOptions.ReminderOffsets[offset.SelectedIndex - 1] : null,
                };
                if (updated.ValidationError() is { } validation)
                {
                    feedback.Text = validation;
                    return;
                }
                if (repeat.Replace && repeat.Rule is { } rule && (updated.Date is not { } anchor || !rule.Valid(anchor)))
                {
                    feedback.Text = "重复任务需安排日期，结束日期不能早于首次安排。";
                    return;
                }
                await CommitAsync(() => todo.SaveEditorAsync(id, updated, repeat.Replace, repeat.Rule, completed));
            }

            void AddAction(string label, Func<Task> action, bool confirmDelete = false)
            {
                var button = new Button
                {
                    Content = label, Style = (Style)FindResource(confirmDelete ? "DangerButton" : "FlatButton"), Margin = new(0, 4, 8, 0),
                };
                button.Click += async (_, _) =>
                {
                    if (!confirmDelete || PopupWindow.Confirm(this, "删除待办", $"确定删除「{item!.Draft.Title}」？", "删除", destructive: true))
                        await CommitAsync(action);
                };
                actions.Children.Add(button);
            }

            async Task CommitAsync(Func<Task> write)
            {
                body.IsEnabled = false;
                feedback.Text = "";
                var success = await SaveTodoChangeAsync(write, feedback);
                if (!closed && request == drawerRequest && success)
                {
                    if (back is not null)
                        back();
                    else
                        UsageDrawer.Dismiss();
                }
                body.IsEnabled = true;
            }
        });
        if (!closed && focus?.IsVisible == true)
            focus.Focus();
    }

    private static string PriorityLabel(TodoPriority priority) => priority switch
    {
        TodoPriority.High => "高优先级", TodoPriority.Low => "低优先级", _ => "中优先级",
    };

    private TextBox TodoTextField(string name, string value, int maxLength)
    {
        var box = new TextBox { Text = value, MaxLength = maxLength, Style = (Style)FindResource("FlatField") };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private void AddTodoField(Panel panel, string label, FrameworkElement field)
    {
        panel.Children.Add(DrawerNote(label));
        panel.Children.Add(field);
    }

    private TextBlock TodoFeedback()
    {
        var feedback = DrawerNote("");
        feedback.Foreground = (Brush)FindResource("DangerInkBrush");
        feedback.Margin = new(0, 4, 0, 0);
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
        return feedback;
    }
}
