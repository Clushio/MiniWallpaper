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
            Dispatcher.BeginInvoke(new Action(async () => await ChangeListAsync(null, "已调整顺序", _ => todo.MoveAsync(id, target, after))));
        TodoPage.FilterRequested += ChooseTodoFilter;
        ConfigureLinkedEditor();
        TodoPage.EditRequested += item => ShowTodoEditor(item);
        TodoPage.DateRequested += ShowTodoDate;
        HomePage.TodayTasks.CreateRequested += () => ShowTodoEditor(null, Today);
        HomePage.TodayTasks.EditRequested += item => ShowTodoEditor(item);
        HomePage.TodayTasks.AllRequested += OpenTodoPage;
        TodoPage.StateRequested += async item =>
        {
            if (todo.Items.FirstOrDefault(task => task.Id == item.Id) is { } current
                && current.Completed == item.Completed)
                await ChangeListAsync(item.Id, item.Completed ? "已恢复待办" : "已完成待办", _ => todo.SetCompletedAsync(item.Id, !item.Completed));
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
        TodoPage.ClearNotice();
        var today = Today;
        lastTodoDay = today;
        overdueCount = todo.Items.Count(item => item.IsOverdue(DateTime.Now));
        PruneReminders();
        TodoPage.Present(todo.Items, today, todoError, todo.Labels);
        if (appPage == AppPage.Home && IsVisible && WindowState != WindowState.Minimized)
        {
            UpdateYearTasks();
            HomePage.Year.InvalidateVisual();
        }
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

    private void ShowTodoEditor(TodoItem? item, DateOnly? date = null, Action? back = null, TodoDraft? quick = null)
    {
        CloseLinkedEditor();
        var request = ++drawerRequest;
        var id = item?.Id ?? Guid.NewGuid();
        if (date < TodoDraft.FirstSupportedDate)
            date = null;
        var draft = item?.Draft ?? quick ?? new("", "", date, null, null, TodoPriority.Medium);
        var editor = new TodoEditor(todo, settings.Todo, id, item, draft);
        linkedEditor = TodoPage.IsVisible;
        if (linkedEditor)
        {
            TodoPage.ClearNotice();
            TodoPage.StartEditing(editor.Apply);
            editor.Changed += (updated, rule) =>
            {
                if (request == drawerRequest)
                    TodoPage.ShowDraft(item, id, updated, rule?.Label);
            };
            editor.PublishDraft();
        }
        editor.Cancelled += Finish;
        editor.Saved += () =>
        {
            if (closed || request != drawerRequest) return;
            if (todoError is not null)
            {
                todoError = null;
                PresentTodos();
            }
            if (linkedEditor)
            {
                if (quick is not null) TodoPage.ClearQuick();
                TodoPage.RevealSaved(id, item is null);
                if (todo.Items.Any(t => t.Id == id)) TodoPage.Notify(item is null ? "已创建待办" : "更改已保存");
            }
            Finish();
        };
        if (UsageDrawer.IsOpen) UsageDrawer.SetContent("", editor);
        else UsageDrawer.Open("", editor);
        ArrangeEditor();

        void Finish()
        {
            if (closed || request != drawerRequest) return;
            if (back is not null) back();
            else UsageDrawer.Dismiss();
        }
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
