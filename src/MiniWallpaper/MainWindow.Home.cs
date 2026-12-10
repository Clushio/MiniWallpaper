using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private DateOnly? distributionDate;
    private HomeData? homeData;
    private enum HomeTransition { None, FirstVisit, Return, Range }
    private HomeTransition homeTransition = HomeTransition.FirstVisit;

    private sealed record HomeData(UsageReport Current, UsageReport Previous, UsageReport Week, UsageReport PreviousWeek,
        UsageReport Day, DateOnly Today);

    private sealed record HomeRank(UsageRow Application, double Fraction, TimeSpan? Difference)
    {
        public string Name => Application.Name;
        public string Category => Application.CategoryName;
        public Brush Color => Application.Color;
        public TimeSpan Duration => Application.Duration;
        public string Change => Difference is { } delta ? ShortChange(delta, TimeSpan.Zero, true) : "—";
    }

    private void ConfigureHomePage()
    {
        HomePage.RangeChanged += () =>
        {
            homeTransition = homeTransition == HomeTransition.FirstVisit ? homeTransition : HomeTransition.Range;
            RequestUsageRefresh();
        };
        HomePage.ChartModeChanged += DisplayHomeTrend;
        HomePage.RecordingRequested += () => ToggleUsage(HomePage, new RoutedEventArgs());
        HomePage.ReportRequested += ShowWeeklyReport;
        HomePage.AllApplicationsRequested += ShowAllHomeApplications;
        HomePage.Trend.PointInvoked += index =>
        {
            if (homeData is not { Current.Range: var range } || range.Days != HomePage.Days)
                return;
            if (range.Days == 1)
                ShowDateDetail(range.FirstDay, index);
            else
                ShowDateDetail(range.FirstDay.AddDays(index));
        };
        HomePage.Distribution.PointInvoked += hour =>
        {
            if (homeData is { } data)
                ShowDateDetail(data.Day.Range.FirstDay, hour);
        };
        HomePage.Composition.GroupInvoked += group => OpenHomeCategory(group);
        HomePage.CategoryRequested += item =>
        {
            if (item is CategorySummaryRow category)
            {
                HomePage.Composition.SelectGroup(category.Group);
                OpenHomeCategory(category.Group);
            }
        };
        HomePage.ApplicationRequested += item =>
        {
            if (item is HomeRank ranking && homeData is { } data)
                ShowApplicationDetail(ranking.Application.App, data.Current.Range);
        };
        HomePage.DistributionStepped += direction =>
        {
            var requested = (distributionDate ?? Today).AddDays(direction);
            if (requested < EarliestPeriod || requested > Today)
                return;
            distributionDate = requested == Today ? null : requested;
            RequestUsageRefresh();
        };
    }

    private async Task RefreshHomeAsync()
    {
        if (usage.Busy)
            return;
        var now = DateTimeOffset.UtcNow;
        var zone = TimeZoneInfo.Local;
        var selectedDays = HomePage.Days;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var date = distributionDate ?? today;
        var selected = UsageRange.Current(selectedDays, now, zone) with { Through = now };
        var week = UsageRange.WeekToDate(now, zone);
        var previousWeek = week.Previous(7);
        week = week with { Days = 7 };
        var ranges = await usage.ReadReportsAsync(selected, selected.Previous(), week, previousWeek, new(date, 1, zone));
        if (closed || appPage != AppPage.Home || HomePage.Days != selectedDays || date != (distributionDate ?? Today))
            return;
        homeData = new(ranges[0], ranges[1], ranges[2], ranges[3], ranges[4], today);
        PresentHome(homeData);
    }

    private void PresentHome(HomeData data)
    {
        var report = data.Current;
        var previous = data.Previous;
        var topDay = MostActiveDay(report);
        HomePage.ReadError.Visibility = usage.Error is null ? Visibility.Collapsed : Visibility.Visible;
        HomePage.PeriodLabel.Text = RangeLabel(report.Range);
        HomePage.SetMetrics(report.Total, Average(report.Total, report.Range.Days),
            progress => Compare(report.Total, previous.Total, previous.Total > TimeSpan.Zero, progress: progress));
        HomePage.PeakDay.Text = topDay is { } best ? $"{best.Day:M/d}" : "—";
        HomePage.PeakDay.ToolTip = topDay is { } peak ? UsageChart.FormatDuration(peak.Total) : null;
        HomePage.RecordedDays.Text = $"{report.Days.Select(row => row.Date).Distinct().Count()} 天";

        HomePage.TrendScope.Text = report.Range.Days == 1 ? "按小时" : "按天";
        DisplayHomeTrend();
        var groups = report.Categories;
        HomePage.Composition.SetGroups(groups);
        var categoryRows = groups.Select(group => new CategorySummaryRow(group, report.Total.Ticks)).ToArray();
        if (!HomePage.CategoryRows.Items.Cast<CategorySummaryRow>().SequenceEqual(categoryRows))
            HomePage.CategoryRows.ItemsSource = categoryRows;
        HomePage.CategoryEmpty.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        HomePage.Insights.Text = data.Week.Categories.FirstOrDefault() is { } leading
            ? $"本周使用最多 · {leading.Category?.Name ?? "未分类"} {Percent(leading.Duration, data.Week.Total)}"
            : "本周暂无记录";
        var rows = report.Rankings.Take(5).Select(rank =>
        {
            var old = RankTime(previous, rank.App.Key);
            return new HomeRank(MakeRow(rank.App, rank.Category, rank.Duration), rank.Duration.Ticks / (double)report.Total.Ticks,
                previous.Total > TimeSpan.Zero ? rank.Duration - old : null);
        }).ToArray();
        if (!HomePage.TopApplications.Items.Cast<HomeRank>().SequenceEqual(rows))
            HomePage.TopApplications.ItemsSource = rows;
        HomePage.ApplicationsEmpty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        var day = data.Day;
        HomePage.DistributionDate.Text = $"{day.Range.FirstDay:M 月 d 日}";
        HomePage.NextDay.IsEnabled = day.Range.FirstDay < data.Today;
        HomePage.Distribution.SetReport(day);
        var work = TimeSpan.FromTicks(day.Columns.Skip(9).Take(9).Sum(column => column.Ticks));
        var night = TimeSpan.FromTicks(day.Columns.Take(6).Concat(day.Columns.Skip(22)).Sum(column => column.Ticks));
        HomePage.DistributionSummary.Text = $"09:00–18:00  {CompactDuration(work)}　　22:00–06:00  {CompactDuration(night)}";
        if (homeTransition == HomeTransition.Range)
            HomePage.PlayRangeChange();
        else if (homeTransition is HomeTransition.FirstVisit or HomeTransition.Return)
            HomePage.PlayEntrance(homeTransition == HomeTransition.FirstVisit);
        homeTransition = HomeTransition.None;
    }

    private void DisplayHomeTrend()
    {
        if (homeData is { } data)
            HomePage.Trend.SetReport(data.Current, HomePage.ShowTotals);
    }

    private void OpenHomeCategory(UsageGroup group)
    {
        if (homeData is { } data)
            ShowCategoryDetail(group.Category, data.Current.Range);
    }

    private async void ShowAllHomeApplications()
    {
        if (homeData is not { } data)
            return;
        await PresentDrawerAsync("全部应用", () =>
        {
            var body = new StackPanel();
            body.Children.Add(DrawerNote(RangeLabel(data.Current.Range)));
            if (data.Current.Rankings.Count == 0)
                body.Children.Add(DrawerNote("这个时段暂无活跃记录。"));
            AddRankRows(body, data.Current.Rankings, data.Current.Total, data.Current.Range);
            return Task.FromResult(body);
        });
    }

    private async void ShowWeeklyReport()
    {
        if (homeData is not { } data)
            return;
        await PresentDrawerAsync("本周使用报告", () =>
        {
            var panel = new StackPanel();
            panel.Children.Add(DrawerNumber(UsageChart.FormatDuration(data.Week.Total)));
            panel.Children.Add(DrawerNote($"{data.Week.Range.FirstDay:M/d} 至 {data.Today:M/d}"));
            panel.Children.Add(DrawerNote(WeeklyOverviewText(data)));
            var currentAverage = Average(data.Week.Total, data.PreviousWeek.Range.Days);
            var previousAverage = Average(data.PreviousWeek.Total, data.PreviousWeek.Range.Days);
            AddValueRow(panel, "本周日均", CompactDuration(currentAverage));
            if (data.PreviousWeek.Total > TimeSpan.Zero)
            {
                AddValueRow(panel, "上周同期日均", CompactDuration(previousAverage));
                panel.Children.Add(DrawerNote($"日均 {Compare(currentAverage, previousAverage, true)}"));
            }
            var highlight = WeeklyHighlightText(data);
            if (highlight.Length > 0)
                panel.Children.Add(DrawerNote(highlight));
            AddSection(panel, "本周分类");
            AddGroupRows(panel, data.Week.Categories, data.Week.Total, group => ShowCategoryDetail(group.Category, data.Week.Range));
            AddSection(panel, "本周应用");
            AddRankRows(panel, data.Week.Rankings, data.Week.Total, data.Week.Range);
            panel.Children.Add(DrawerButton("在使用时间中查看本周", () => OpenUsageDetails(data.Today, 7)));
            return Task.FromResult(panel);
        });
    }

    private static string WeeklyOverviewText(HomeData data) =>
        $"本周累计 {CompactDuration(data.Week.Total)}，{Compare(data.Week.Total, data.PreviousWeek.Total, data.PreviousWeek.Total > TimeSpan.Zero, "上周同期")}。"
        + $"日均 {CompactDuration(Average(data.Week.Total, data.PreviousWeek.Range.Days))}。";

    private static string WeeklyHighlightText(HomeData data)
    {
        var highlights = new List<string>();
        if (MostActiveDay(data.Week) is { } best)
            highlights.Add($"{best.Day:M 月 d 日}最活跃（{CompactDuration(best.Total)}）");
        if (data.Week.Rankings.FirstOrDefault() is { } top)
            highlights.Add($"{top.App.Name} 用时最长");
        if (data.PreviousWeek.Total > TimeSpan.Zero)
        {
            var priorCategories = data.PreviousWeek.Categories.ToLookup(item => item.Category?.Id);
            var category = data.Week.Categories.Select(item => (Name: item.Category?.Name ?? "未分类",
                Delta: item.Duration - (priorCategories[item.Category?.Id].FirstOrDefault()?.Duration ?? TimeSpan.Zero)))
                .OrderByDescending(item => item.Delta).FirstOrDefault();
            if (category.Delta > TimeSpan.Zero)
                highlights.Add($"{category.Name}类增幅最大（+{CompactDuration(category.Delta)}）");
            var app = data.Week.Rankings.Concat(data.PreviousWeek.Rankings).DistinctBy(row => row.App.Key)
                .Select(row => (row.App.Name, Delta: RankTime(data.Week, row.App.Key) - RankTime(data.PreviousWeek, row.App.Key)))
                .OrderByDescending(item => item.Delta.Duration()).FirstOrDefault();
            if (app.Delta != TimeSpan.Zero)
                highlights.Add($"{app.Name} 变化最大（{ShortChange(app.Delta, TimeSpan.Zero, true)}）");
        }
        return string.Join("。", highlights) + (highlights.Count > 0 ? "。" : "");
    }

    private static (DateOnly Day, TimeSpan Total)? MostActiveDay(UsageReport report)
    {
        var day = report.Days.GroupBy(row => row.Date).OrderByDescending(group => group.Sum(row => row.Duration.Ticks)).FirstOrDefault();
        return day is null ? null : (day.Key, TimeSpan.FromTicks(day.Sum(row => row.Duration.Ticks)));
    }

    private static TimeSpan Average(TimeSpan duration, int days) => TimeSpan.FromTicks(duration.Ticks / days);

    private static string ShortChange(TimeSpan current, TimeSpan previous, bool hasHistory)
    {
        var difference = current - previous;
        return !hasHistory ? "—" : difference == TimeSpan.Zero ? "持平" : $"{(difference > TimeSpan.Zero ? "+" : "−")}{CompactDuration(difference.Duration())}";
    }
}
