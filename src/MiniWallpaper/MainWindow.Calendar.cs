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

    private sealed record CalendarCell(string Date, string Time, string Detail, Brush Fill, bool HasDay, bool Today, bool HasUsage)
    {
        internal static CalendarCell Empty { get; } = new("", "", "", Brushes.Transparent, false, false, false);
    }

    private void DisplayCalendar(UsageReport report)
    {
        var today = report.Range.FirstDay.AddDays(report.Range.Days - 1);
        var cells = report.Calendar().Select(day => day is null ? CalendarCell.Empty :
            new CalendarCell(
                day.Date == report.Range.FirstDay || day.Date.Day == 1 ? $"{day.Date:M/d}" : day.Date.Day.ToString(),
                CompactDuration(day.Duration), $"{day.Date:M 月 d 日}　{UsageChart.FormatDuration(day.Duration)}",
                CalendarFills[day.Duration.TotalHours switch { <= 0 => 0, <= 1 => 1, <= 3 => 2, <= 6 => 3, _ => 4 }],
                true, day.Date == today, day.Duration > TimeSpan.Zero)).ToArray();
        if (!calendarCells.SequenceEqual(cells))
            CalendarDays.ItemsSource = calendarCells = cells;
    }

    private static string CompactDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours} 时 {duration.Minutes:00} 分"
        : UsageChart.FormatDuration(duration);
}
