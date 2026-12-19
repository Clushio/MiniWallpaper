using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal partial class TodoEditor
{
    private TextBox Field(string name, string value, int length)
    {
        var field = new TextBox { Style = (Style)FindResource("FlatField"), Text = value, MaxLength = length };
        AutomationProperties.SetName(field, name);
        return field;
    }

    private DockPanel Labeled(string name, FrameworkElement element)
    {
        var row = new DockPanel { MinHeight = 46, Margin = new(0, 4, 0, 4) };
        row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Width = 106 });
        element.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(element);
        return row;
    }

    private DatePicker Picker(string name, DateOnly value)
    {
        var box = new DatePicker
        {
            Language = XmlLanguage.GetLanguage("zh-CN"), FirstDayOfWeek = settings.FirstDay,
            DisplayDateStart = TodoDraft.FirstSupportedDate.ToDateTime(default),
            DisplayDateEnd = TodoDraft.LastSupportedDate.ToDateTime(default),
            Style = (Style)FindResource("TodoDateField"),
            SelectedDate = value.ToDateTime(default), DisplayDate = value.ToDateTime(default),
        };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private static string RepeatLabel(TodoRepeat repeat) =>
        repeat.Weekdays == 0 ? repeat.Label : repeat.Label.Replace("周 ", "周");

    private void RepeatPage()
    {
        var selected = rule is null ? 0 : 1 + (int)rule.Unit;
        var updateAll = replaceSeries;
        var initial = date ?? Today;
        var startDay = Picker("首次日期", initial);
        var every = Field("间隔数", (rule?.Every ?? 1).ToString(), 3);
        every.Width = 68;
        every.Margin = new(12, 0, 12, 0);
        var suffix = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        var interval = Horizontal();
        interval.HorizontalAlignment = HorizontalAlignment.Right;
        interval.Children.Add(new TextBlock { Text = "每", VerticalAlignment = VerticalAlignment.Center });
        interval.Children.Add(every);
        interval.Children.Add(suffix);
        var week = new UniformGrid { Rows = 1, Margin = new(0, 8, 0, 12) };
        var mask = rule is { Weekdays: > 0 } ? rule.Weekdays : 1 << (int)initial.DayOfWeek;
        var daysChanged = rule is { Weekdays: > 0 };
        var limited = rule?.Until != null;
        var until = Picker("重复结束日期", rule?.Until ?? initial);
        var endRow = new DockPanel();
        var limit = Chip("不限  ▾", null);
        limit.HorizontalAlignment = HorizontalAlignment.Right;
        var clear = Tool("close", "设为不限", null);
        DockPanel.SetDock(clear, Dock.Right);
        endRow.Children.Add(clear);
        endRow.Children.Add(until);
        var endPanel = new Grid();
        endPanel.Children.Add(limit);
        endPanel.Children.Add(endRow);
        var summary = Message("");
        var fields = new StackPanel { Margin = new(0, 12, 0, 0) };
        fields.Children.Add(Labeled("首次日期", startDay));
        fields.Children.Add(Labeled("重复间隔", interval));
        var weekLabel = new TextBlock { Text = "重复日 · 可多选", FontSize = 12, Foreground = Ink("SecondaryInkBrush") };
        fields.Children.Add(weekLabel);
        fields.Children.Add(week);
        fields.Children.Add(Labeled("结束日期", endPanel));
        var scope = Segments(["仅修改本次", "本次及后续"], updateAll ? 1 : 0, i => updateAll = i == 1);
        var scopeRow = Labeled("修改范围", scope);
        limit.Click += (_, _) =>
        {
            limited = true;
            if (until.SelectedDate < startDay.SelectedDate) until.SelectedDate = startDay.SelectedDate;
            Update();
            until.IsDropDownOpen = true;
        };
        clear.Click += (_, _) => { limited = false; Update(); };
        Page("重复规则", "确定", ApplyRule);
        Options.Children.Add(Segments(["不重复", "每天", "每周", "每月", "每年"], selected, i => { selected = i; Update(); }));
        Options.Children.Add(fields);
        Options.Children.Add(scopeRow);
        Options.Children.Add(summary);
        for (var i = 0; i < 7; i++)
        {
            var day = ((int)settings.FirstDay + i) % 7;
            var button = Chip("日一二三四五六"[day].ToString(), () =>
            {
                daysChanged = true;
                mask ^= 1 << day;
                Update();
            });
            button.Tag = day;
            AutomationProperties.SetName(button, "周" + button.Content);
            week.Children.Add(button);
        }
        startDay.SelectedDateChanged += (_, _) =>
        {
            if (!daysChanged && startDay.SelectedDate is { } anchor) mask = 1 << (int)anchor.DayOfWeek;
            Update();
        };
        every.TextChanged += (_, _) => Update();
        until.SelectedDateChanged += (_, _) => Update();
        Update();

        TodoRepeat? ReadRule()
        {
            if (selected == 0) return null;
            int.TryParse(every.Text, out var frequency);
            return new((RepeatUnit)(selected - 1), frequency, selected == 2 ? mask : 0,
                limited && until.SelectedDate is { } last ? DateOnly.FromDateTime(last) : null);
        }

        void Update()
        {
            var next = ReadRule();
            var anchor = DateOnly.FromDateTime(startDay.SelectedDate ?? initial.ToDateTime(default));
            fields.Visibility = Show(next is not null);
            suffix.Text = " 天周月年"[selected].ToString();
            weekLabel.Visibility = week.Visibility = Show(selected == 2);
            foreach (Button day in week.Children) SelectChip(day, (mask & 1 << (int)day.Tag) != 0);
            limit.Visibility = Show(!limited);
            endRow.Visibility = Show(limited);
            var changedRule = item?.Series is not null && next != item.Series.Rule;
            scopeRow.Visibility = Show(item?.Series is not null && !changedRule);
            var error = next is null ? "" : next.Every is < 1 or > 999 ? "重复间隔需要填 1 至 999 之间的整数。"
                : selected == 2 && mask == 0 ? "请至少选择一个星期几。"
                : startDay.SelectedDate is null ? "请选择首次日期。"
                : limited && (next.Until is null || next.Until < anchor) ? "结束日期不能早于首次日期。" : "";
            var text = (TextBlock)summary.Child;
            text.Text = error.Length > 0 ? error : (next is null ? "这条待办只安排一次。" : $"{DateLabel(anchor)}开始，{RepeatLabel(next)}。")
                + (changedRule ? "修改规则将影响本次及后续任务。" : "");
            text.Foreground = Ink(error.Length > 0 ? "DangerInkBrush" : "SecondaryInkBrush");
            Primary.IsEnabled = error.Length == 0;
        }

        void ApplyRule()
        {
            rule = ReadRule();
            replaceSeries = item?.Series is null ? rule is not null : updateAll || rule != item.Series.Rule;
            if (rule is not null && startDay.SelectedDate is { } anchor) date = DateOnly.FromDateTime(anchor);
            MainPage();
        }
    }
}
