using System.Windows;
using System.Windows.Media;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private static readonly Brush[] CalendarFills =
    [
        UsageChart.ChartBrush("#22262D"), UsageChart.ChartBrush("#20314A"),
        UsageChart.ChartBrush("#204573"), UsageChart.ChartBrush("#20568C"), UsageChart.ChartBrush("#1F69AD"),
    ];
    private IReadOnlyList<CalendarCell> calendarCells = [];

    private sealed record CalendarCell(DateOnly? Day, string Date, string Time, string Detail, Brush Fill, bool Today, bool HasUsage)
    {
        public bool HasDay => Day.HasValue;
        internal static CalendarCell Empty { get; } = new(null, "", "", "", Brushes.Transparent, false, false);
    }

    private void DisplayCalendar(UsageReport report)
    {
        var today = Today;
        var cells = report.Calendar().Select(day => day is null ? CalendarCell.Empty :
            new CalendarCell(
                day.Date, day.Date.Day.ToString(),
                day.Date <= today ? CompactDuration(day.Duration) : "", $"{day.Date:M 月 d 日}　{UsageChart.FormatDuration(day.Duration)}",
                CalendarFills[day.Duration.TotalHours switch { <= 0 => 0, <= 1 => 1, <= 3 => 2, <= 6 => 3, _ => 4 }],
                day.Date == today, day.Duration > TimeSpan.Zero)).ToArray();
        if (!calendarCells.SequenceEqual(cells))
            CalendarDays.ItemsSource = calendarCells = cells;
    }

    private void OpenCalendarDay(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CalendarCell { Day: { } day } })
            ShowDateDetail(day);
    }

    private static string CompactDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours} 时 {duration.Minutes:00} 分"
        : UsageChart.FormatDuration(duration);
}
