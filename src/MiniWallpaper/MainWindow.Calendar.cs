using System.Windows;
using System.Windows.Media;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private static readonly Brush[] CalendarFills =
    [
        UsageChart.ChartBrush("CalendarEmptyBrush"), UsageChart.ChartBrush("CalendarLowBrush"),
        UsageChart.ChartBrush("CalendarMediumBrush"), UsageChart.ChartBrush("CalendarHighBrush"), UsageChart.ChartBrush("CalendarPeakBrush"),
    ];
    private IReadOnlyList<CalendarCell> calendarCells = [];

    private sealed record CalendarCell(DateOnly? Day, string Date, string Time, string UsageDetail, Brush Fill,
        bool Today, bool HasUsage, int TodoCount)
    {
        public bool HasDay => Day.HasValue;
        public string Detail => TodoCount > 0 ? $"{UsageDetail}，{TodoCount} 项待办" : UsageDetail;
        internal static CalendarCell Empty { get; } = new(null, "", "", "", Brushes.Transparent, false, false, 0);
    }

    private sealed record WeekTodoCell(DateOnly Day, int Count, bool Today, bool HasWeeklyTasks)
    {
        public string Weekday => Day.ToString("ddd", ClockCulture);
        public string Date => $"{Day:M/d}";
        public string Pending => Count > 0 ? $"{Count} 项待办" : "";
        public string Detail => $"{Day:M 月 d 日}，{Count} 项待办";
    }

    private void DisplayCalendar(UsageReport report)
    {
        var today = Today;
        var counts = todo.PendingCounts(report.Range.FirstDay, report.Range.Days);
        var cells = report.Calendar().Select(day => day is null ? CalendarCell.Empty :
            new CalendarCell(
                day.Date, day.Date.Day.ToString(),
                day.Date <= today ? CompactDuration(day.Duration) : "", $"{day.Date:M 月 d 日}　{UsageChart.FormatDuration(day.Duration)}",
                CalendarFills[day.Duration.TotalHours switch { <= 0 => 0, <= 1 => 1, <= 3 => 2, <= 6 => 3, _ => 4 }],
                day.Date == today, day.Duration > TimeSpan.Zero, counts.GetValueOrDefault(day.Date))).ToArray();
        if (!calendarCells.SequenceEqual(cells))
            CalendarDays.ItemsSource = calendarCells = cells;
    }

    private void DisplayUsageTodos(UsageReport report)
    {
        var range = report.Range;
        var monthly = usageDays == UsageRange.MonthDays;
        var weekly = usageDays == UsageRange.WeekDays;
        DayTodoButton.Visibility = range.Days == 1 ? Visibility.Visible : Visibility.Collapsed;
        WeekTodoDays.Visibility = weekly ? Visibility.Visible : Visibility.Collapsed;
        if (monthly)
        {
            DisplayCalendar(report);
            return;
        }
        var counts = todo.PendingCounts(range.FirstDay, range.Days);
        if (weekly)
        {
            var days = Enumerable.Range(0, range.Days).Select(offset =>
            {
                var date = range.FirstDay.AddDays(offset);
                return new WeekTodoCell(date, counts.GetValueOrDefault(date), date == Today, counts.Count > 0);
            }).ToArray();
            if (!WeekTodoDays.Items.Cast<WeekTodoCell>().SequenceEqual(days))
                WeekTodoDays.ItemsSource = days;
        }
        else
            DayTodoButton.Content = $"{counts.GetValueOrDefault(range.FirstDay)} 项待办";
    }

    private void OpenDayTodos(object sender, RoutedEventArgs e) => ShowDateDetail(UsagePeriod.FirstDay);

    private void OpenWeekTodos(object sender, RoutedEventArgs e)
    {
        if (currentUsageReport?.Range == UsagePeriod && sender is FrameworkElement { DataContext: WeekTodoCell cell })
            ShowDateDetail(cell.Day);
    }

    private void OpenCalendarDay(object sender, RoutedEventArgs e)
    {
        if (currentUsageReport?.Range == UsagePeriod && sender is FrameworkElement { DataContext: CalendarCell { Day: { } day } })
            ShowDateDetail(day);
    }

    private static string CompactDuration(TimeSpan duration) => UsageChart.FormatCompactDuration(duration);
}
