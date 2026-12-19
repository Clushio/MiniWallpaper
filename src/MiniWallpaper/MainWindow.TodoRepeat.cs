using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;

namespace MiniWallpaper;

public partial class MainWindow
{
    private sealed class RepeatSelection(TodoItem? item)
    {
        internal TodoRepeat? Rule = item?.Series?.Rule;
        internal bool Replace;
    }

    private RepeatSelection AddTodoRepeat(Panel body, TodoItem? item, TodoScheduleEditor schedule)
    {
        var selection = new RepeatSelection(item);
        if (item is { Completed: true } || item?.Series?.Advanced == true)
        {
            if (item.Series is { } past)
                body.Children.Add(DrawerNote($"本期记录   {past.Rule.Label}"));
            return selection;
        }
        var button = new Button { Style = (Style)FindResource("FlatButton"), Content = selection.Rule?.Label ?? "不重复" };
        AutomationProperties.SetName(button, "设置重复");
        AddEditorRow(body, "重复", button);
        ComboBox? scope = null;
        if (item?.Series is not null)
        {
            scope = TodoChoice("修改范围", ["仅修改本次", "修改重复规则及后续任务"], 0);
            scope.Margin = new(0, 6, 0, 0);
            scope.SelectionChanged += (_, _) => selection.Replace = scope.SelectedIndex == 1;
            body.Children.Add(scope);
        }
        button.Click += (_, _) =>
        {
            var old = selection.Rule;
            var dialog = new PopupWindow("重复规则", this, 416);
            var panel = new StackPanel();
            dialog.Body.Content = panel;
            var unit = TodoChoice("重复单位", ["不重复", "天", "周", "月", "年"], old is null ? 0 : 1 + (int)old.Unit);
            var interval = TodoTextField("间隔数", (old?.Every ?? 1).ToString(), 3);
            interval.Width = 80;
            interval.Margin = new(0, 0, 8, 0);
            var row = new DockPanel();
            row.Children.Add(interval);
            row.Children.Add(unit);
            AddTodoField(panel, "每隔", row);
            var weekdays = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, Margin = new(0, 10, 0, 0) };
            var days = Enumerable.Range(1, 7).Select(i => (DayOfWeek)(i % 7)).ToArray();
            var checks = days.Select(day =>
            {
                var bit = 1 << (int)day;
                var check = new CheckBox { Content = ClockCulture.DateTimeFormat.GetAbbreviatedDayName(day),
                    Style = (Style)FindResource("DarkCheck"), Margin = new(0, 5, 0, 5),
                    IsChecked = old is { Weekdays: > 0 } ? (old.Weekdays & bit) != 0 : schedule.Date?.DayOfWeek == day };
                weekdays.Children.Add(check);
                return check;
            }).ToArray();
            panel.Children.Add(weekdays);
            var until = TodoDatePicker("重复结束日期", old?.Until);
            var end = new DockPanel();
            var clear = DrawerButton("不限", () => until.SelectedDate = null);
            clear.Margin = new(8, 0, 0, 0);
            DockPanel.SetDock(clear, Dock.Right);
            end.Children.Add(clear);
            end.Children.Add(until);
            var group = new StackPanel();
            AddTodoField(group, "结束日期（含当天）", end);
            group.Children.Add(DrawerNote("从安排日期开始。完成或跳过本期后，自动生成下一期。"));
            panel.Children.Add(group);
            var feedback = TodoFeedback();
            panel.Children.Add(feedback);
            unit.SelectionChanged += (_, _) => Refresh();
            Refresh();
            dialog.SetActions("确定");
            dialog.AcceptRequested += () =>
            {
                TodoRepeat? rule = null;
                if (unit.SelectedIndex > 0)
                {
                    if (!int.TryParse(interval.Text, out var every) || every is < 1 or > 999)
                    {
                        feedback.Text = "请输入 1 到 999 之间的间隔。";
                        return;
                    }
                    var mask = unit.SelectedIndex == 2 ? days.Where((_, i) => checks[i].IsChecked == true).Sum(day => 1 << (int)day) : 0;
                    if (unit.SelectedIndex == 2 && mask == 0)
                    {
                        feedback.Text = "请至少选择一个星期几。";
                        return;
                    }
                    rule = new((RepeatUnit)(unit.SelectedIndex - 1), every, mask,
                        until.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null);
                }
                selection.Rule = rule;
                selection.Replace = rule is not null || item?.Series is not null;
                if (scope is not null)
                {
                    scope.SelectedIndex = 1;
                    scope.IsEnabled = rule == item?.Series?.Rule;
                }
                button.Content = rule?.Label ?? "不重复";
                dialog.DialogResult = true;
            };
            dialog.ShowDialog();

            void Refresh()
            {
                interval.Visibility = group.Visibility = unit.SelectedIndex == 0 ? Visibility.Collapsed : Visibility.Visible;
                weekdays.Visibility = unit.SelectedIndex == 2 ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        return selection;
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
