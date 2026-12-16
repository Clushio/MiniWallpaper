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

    private sealed record CategorySummaryRow(UsageGroup Group, long Total)
    {
        public string Name => Group.Category?.Name ?? "未分类";
        public Brush Color => UsageChart.ColorFor(Group.Category);
        public string Detail => UsageDonut.GroupLabel(Group, Total);
        public string Time => CompactDuration(Group.Duration);
        public TimeSpan Duration => Group.Duration;
        public double Fraction => Group.Duration.Ticks / (double)Total;
    }

    private void RefreshOverviewClock()
    {
        var now = DateTime.Now;
        OverviewClockDate.Text = now.ToString("M 月 d 日 ddd", ClockCulture);
        OverviewClockTime.Text = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        HomePage.CurrentDate.Text = OverviewClockDate.Text;
        HomePage.CurrentTime.Text = OverviewClockTime.Text;
        if (lastTodoDay != DateOnly.FromDateTime(now))
            PresentTodos();
        overviewClock.Interval = TimeSpan.FromTicks(TimeSpan.TicksPerMinute - now.Ticks % TimeSpan.TicksPerMinute)
            + TimeSpan.FromMilliseconds(25);
    }

    private void UpdateOverviewCharts(UsageReport report)
    {
        var week = report.Range.Days == UsageRange.WeekDays;
        var month = usageDays == UsageRange.MonthDays;
        var elapsedDays = Math.Clamp(Today.DayNumber - report.Range.FirstDay.DayNumber + 1, 1, report.Range.Days);
        var average = TimeSpan.FromTicks(report.Total.Ticks / elapsedDays);
        UsageHeroLabel.Text = month ? "月总时长" : week ? "日均活跃时间" : "当日活跃时间";
        SetUsageHero(week ? average : report.Total);
        UsageTotalSecondary.Text = month
            ? $"日均 {UsageChart.FormatDuration(average)}"
            : $"累计 {UsageChart.FormatDuration(report.Total)}";
        UsageTotalSecondary.Visibility = week || month ? Visibility.Visible : Visibility.Collapsed;
        WeeklyChartOptions.Visibility = week ? Visibility.Visible : Visibility.Collapsed;
        MonthlyCalendar.Visibility = month ? Visibility.Visible : Visibility.Collapsed;
        if (month)
        {
            ActivityChart.Visibility = ActivityHeatmap.Visibility = Visibility.Collapsed;
            UsageCategorySummary.Visibility = WeeklyTrendSection.Visibility = Visibility.Collapsed;
            return;
        }
        DisplayUsageChart(report);

        var groups = report.Categories.ToArray();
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
        var legend = groups.Select(group => new CategorySummaryRow(group, report.Total.Ticks)).ToArray();
        if (!UsageLegend.Items.Cast<CategorySummaryRow>().SequenceEqual(legend))
            UsageLegend.ItemsSource = legend;
    }

    private void OpenUsageCategory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: CategorySummaryRow item } && currentUsageReport?.Range == UsagePeriod)
            ShowCategoryDetail(item.Group.Category, UsagePeriod);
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
