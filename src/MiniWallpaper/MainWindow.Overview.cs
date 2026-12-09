using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const string AllTrendCategories = "*";
    private static readonly CultureInfo ClockCulture = CultureInfo.GetCultureInfo("zh-CN");
    private readonly DispatcherTimer overviewClock = new(DispatcherPriority.Background);
    private bool updatingTrend;
    private CategoryChoice[] trendChoices = [];

    private void RefreshOverviewClock()
    {
        var now = DateTime.Now;
        OverviewClockDate.Text = now.ToString("M 月 d 日 ddd", ClockCulture);
        OverviewClockTime.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        overviewClock.Interval = TimeSpan.FromTicks(TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute)
            + TimeSpan.FromMilliseconds(25);
    }

    private void UpdateOverviewCharts(UsageReport report)
    {
        var week = report.Range.Days == UsageRange.WeekDays;
        var month = report.Range.Days == UsageRange.MonthDays;
        UsageHeroLabel.Text = report.Range.Days == 1 ? "今日活跃时间" : "日均活跃时间";
        SetUsageHero(TimeSpan.FromTicks(report.Total.Ticks / report.Range.Days));
        UsageTotalSecondary.Text = $"{report.Range.Days} 天累计 {UsageChart.FormatDuration(report.Total)}";
        UsageTotalSecondary.Visibility = week || month ? Visibility.Visible : Visibility.Collapsed;
        WeeklyChartOptions.Visibility = week ? Visibility.Visible : Visibility.Collapsed;
        MonthlyCalendar.Visibility = month ? Visibility.Visible : Visibility.Collapsed;
        if (month)
        {
            ActivityChart.Visibility = ActivityHeatmap.Visibility = Visibility.Collapsed;
            UsageCategorySummary.Visibility = WeeklyTrendSection.Visibility = Visibility.Collapsed;
            DisplayCalendar(report);
            return;
        }
        DisplayUsageChart(report);

        var groups = report.Columns.SelectMany(column => column.Groups).GroupBy(group => group.Category)
            .Select(group => new UsageGroup(group.Key, TimeSpan.FromTicks(group.Sum(value => value.Duration.Ticks))))
            .OrderByDescending(group => group.Duration).ToArray();
        UpdateClassificationSummary(report, groups);
        WeeklyTrendSection.Visibility = week && report.Total > TimeSpan.Zero ? Visibility.Visible : Visibility.Collapsed;
        if (!week)
            return;

        var filters = new[] { new CategoryChoice(AllTrendCategories, "全部类别") }
            .Concat(groups.Select(group => new CategoryChoice(group.Category?.Id ?? "", group.Category?.Name ?? "未分类"))).ToArray();
        if (!trendChoices.SequenceEqual(filters))
        {
            var previous = TrendCategory.SelectedValue as string;
            updatingTrend = true;
            trendChoices = filters;
            TrendCategory.ItemsSource = filters;
            TrendCategory.SelectedValue = filters.Any(option => option.Id == previous) ? previous : AllTrendCategories;
            updatingTrend = false;
        }
        DisplayTrend(report);
    }

    private void SetUsageHero(TimeSpan duration)
    {
        UsageTotal.Inlines.Clear();
        if (duration.TotalHours >= 1)
        {
            AddPart((int)duration.TotalHours, " 小时 ");
            AddPart(duration.Minutes, " 分钟");
        }
        else if (duration > TimeSpan.Zero && duration.TotalMinutes < 1)
            AddPart(Math.Max(1, (int)duration.TotalSeconds), " 秒");
        else
            AddPart((int)duration.TotalMinutes, " 分钟");

        void AddPart(int number, string unit)
        {
            UsageTotal.Inlines.Add(new Run(number.ToString()) { FontWeight = FontWeights.SemiBold });
            UsageTotal.Inlines.Add(new Run(unit)
            {
                FontSize = 21, FontWeight = FontWeights.Normal,
                Foreground = (Brush)FindResource("SecondaryInkBrush"),
            });
        }
    }

    private void UpdateClassificationSummary(UsageReport report, UsageGroup[] groups)
    {
        UsageCategorySummary.Visibility = groups.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        UsageComposition.Children.Clear();
        UsageComposition.ColumnDefinitions.Clear();
        foreach (var group in groups)
        {
            var name = group.Category?.Name ?? "未分类";
            var width = group.Duration.Ticks / (double)report.Total.Ticks;
            var part = new Border
            {
                Background = UsageChart.ColorFor(group.Category),
                ToolTip = $"{name}  {UsageChart.FormatDuration(group.Duration)}",
            };
            Grid.SetColumn(part, UsageComposition.ColumnDefinitions.Count);
            UsageComposition.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            UsageComposition.Children.Add(part);
        }
        UsageLegend.ItemsSource = groups.Select(group => new
        {
            Name = group.Category?.Name ?? "未分类",
            Color = UsageChart.ColorFor(group.Category),
            Time = UsageChart.FormatDuration(group.Duration),
        });
    }

    private void DisplayUsageChart(UsageReport report)
    {
        var heatmap = report.Range.Days == UsageRange.WeekDays && WeekHourly.IsChecked == true;
        ActivityChart.Visibility = heatmap ? Visibility.Collapsed : Visibility.Visible;
        ActivityHeatmap.Visibility = heatmap ? Visibility.Visible : Visibility.Collapsed;
        if (heatmap)
            ActivityHeatmap.SetReport(report);
        else
            ActivityChart.SetReport(report);
    }

    private void ChangeWeeklyChart(object sender, RoutedEventArgs e)
    {
        if (currentUsageReport is { Range.Days: UsageRange.WeekDays } report)
            DisplayUsageChart(report);
    }

    private void ChangeTrendCategory(object sender, SelectionChangedEventArgs e)
    {
        if (!updatingTrend && currentUsageReport is { Range.Days: UsageRange.WeekDays } report)
            DisplayTrend(report);
    }

    private void DisplayTrend(UsageReport report)
    {
        var category = TrendCategory.SelectedValue as string;
        WeeklyTrend.SetTrend(report, category == AllTrendCategories ? null : category);
    }
}
