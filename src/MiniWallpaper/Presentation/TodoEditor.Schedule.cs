using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal partial class TodoEditor
{
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private readonly TextBlock reminderValue = new();
    private readonly TextBlock repeatValue = new();
    private readonly TextBlock duration = new();
    private readonly TextBlock dateValue = new();
    private readonly TextBlock timeValue = new();
    private readonly StackPanel clockFields = new();
    private readonly StackPanel shortcuts = Horizontal();
    private readonly StackPanel selectedDay = Horizontal();
    private readonly StackPanel selectedTime = Horizontal();
    private readonly StackPanel editingTime = Horizontal();
    private readonly Dictionary<int, Button> durations = [];
    private TextBox start = null!, end = null!;
    private Button addTime = null!;
    private DockPanel timeSummary = null!;
    private bool changingClock;
    private int? autoDuration;

    private void BuildSchedule()
    {
        var dayRow = new Grid();
        shortcuts.Children.Add(Chip("今天", () => SetDate(Today)));
        shortcuts.Children.Add(Chip("明天", () => SetDate(Today.AddDays(1))));
        var choose = Chip("选日期", DatePage);
        var label = Horizontal();
        label.Children.Add(new TextBlock { Text = "选日期" });
        label.Children.Add(Icon("down", size: 15));
        choose.Content = label;
        shortcuts.Children.Add(choose);
        selectedDay.Children.Add(Dropdown("安排日期", dateValue, DatePage));
        selectedDay.Children.Add(Tool("close", "设为未安排", () => SetDate(null)));
        dayRow.Children.Add(shortcuts);
        dayRow.Children.Add(selectedDay);
        Schedule.Children.Add(Property("date", "日期", dayRow));

        addTime = Summary("clock", "时间", "添加时段", new TextBlock { Text = "添加时段", Foreground = Ink("SecondaryInkBrush") }, ExpandClock);
        Schedule.Children.Add(addTime);
        selectedTime.Children.Add(Dropdown("编辑时段", timeValue, ExpandClock));
        selectedTime.Children.Add(Tool("close", "清除时段，保留日期", ClearTime));
        duration.Foreground = Ink("SecondaryInkBrush");
        duration.VerticalAlignment = VerticalAlignment.Center;
        duration.FontSize = 12;
        editingTime.Children.Add(duration);
        var done = ButtonFor("完成", FinishClock);
        done.Foreground = Ink("AccentBrush");
        done.Margin = new(10, 0, 0, 0);
        editingTime.Children.Add(done);
        editingTime.Children.Add(Tool("close", "清除时段", ClearTime));
        var timeRow = new Grid();
        timeRow.Children.Add(selectedTime);
        timeRow.Children.Add(editingTime);
        timeSummary = Property("clock", "时间", timeRow);
        Schedule.Children.Add(timeSummary);
        var fields = new Grid();
        fields.ColumnDefinitions.Add(new());
        fields.ColumnDefinitions.Add(new() { Width = new(28) });
        fields.ColumnDefinitions.Add(new());
        var left = TodoScheduleEditor.ClockField(this, "开始时间", original.Start, out start, compact: true);
        var right = TodoScheduleEditor.ClockField(this, "结束时间", original.End, out end, compact: true);
        var arrow = Icon("arrow");
        Grid.SetColumn(arrow, 1);
        Grid.SetColumn(right, 2);
        fields.Children.Add(left);
        fields.Children.Add(arrow);
        fields.Children.Add(right);
        clockFields.Children.Add(fields);
        var presets = new UniformGrid { Rows = 1, Margin = new(-3, 6, 0, 5) };
        foreach (var n in TodoOptions.Durations)
        {
            var button = Chip($"{n} 分钟", () =>
            {
                if (Parse(start) is not { } begin) return;
                autoDuration = n;
                SetClock(begin, begin.AddMinutes(n));
            });
            durations[n] = button;
            presets.Children.Add(button);
        }
        clockFields.Children.Add(presets);
        clockFields.Visibility = Visibility.Collapsed;
        Schedule.Children.Add(clockFields);
        start.TextChanged += (_, _) =>
        {
            if (changingClock) return;
            if (autoDuration is { } length && Parse(start) is { } from)
                SetClock(from, EndTime(from, length));
            else Refresh();
        };
        end.TextChanged += (_, _) =>
        {
            if (changingClock) return;
            autoDuration = null;
            Refresh();
        };
        Schedule.Children.Add(Summary("bell", "提醒", "开始前提醒", reminderValue, ReminderPage));
        Schedule.Children.Add(Summary("repeat", "重复", "设置重复", repeatValue, RepeatPage,
            item?.Completed != true && item?.Series?.Advanced != true));
    }

    private Button Dropdown(string label, TextBlock text, Action open)
    {
        var button = ButtonFor(label, open);
        var value = Horizontal();
        text.Foreground = Ink("AccentBrush");
        text.VerticalAlignment = VerticalAlignment.Center;
        text.Margin = new(0, 0, 4, 0);
        value.Children.Add(text);
        value.Children.Add(Icon("down", "AccentBrush", 15));
        button.Content = value;
        return button;
    }

    private static string DateLabel(DateOnly day)
    {
        var relative = day == Today ? "今天 · " : day == Today.AddDays(1) ? "明天 · " : day == Today.AddDays(-1) ? "昨天 · " : "";
        var year = day.Year == Today.Year ? "" : $"{day.Year}年";
        return $"{relative}{year}{day:M月d日} 周{"日一二三四五六"[(int)day.DayOfWeek]}";
    }

    private static TimeOnly? Parse(TextBox field) => TodoScheduleEditor.TryTime(field.Text, out var time) ? time : null;
    private static TimeOnly EndTime(TimeOnly from, int length) =>
        TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(Math.Min(1439, TodoPlan.Minute(from) + length)));
    private int Minutes => Parse(start) is { } a && Parse(end) is { } b ? TodoPlan.Minute(b) - TodoPlan.Minute(a) : 0;

    private string? TimeError()
    {
        if (string.IsNullOrWhiteSpace(start.Text) && string.IsNullOrWhiteSpace(end.Text)) return null;
        if (Parse(start) is null || Parse(end) is null) return "请填写完整的起止时间，例如 09:30。";
        return Minutes <= 0 ? "结束时间须晚于开始时间，且在同一天内。" : null;
    }

    private void UpdateSchedule()
    {
        shortcuts.Visibility = Show(!date.HasValue);
        selectedDay.Visibility = Show(date.HasValue);
        dateValue.Text = date is { } day ? DateLabel(day) : "";
        var open = clockFields.Visibility == Visibility.Visible;
        var empty = !open && start.Text.Length == 0 && end.Text.Length == 0;
        addTime.Visibility = Show(empty);
        timeSummary.Visibility = Show(!empty);
        editingTime.Visibility = Show(open);
        selectedTime.Visibility = Show(!open);
        timeValue.Text = $"{start.Text} – {end.Text}   {Minutes} 分钟";
        duration.Text = Minutes > 0 ? $"{Minutes} 分钟" : "";
        foreach (var (length, button) in durations)
        {
            button.IsEnabled = Parse(start) is { } from && TodoPlan.Minute(from) + length < 1440;
            SelectChip(button, Minutes == length);
        }
        reminderValue.Text = ReminderCaption();
        reminderValue.Foreground = Ink(reminder > 0 ? "AccentBrush" : "SecondaryInkBrush");
        repeatValue.Text = rule is null ? "不重复" : RepeatLabel(rule);
        repeatValue.Foreground = Ink(rule is null ? "SecondaryInkBrush" : "AccentBrush");
    }

    private void SetClock(TimeOnly? from, TimeOnly? to)
    {
        changingClock = true;
        start.Text = $"{from:HH:mm}";
        end.Text = $"{to:HH:mm}";
        changingClock = false;
        Refresh();
    }

    private void ClearTime()
    {
        autoDuration = null;
        clockFields.Visibility = Visibility.Collapsed;
        SetClock(null, null);
    }

    private void ExpandClock()
    {
        clockFields.Visibility = Visibility.Visible;
        if (start.Text.Length == 0 && end.Text.Length == 0)
        {
            date ??= Today;
            var now = DateTime.Now;
            var minutes = date != Today ? 540 : Math.Min(1380, (now.Hour * 2 + now.Minute / 30 + 1) * 30);
            var from = TimeOnly.FromTimeSpan(TimeSpan.FromMinutes(minutes));
            autoDuration = settings.DefaultDuration;
            SetClock(from, EndTime(from, settings.DefaultDuration));
        }
        else Refresh();
        FocusLater(start);
        start.SelectAll();
        clockFields.BringIntoView();
    }

    private void FinishClock()
    {
        if (TimeError() is { } problem) { Error(problem); return; }
        clockFields.Visibility = Visibility.Collapsed;
        SetClock(Parse(start), Parse(end));
    }

    internal void Apply(TodoSlot slot)
    {
        if (Busy) return;
        if (!InWriter) MainPage();
        date = slot.Date;
        if (slot.Start is null) Refresh();
        else
        {
            autoDuration = null;
            clockFields.Visibility = Visibility.Collapsed;
            SetClock(slot.Start, slot.End);
        }
    }

    private void SetDate(DateOnly? day)
    {
        if (day is null && rule is not null)
        {
            MainPage();
            Error("当前待办会重复。请先将重复改为「不重复」，再移除日期。");
            return;
        }
        date = day;
        if (day is null) ClearTime();
        MainPage();
        if (replaceSeries && date > rule?.Until) Error("首次日期晚于重复结束日期，请修改重复规则。");
    }

    private void DatePage()
    {
        Page("选择日期", null, null);
        var choices = new UniformGrid { Rows = 1 };
        choices.Children.Add(Chip("今天", () => SetDate(Today), date == Today));
        choices.Children.Add(Chip("明天", () => SetDate(Today.AddDays(1)), date == Today.AddDays(1)));
        choices.Children.Add(Chip("未安排", () => SetDate(null), date is null));
        Options.Children.Add(choices);
        var days = new Style(typeof(CalendarDayButton), (Style)FindResource("TodoCalendarDay"));
        days.Setters.Add(new Setter(FontSizeProperty, 13d));
        var calendar = new System.Windows.Controls.Calendar
        {
            Style = (Style)FindResource("TodoPopupCalendar"), Language = XmlLanguage.GetLanguage("zh-CN"),
            FirstDayOfWeek = settings.FirstDay, CalendarDayButtonStyle = days, Margin = new(0, 14, 0, 14),
            DisplayDateStart = TodoDraft.FirstSupportedDate.ToDateTime(default),
            DisplayDateEnd = TodoDraft.LastSupportedDate.ToDateTime(default),
            SelectedDate = date?.ToDateTime(default), DisplayDate = (date ?? Today).ToDateTime(default),
        };
        calendar.SelectedDatesChanged += (_, _) =>
        {
            if (calendar.SelectedDate is not { } value) return;
            if (calendar.IsMouseCaptureWithin) Mouse.Capture(null);
            SetDate(DateOnly.FromDateTime(value));
        };
        Options.Children.Add(calendar);
        var input = Field("直接输入日期", date?.ToString("yyyy-MM-dd") ?? "", 10);
        input.ToolTip = "年-月-日";
        var confirm = Chip("确定", () =>
        {
            if (!DateOnly.TryParseExact(input.Text.Trim(), ["yyyy-M-d", "yyyy/M/d"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var day) || day < TodoDraft.FirstSupportedDate || day > TodoDraft.LastSupportedDate)
            { Error("请输入有效日期，例如 2026-12-09。"); return; }
            SetDate(day);
        });
        var row = new DockPanel();
        DockPanel.SetDock(confirm, Dock.Right);
        row.Children.Add(confirm);
        row.Children.Add(input);
        input.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        Options.Children.Add(Labeled("直接输入日期", row));
    }

    private string AlertAt(int offset)
    {
        if (Minutes <= 0 || offset < 0 || Parse(start) is not { } from) return "";
        return (TodoPlan.Minute(from) < offset ? "前一天 " : "") + $"{from.AddMinutes(-offset):HH:mm}";
    }

    private static string OffsetName(int offset) => offset < 0 ? "不提醒" : $"提前 {offset} 分钟";

    private string ReminderCaption()
    {
        var offset = reminder ?? settings.DefaultReminder;
        var at = AlertAt(offset);
        if (reminder is null)
            return at.Length == 0 ? "使用默认设置" : $"{at} · 默认{OffsetName(offset)}";
        if (offset < 0) return "不提醒";
        return at.Length == 0 ? $"{OffsetName(offset)} · 待设时间" : $"{at} · {OffsetName(offset)}";
    }

    private void ReminderPage()
    {
        Page("开始前提醒", null, null);
        foreach (var value in new int?[] { null }.Concat(TodoOptions.ReminderOffsets.Cast<int?>()))
        {
            var offset = value ?? settings.DefaultReminder;
            var name = (value is null ? "默认 · " : "") + OffsetName(offset);
            Options.Children.Add(Choice(name, () =>
            {
                reminder = value;
                MainPage();
                if (value > 0 && Minutes <= 0) ExpandClock();
            }, reminder == value, AlertAt(offset)));
        }
        if (Minutes > 0) return;
        Options.Children.Add(Message("设好时段后，提前提醒才会生效。"));
        Options.Children.Add(Choice("设置时段", () => { MainPage(); ExpandClock(); }));
    }
}
