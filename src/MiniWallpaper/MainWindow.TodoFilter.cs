using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;

namespace MiniWallpaper;

public partial class MainWindow
{
    private void ChooseTodoFilter(TodoQuery current)
    {
        var popup = new PopupWindow("筛选待办", this, 370);
        var panel = new StackPanel();
        popup.Body.Content = panel;
        var categories = todo.Labels.Where(label => !label.IsTag).ToArray();
        var tags = todo.Labels.Where(label => label.IsTag).ToArray();
        var category = TodoChoice("待办分类", new[] { "全部分类", "未分类" }.Concat(categories.Select(c => c.Name)),
            current.Category is null ? 0 : 2 + Array.FindIndex(categories, c => c.Id == current.Category));
        var tag = TodoChoice("待办标签", new[] { "全部标签" }.Concat(tags.Select(t => t.Name)),
            1 + Array.FindIndex(tags, t => t.Id == current.Tag));
        var priority = TodoChoice("筛选优先级", new[] { "全部优先级" }.Concat(Enum.GetValues<TodoPriority>().Select(PriorityLabel)),
            current.Priority is { } value ? (int)value + 1 : 0);
        var state = TodoChoice("完成状态", ["沿用当前列表", "全部状态（含归档）", "待完成", "已完成", "逾期", "归档"],
            current.IncludeHistory ? 1 : 0);
        var date = TodoDatePicker("筛选日期", current.Date);
        AddTodoField(panel, "分类", category);
        AddTodoField(panel, "标签", tag);
        AddTodoField(panel, "优先级", priority);
        AddTodoField(panel, "完成状态", state);
        AddTodoField(panel, "安排日期", date);
        panel.Children.Add(DrawerButton("清除筛选", () =>
        {
            TodoPage.ResetFilter();
            popup.Close();
        }));
        popup.SetActions("应用");
        if (popup.ShowDialog() != true)
            return;
        TodoPage.ApplyFilter(new TodoQuery(
            category.SelectedIndex switch { 0 => null, 1 => "", var index => categories[index - 2].Id },
            tag.SelectedIndex > 0 ? tags[tag.SelectedIndex - 1].Id : null,
            priority.SelectedIndex > 0 ? (TodoPriority)(priority.SelectedIndex - 1) : null,
            date.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null,
            state.SelectedIndex == 1), state.SelectedIndex);
    }

    private DatePicker TodoDatePicker(string name, DateOnly? date)
    {
        var picker = new DatePicker
        {
            Language = XmlLanguage.GetLanguage("zh-CN"), Style = (Style)FindResource("TodoDateField"),
            FirstDayOfWeek = settings.Todo.FirstDay, SelectedDate = date?.ToDateTime(TimeOnly.MinValue),
            DisplayDateStart = TodoDraft.FirstSupportedDate.ToDateTime(TimeOnly.MinValue),
            DisplayDateEnd = TodoDraft.LastSupportedDate.ToDateTime(TimeOnly.MinValue),
        };
        AutomationProperties.SetName(picker, name);
        return picker;
    }
}
