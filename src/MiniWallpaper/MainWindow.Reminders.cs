using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private readonly DispatcherTimer reminderTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(15) };
    private readonly Dictionary<Guid, long> visibleReminders = [];
    private ReminderService reminders = null!;
    private WindowsTodoToast? windowsTodoToast;
    private PopupWindow? reminderPopup;
    private DateTimeOffset reminderPopupExpires;
    private IReadOnlyList<TodoReminder> trayReminders = [];
    private Task todoLoad = Task.CompletedTask;
    private int overdueCount;

    private void ConfigureReminders()
    {
        reminders = new(todo, DateTimeOffset.UtcNow);
        reminderTimer.Tick += (_, _) => CheckReminders();
        if (Application.Current is App)
            windowsTodoToast = new(action => Dispatcher.BeginInvoke(() => HandleReminderAction(action)));
    }

    private void StartReminders()
    {
        if (settings.Todo.RemindersEnabled)
            RegisterTodoToast();
        reminderTimer.Start();
        CheckReminders();
    }

    private void RegisterTodoToast()
    {
        if (windowsTodoToast is not null)
            TodoReminderStatus.Text = windowsTodoToast.Register() ? "" : "Windows 通知暂不可用，将使用应用提醒。";
    }

    private void StopReminders()
    {
        reminderTimer.Stop();
        reminderPopup?.Close();
        windowsTodoToast?.Dispose();
    }

    private async void CheckReminders()
    {
        if (closed || exitRequested || !todoLoad.IsCompleted)
            return;
        var now = DateTimeOffset.Now;
        if (reminderPopup is not null && now >= reminderPopupExpires)
            reminderPopup.Close();
        TodoPage.MoveClock(now.DateTime);
        var count = todo.Items.Count(item => item.IsOverdue(now.DateTime));
        if (lastTodoDay != Today || count != overdueCount)
            PresentTodos();
        try
        {
            var due = await reminders.CheckAsync(settings.Todo, now.ToUniversalTime(), TimeZoneInfo.Local);
            if (due.Count == 0 || closed || exitRequested || !settings.Todo.RemindersEnabled)
                return;
            foreach (var item in due)
                visibleReminders[item.Item.Id] = item.Token;
            var delivery = windowsTodoToast?.Show(due, now, TimeZoneInfo.Local) ?? TodoToastDelivery.Unavailable;
            if (delivery == TodoToastDelivery.Unavailable || (delivery == TodoToastDelivery.Disabled && IsActive))
                DeliverFallback(due);
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            TodoReminderStatus.Text = "暂时无法读取提醒。";
        }
    }

    private void PruneReminders()
    {
        var expired = visibleReminders.Where(pair => !todo.Items.Any(item => item.Id == pair.Key && !item.Completed
            && item.SnoozeUntil is null && item.LastReminderAt?.UtcTicks == pair.Value)).Select(pair => pair.Key).ToArray();
        foreach (var id in expired)
        {
            visibleReminders.Remove(id);
            windowsTodoToast?.Remove(id);
        }
        if (expired.Length > 0)
        {
            windowsTodoToast?.RemoveSummary();
            reminderPopup?.Close();
        }
        if (trayReminders.Any(reminder => expired.Contains(reminder.Item.Id)))
            ClearTodoTrayReminder();
    }

    private void DeliverFallback(IReadOnlyList<TodoReminder> due)
    {
        var message = due.Count == 1
            ? (due[0].Overdue ? "已逾期　" : "") + due[0].Item.Draft.Title + "　" + TodoView.TimeLabel(due[0].Item.Draft)
            : TodoReminder.Summary(due);
        if (!IsActive && TryTodoTrayNotice(message))
            trayReminders = due;
        else
            ShowInAppReminder(due);
    }

    private bool TryTodoTrayNotice(string message)
    {
        if (!trayRegistered || mainWindowSource is null)
            return false;
        try { return NativeMethods.SetTodoTrayNotice(mainWindowSource.Handle, "MiniWallpaper", message); }
        catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException)
        {
            return false;
        }
    }

    private void OpenTodoTrayReminder()
    {
        if (trayReminders.Count == 0)
            return;
        var due = trayReminders;
        trayReminders = [];
        ShowInAppReminder(due);
    }

    private void ClearTodoTrayReminder()
    {
        if (trayReminders.Count > 0)
        {
            trayReminders = [];
            _ = TryTodoTrayNotice("");
        }
    }

    private void ShowInAppReminder(IReadOnlyList<TodoReminder> due)
    {
        reminderPopup?.Close();
        var task = due[0];
        var summary = due.Count > 1;
        var popup = new PopupWindow("待办提醒", null, 420)
        {
            ShowActivated = false, Topmost = true, WindowStartupLocation = WindowStartupLocation.Manual,
        };
        var area = SystemParameters.WorkArea;
        popup.Left = Math.Max(area.Left, area.Right - popup.Width - 16);
        popup.Top = Math.Max(area.Top, area.Bottom - 184);
        popup.Loaded += (_, _) => popup.Top = Math.Max(area.Top, area.Bottom - popup.ActualHeight - 16);
        reminderPopup = popup;
        reminderPopupExpires = DateTimeOffset.Now.AddSeconds(25);
        popup.Closed += (_, _) => reminderPopup = null;
        var panel = PopupWindow.Describe(summary ? TodoReminder.Summary(due) : task.Item.Draft.Title,
            summary ? string.Join("、", due.Take(3).Select(item => item.Item.Draft.Title))
                : $"{(task.Overdue ? "已逾期" : task.Snoozed ? "稍后提醒" : "任务提醒")}　{TodoView.TimeLabel(task.Item.Draft)}");
        var actions = new WrapPanel();
        panel.Children.Add(actions);
        AddAction("打开待办", summary ? "today" : "open");
        if (!summary)
        {
            var delay = TodoChoice("稍后提醒时长", TodoOptions.SnoozeMinutes.Select(value => $"{value} 分钟"), 1);
            panel.Children.Insert(2, delay);
            AddAction("稍后提醒", "snooze", () => TodoOptions.SnoozeMinutes[Math.Max(0, delay.SelectedIndex)]);
            AddAction("推迟到明天", "tomorrow");
            AddAction("完成任务", "complete");
        }
        popup.Body.Content = panel;
        popup.Show();

        void AddAction(string label, string name, Func<int>? delay = null)
        {
            var button = DrawerButton(label, () =>
            {
                popup.Close();
                HandleReminderAction(new(name, task.Item.Id, task.Token, delay?.Invoke() ?? 10));
            });
            button.Margin = new(0, 8, 6, 0);
            actions.Children.Add(button);
        }
    }

    private async void HandleReminderAction(TodoToastAction action)
    {
        await todoLoad;
        if (closed || exitRequested)
            return;
        if (action.Name == "today")
        {
            OpenTodoPage();
            ShowControls();
            return;
        }
        var item = todo.Items.FirstOrDefault(task => task.Id == action.Id);
        if (item is null)
            return;
        if (action.Name == "open")
        {
            OpenTodoPage();
            ShowControls();
            ShowTodoEditor(item);
            return;
        }
        if (item.Completed || item.LastReminderAt?.UtcTicks != action.Token || item.SnoozeUntil is not null)
            return;
        switch (action.Name)
        {
            case "complete":
                await SaveTodoChangeAsync(() => todo.SetCompletedAsync(item.Id, true));
                break;
            case "tomorrow":
                await SaveTodoChangeAsync(() => PostponeTodoAsync(item));
                break;
            case "snooze":
                await SaveTodoChangeAsync(() => todo.SnoozeAsync(item.Id, DateTimeOffset.UtcNow.AddMinutes(action.Delay), action.Token));
                break;
        }
    }

    private Task PostponeTodoAsync(TodoItem item) =>
        todo.RescheduleAsync(item.Id, Today.AddDays(1), item.Draft.Start, item.Draft.End);

    private void OpenTodoPage()
    {
        TodoPage.ResetFilter();
        TodoPageNav.IsChecked = true;
        SwitchPage(AppPage.Todo);
    }

    private void UpdateTodoReminderPreferences()
    {
        var options = settings.Todo;
        TodoReminderEnabled.IsChecked = options.RemindersEnabled;
        TodoReminderOffset.ItemsSource = TodoOptions.ReminderOffsets.Select(ReminderOffsetLabel);
        TodoReminderOffset.SelectedIndex = Array.IndexOf(TodoOptions.ReminderOffsets, options.DefaultReminder);
        TodoQuietEnabled.IsChecked = options.QuietEnabled;
        TodoQuietStart.Text = $"{options.QuietStart / 60:00}:{options.QuietStart % 60:00}";
        TodoQuietEnd.Text = $"{options.QuietEnd / 60:00}:{options.QuietEnd % 60:00}";
    }

    private void SaveTodoReminderPreferences(object sender, RoutedEventArgs e)
    {
        var options = settings.Todo;
        var quiet = TodoQuietEnabled.IsChecked == true;
        if (!TodoScheduleEditor.TryTime(TodoQuietStart.Text, out var start) || !TodoScheduleEditor.TryTime(TodoQuietEnd.Text, out var end)
            || start is null || end is null || start == end)
        {
            TodoPreferencesFeedback.Text = "请输入不同的免打扰开始与结束时间，可跨午夜。";
            return;
        }
        var offset = TodoOptions.ReminderOffsets[Math.Max(0, TodoReminderOffset.SelectedIndex)];
        ChangeSettings(settings with { Todo = options with { RemindersEnabled = TodoReminderEnabled.IsChecked == true,
            DefaultReminder = offset, QuietEnabled = quiet,
            QuietStart = start.Value.Hour * 60 + start.Value.Minute, QuietEnd = end.Value.Hour * 60 + end.Value.Minute } });
        TodoPreferencesFeedback.Text = settingsDirty ? "暂时无法保存提醒设置。" : "提醒设置已保存。";
        if (settings.Todo.RemindersEnabled)
            RegisterTodoToast();
        else
        {
            windowsTodoToast?.Clear();
            ClearTodoTrayReminder();
            reminderPopup?.Close();
            visibleReminders.Clear();
        }
        CheckReminders();
    }

    private static string ReminderOffsetLabel(int offset) => offset < 0 ? "不提醒" : $"提前 {offset} 分钟";

    private ComboBox TodoChoice(string name, IEnumerable<string> values, int selected)
    {
        var box = new ComboBox { ItemsSource = values, SelectedIndex = selected, Style = (Style)FindResource("UsageCombo") };
        AutomationProperties.SetName(box, name);
        return box;
    }
}
