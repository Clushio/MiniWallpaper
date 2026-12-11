using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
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
        TodoPage.Present(todo.Items, today, todoError);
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
            var details = $"{time}　{PriorityLabel(item.Draft.Priority)}";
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

            var scheduled = new DatePicker
            {
                Language = XmlLanguage.GetLanguage(ClockCulture.IetfLanguageTag),
                FirstDayOfWeek = DayOfWeek.Monday,
                DisplayDateStart = TodoDraft.FirstSupportedDate.ToDateTime(TimeOnly.MinValue),
                DisplayDateEnd = TodoDraft.LastSupportedDate.ToDateTime(TimeOnly.MinValue),
                SelectedDate = draft.Date?.ToDateTime(TimeOnly.MinValue),
                DisplayDate = (draft.Date ?? Today).ToDateTime(TimeOnly.MinValue),
                Style = (Style)FindResource("TodoDateField"),
            };
            AutomationProperties.SetName(scheduled, "安排日期");
            var dateLine = new DockPanel();
            var clearDate = new Button { Content = "设为未安排", Style = (Style)FindResource("FlatButton"), Margin = new(8, 0, 0, 0) };
            DockPanel.SetDock(clearDate, Dock.Right);
            dateLine.Children.Add(clearDate);
            dateLine.Children.Add(scheduled);
            AddTodoField(body, "日期（可选）", dateLine);

            var timeFields = new Grid();
            timeFields.ColumnDefinitions.Add(new());
            timeFields.ColumnDefinitions.Add(new() { Width = new(8) });
            timeFields.ColumnDefinitions.Add(new());
            var start = TodoTextField("开始时间", draft.Start?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "", 5);
            var end = TodoTextField("结束时间", draft.End?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "", 5);
            var startField = new StackPanel();
            var endField = new StackPanel();
            AddTodoField(startField, "开始时间", start);
            AddTodoField(endField, "结束时间", end);
            Grid.SetColumn(endField, 2);
            timeFields.Children.Add(startField);
            timeFields.Children.Add(endField);
            AddTodoField(body, "时间段（可选，HH:mm）", timeFields);
            AutomationProperties.SetHelpText(start, "开始时间，格式 HH:mm");
            AutomationProperties.SetHelpText(end, "结束时间，格式 HH:mm");
            clearDate.Click += (_, _) =>
            {
                scheduled.SelectedDate = null;
                start.Clear();
                end.Clear();
            };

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
            if (item?.CompletedAt is { } completed)
                body.Children.Add(DrawerNote($"完成于 {completed.ToLocalTime():yyyy/M/d HH:mm}"));
            else if (item?.IsOverdue(DateTime.Now) == true)
            {
                var overdue = DrawerNote("已逾期");
                overdue.Foreground = (Brush)FindResource("WarningInkBrush");
                body.Children.Add(overdue);
            }
            var feedback = TodoFeedback();
            title.TextChanged += (_, _) => feedback.Text = "";
            start.TextChanged += (_, _) => feedback.Text = "";
            end.TextChanged += (_, _) => feedback.Text = "";
            scheduled.SelectedDateChanged += (_, _) => feedback.Text = "";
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
                state.Click += async (_, _) => await CommitAsync(() => todo.SetCompletedAsync(id, !item.Completed));
                if (item.Completed && !item.InArchive(DateTimeOffset.Now))
                    AddAction("归档", () => todo.ArchiveAsync(id));
                if (!item.Completed && item.Draft.Date is not null)
                    AddAction("推迟到明天", () => PostponeTodoAsync(item));
                AddAction("删除…", () => todo.DeleteAsync(id), confirmDelete: true);
            }
            if (back is not null)
            {
                var cancel = new Button { Content = "返回当天", Style = (Style)FindResource("FlatButton") };
                actions.Children.Add(cancel);
                cancel.Click += (_, _) => back();
            }
            body.Children.Add(actions);
            save.Click += async (_, _) =>
            {
                if (!TryTodoTime(start.Text, out var first) || !TryTodoTime(end.Text, out var last))
                {
                    feedback.Text = "请输入有效时间，例如 09:30。";
                    return;
                }
                var updated = new TodoDraft(title.Text, description.Text,
                    scheduled.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null, first, last, (TodoPriority)priority.SelectedIndex)
                {
                    ReminderOffset = offset.SelectedIndex > 0 ? TodoOptions.ReminderOffsets[offset.SelectedIndex - 1] : null,
                };
                if (updated.ValidationError() is { } validation)
                {
                    feedback.Text = validation;
                    return;
                }
                await CommitAsync(() => todo.SaveAsync(id, updated));
            };
            return Task.FromResult(body);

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

    private static bool TryTodoTime(string text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!TimeOnly.TryParseExact(text.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
            return false;
        time = value;
        return true;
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
