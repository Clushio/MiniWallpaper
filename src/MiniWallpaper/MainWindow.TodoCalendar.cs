using System.Windows;
using System.Windows.Controls;
using MiniWallpaper.Todo;

namespace MiniWallpaper;

public partial class MainWindow
{
    private ComboBox todoDefaultDuration = null!;
    private ComboBox todoGridInterval = null!;
    private ComboBox todoWeekStart = null!;
    private CheckBox todoShowCompleted = null!;

    private void ConfigureTodoCalendar()
    {
        TodoPage.CompletedVisibilityRequested += show =>
        {
            var options = settings.Todo with { ShowCompleted = show };
            ChangeSettings(settings with { Todo = options });
            todoShowCompleted.IsChecked = show;
            TodoPage.ApplyCalendarOptions(options);
        };
        TodoPage.ScheduleRequested += (id, slot) => Dispatcher.BeginInvoke(() => ApplyTodoSchedule(id, slot));
        AddSection(TodoCalendarSettings, "待办日历");
        todoDefaultDuration = TodoChoice("拖入时间轴的默认任务时长", TodoOptions.Durations.Select(minutes => $"{minutes} 分钟"), 0);
        todoGridInterval = TodoChoice("辅助刻度间隔", TodoOptions.Intervals.Select(minutes => $"{minutes} 分钟"), 0);
        todoWeekStart = TodoChoice("周视图起始日", Enum.GetValues<DayOfWeek>().Select(ClockCulture.DateTimeFormat.GetDayName), 1);
        AddTodoField(TodoCalendarSettings, "拖入时间轴的默认任务时长", todoDefaultDuration);
        AddTodoField(TodoCalendarSettings, "辅助刻度间隔", todoGridInterval);
        AddTodoField(TodoCalendarSettings, "周视图起始日", todoWeekStart);
        todoShowCompleted = new CheckBox { Content = "在待办日历显示已完成任务", Margin = new(0, 10, 0, 0) };
        TodoCalendarSettings.Children.Add(todoShowCompleted);
        var message = DrawerNote("");
        TodoCalendarSettings.Children.Add(DrawerButton("保存日历设置", () =>
        {
            var old = settings.Todo;
            var options = old with
            {
                DefaultDuration = TodoOptions.Durations[todoDefaultDuration.SelectedIndex],
                GridInterval = TodoOptions.Intervals[todoGridInterval.SelectedIndex],
                FirstDay = (DayOfWeek)todoWeekStart.SelectedIndex,
                ShowCompleted = todoShowCompleted.IsChecked == true,
            };
            ChangeSettings(settings with { Todo = options });
            TodoPage.ApplyCalendarOptions(options);
            message.Text = settingsDirty ? "暂时无法保存日历设置。" : "日历设置已保存。";
        }));
        TodoCalendarSettings.Children.Add(message);
        TodoPage.ApplyCalendarOptions(settings.Todo);
        UpdateTodoCalendarPreferences();
    }

    private async void ApplyTodoSchedule(Guid id, TodoSlot slot)
    {
        if (closed || exitRequested || todo.Items.FirstOrDefault(item => item.Id == id) is not { Completed: false } task
            || (task.Draft.Date == slot.Date && task.Draft.Start == slot.Start && task.Draft.End == slot.End))
            return;
        var conflicts = TodoPlan.Conflicts(todo.Items, id, slot);
        if (conflicts.Length > 0)
        {
            var names = string.Join("、", conflicts.Take(3).Select(item => item.Draft.Title));
            if (!Presentation.PopupWindow.Confirm(this, "时间冲突", $"这段时间与「{names}」重叠。仍要安排吗？", "继续安排"))
                return;
        }
        if (await ChangeListAsync(id, "已调整安排", _ => todo.RescheduleAsync(id, slot.Date, slot.Start, slot.End)))
            TodoPage.RevealSaved(id, false);
    }

    private void UpdateTodoCalendarPreferences()
    {
        var options = settings.Todo;
        todoDefaultDuration.SelectedIndex = Array.IndexOf(TodoOptions.Durations, options.DefaultDuration);
        todoGridInterval.SelectedIndex = Array.IndexOf(TodoOptions.Intervals, options.GridInterval);
        todoWeekStart.SelectedIndex = (int)options.FirstDay;
        todoShowCompleted.IsChecked = options.ShowCompleted;
    }
}
