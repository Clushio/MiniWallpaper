using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Usage;
using MiniWallpaper.Presentation;

namespace MiniWallpaper;

public partial class MainWindow
{
    private HomeYear.Day[] annualDays = [];
    private DateOnly annualAsOf;
    private int annualYear;
    private readonly HashSet<int> loadedMonths = [];
    private int requestedMonth;
    private bool readingYear;
    private int yearRevision;
    private HomeData? homeData;
    private enum HomeTransition { None, FirstVisit, Return, Range }
    private HomeTransition homeTransition = HomeTransition.FirstVisit;

    // The card and its tooltips only use totals from the three comparison reports.
    private sealed record HomeData(UsageReport Current, TimeSpan Previous, TimeSpan Week, TimeSpan PreviousWeek,
        int WeekDays, DateOnly Today);

    private sealed record HomeRank(UsageRow Application, double Fraction, double RelativeTime)
    {
        public string Name => Application.Name;
        public string Detail => $"{Name} · {Application.CategoryName}";
        public Brush Color => Application.Color;
        public TimeSpan Duration => Application.Duration;
    }

    private void ConfigureHomePage()
    {
        HomePage.RangeChanged += () =>
        {
            homeTransition = homeTransition == HomeTransition.FirstVisit ? homeTransition : HomeTransition.Range;
            RequestUsageRefresh();
        };
        HomePage.RecordingRequested += () => ToggleUsage(HomePage, new RoutedEventArgs());
        HomePage.ReportRequested += ShowWeeklyReport;
        HomePage.Detail += ShowDateDetail;
        HomePage.Year.History += RequestHistory;
        HomePage.ApplicationsSection.AllRequested += ShowAllHomeApplications;
        HomePage.Trend.PointInvoked += index =>
        {
            if (homeData is not { Current.Range: var range } || range.Days != HomePage.Days)
                return;
            if (range.Days == 1)
                ShowDateDetail(range.FirstDay, index);
            else
                HomePage.PickDay(range.FirstDay.AddDays(index));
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
        HomePage.ApplicationsSection.ApplicationRequested += item =>
        {
            if (item is HomeRank ranking && homeData is { } data)
                ShowApplicationDetail(ranking.Application.App, data.Current.Range);
        };
        HomePage.DistributionStepped += direction =>
        {
            var requested = (HomePage.HistoricalDay ?? Today).AddDays(direction);
            if (requested < EarliestPeriod || requested > Today)
                return;
            HomePage.PickDay(requested);
        };
    }

    private async Task RefreshHomeAsync()
    {
        if (usage.Busy)
            return;
        // The longer windows can span many thousands of rows. The clock still
        // advances every minute and manual navigation always refreshes immediately.
        usageRefresh.Interval = TimeSpan.FromSeconds(HomePage.Days == 1 ? 15 : 60);
        int revision=yearRevision;
        var now = DateTimeOffset.UtcNow;
        var zone = TimeZoneInfo.Local;
        var selectedDays = HomePage.Days;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var date = HomePage.HistoricalDay ?? today;
        var selected = HomePage.HistoricalDay.HasValue ? new UsageRange(date, 1, zone) :
            UsageRange.Current(selectedDays, now, zone) with { Through = now };
        var week = UsageRange.WeekToDate(now, zone);
        var ranges = await usage.ReadReportsAsync(selected with { IncludeTracks = true }, selected.Previous(),
            week, week.Previous(7));
        if (closed || appPage != AppPage.Home || !IsVisible || WindowState == WindowState.Minimized ||
            HomePage.Days != selectedDays || date != (HomePage.HistoricalDay ?? Today))
            return;
        if (revision!=yearRevision) return;
        if (annualYear != date.Year || annualAsOf != today)
        {
            annualAsOf = today;
            annualYear = date.Year;
            loadedMonths.Clear();
            requestedMonth=0;
            yearRevision++;
            annualDays = Enumerable.Repeat(new HomeYear.Day(TimeSpan.Zero,null,0,0), DateTime.IsLeapYear(annualYear)?366:365).ToArray();
        }
        CollectYear(ranges[0]);
        CollectYear(ranges[2]);
        // Year aggregation is complete. Keep the chart, tracks and app ranking, not
        // the per-app daily rows or hourly breakdowns used by other pages.
        homeData = new(ranges[0] with { Days = [], Hours = [] }, ranges[1].Total,
            ranges[2].Total, ranges[3].Total, week.Days, today);
        UpdateYearTasks();
        PresentHome(homeData);
        if (HomePage.Year.RequiresHistory) RequestHistory(0);
    }

    private void UpdateYearTasks()
    {
        if (annualDays.Length==0) return;
        var tasks = todo.Items.Where(i=>i.SkippedAt is null && i.Draft.Date?.Year==annualYear).ToLookup(i=>i.Draft.Date!.Value.DayOfYear);
        for (int i=0;i<annualDays.Length;i++)
        {
            var entries=tasks[i+1];
            var old=annualDays[i];
            int count=entries.Count(), done=entries.Count(t=>t.Completed);
            if(old.Tasks!=count||old.Done!=done) annualDays[i]=old with {Tasks=count,Done=done};
        }
    }

    private void CollectYear(UsageReport data)
    {
        foreach(var group in data.Days.Where(d=>d.Date.Year==annualYear).GroupBy(d=>d.Date))
        {
            var main=group.GroupBy(d=>d.Category).MaxBy(g=>g.Sum(d=>d.Duration.Ticks));
            int i=group.Key.DayOfYear-1;
            annualDays[i]=annualDays[i] with {Total=TimeSpan.FromTicks(group.Sum(d=>d.Duration.Ticks)),Leading=main?.Key};
        }
    }

    // Keep only day summaries. Page through history once, never load a year of
    // raw activity into memory or repeat historical queries on the live timer.
    private void RequestHistory(int month)
    {
        if (annualAsOf == default || loadedMonths.Contains(month)) return;
        if (loadedMonths.Count==(annualYear==annualAsOf.Year?annualAsOf.Month:12)) return;
        if (month!=0) requestedMonth=month;
        if (!readingYear) LoadYearAsync();
    }

    private async void LoadYearAsync()
    {
        int revision=yearRevision;
        readingYear=true;
        try
        {
            int last=annualYear==annualAsOf.Year?annualAsOf.Month:12;
            bool Active() => !closed && IsVisible && WindowState!=WindowState.Minimized && appPage==AppPage.Home && revision==yearRevision;
            while (Active())
            {
                int month = requestedMonth;
                requestedMonth=0;
                if (month==0 || loadedMonths.Contains(month))
                {
                    if (!HomePage.Year.RequiresHistory) break;
                    month=last;
                    while (month>0 && loadedMonths.Contains(month)) month--;
                    if (month==0) break;
                }
                var range=UsageRange.CalendarMonth(new DateOnly(annualYear,month,1),TimeZoneInfo.Local);
                var data=await usage.ReadReportAsync(range);
                if(!Active())return;
                CollectYear(data);
                loadedMonths.Add(month);
                HomePage.Year.RedrawHistory();
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Background);
            }
        }
        catch(Exception ex) when(UsageService.IsStorageError(ex))
        {
            HomePage.ReadError.Text="暂时无法读取年度记录。";
            HomePage.ReadError.Visibility=Visibility.Visible;
        }
        finally
        {
            readingYear=false;
            if (revision!=yearRevision && HomePage.Year.RequiresHistory && !closed) RequestHistory(0);
        }
    }

    private void PresentHome(HomeData data)
    {
        var report = data.Current;
        var previous = data.Previous;
        HomePage.ReadError.Visibility = usage.Error is null ? Visibility.Collapsed : Visibility.Visible;
        HomePage.PeriodLabel.Text = RangeLabel(report.Range);
        var isDay = report.Range.Days == 1;
        var groups = report.Categories;
        var leading = groups.FirstOrDefault();
        var category = leading is null ? "—" : leading.Category?.Name ?? "未分类";
        HomePage.SetMetrics(report.Total, isDay ? null : Average(report.Total, report.Range.Days), report.Rankings.Count,
            progress => Compare(report.Total, previous, previous > TimeSpan.Zero,
                isDay ? (HomePage.HistoricalDay.HasValue?"前一天":"昨日同期") : $"前 {report.Range.Days} 天同期", progress));
        HomePage.PeakDay.Text = category;
        HomePage.PeakDay.ToolTip = leading is null ? null : $"{category} {Percent(leading.Duration,report.Total)}";
        long[] hours=new long[24];
        for (int i=0;i<report.Tracks.Length;i++) hours[i%96/4]+=report.Tracks[i]?.Duration.Ticks??0;
        int hour=Array.IndexOf(hours,hours.Max());
        HomePage.RecordedDays.Text = report.Total==TimeSpan.Zero?"—":$"{hour:00}:00–{hour+1:00}:00";
        HomePage.WeeklyTotal.Text = "本周 "+CompactDuration(data.Week);
        HomePage.Report.ToolTip = WeeklyOverviewText(data);
        HomePage.ShowYear(data.Today, HomePage.HistoricalDay??data.Today,annualDays);
        HomePage.ShowTracks(report);

        HomePage.TrendScope.Text = report.Range.Days == 1 ? "按小时" : "按天";
        HomePage.Trend.SetReport(report);
        HomePage.Composition.SetGroups(groups);
        var categoryRows = groups.Select(group => new CategorySummaryRow(group, report.Total.Ticks)).ToArray();
        if (!HomePage.CategoryRows.Items.Cast<CategorySummaryRow>().SequenceEqual(categoryRows))
            HomePage.CategoryRows.ItemsSource = categoryRows;
        HomePage.CategoryEmpty.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var longest = report.Rankings.FirstOrDefault()?.Duration.Ticks ?? 0;
        var rows = report.Rankings.Take(5).Select(rank => new HomeRank(MakeRow(rank.App, rank.Category, rank.Duration),
            rank.Duration.Ticks / (double)report.Total.Ticks, rank.Duration.Ticks / (double)longest)).ToArray();
        var applications = HomePage.ApplicationsSection;
        if (!applications.TopApplications.Items.Cast<HomeRank>().SequenceEqual(rows))
            applications.TopApplications.ItemsSource = rows;
        applications.ApplicationsEmpty.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (homeTransition == HomeTransition.Range)
            HomePage.PlayRangeChange();
        else if (homeTransition is HomeTransition.FirstVisit or HomeTransition.Return)
            HomePage.PlayEntrance(homeTransition == HomeTransition.FirstVisit);
        homeTransition = HomeTransition.None;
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

    private void ShowWeeklyReport() => OpenHomeWeek(UsageRange.Monday(Today));

    private async void OpenHomeWeek(DateOnly start)
    {
        var today = Today;
        var monday = UsageRange.Monday(today);
        if (start > monday || start.AddDays(6)<EarliestPeriod) return;
        bool current = start == monday;
        var range = new UsageRange(start, 7, TimeZoneInfo.Local, current ? DateTimeOffset.UtcNow : null);
        await PresentDrawerAsync("使用周报", async () =>
        {
            var reports = await usage.ReadReportsAsync(range, range.Previous(7));
            var week = reports[0];
            var previous = reports[1];
            var panel = new StackPanel();
            var nav = new DockPanel { Margin = new(0,0,0,15) };
            void Arrow(string label, string hint, bool enabled, int offset, Dock side)
            {
                var button = DrawerButton(label, () => OpenHomeWeek(start.AddDays(offset)));
                button.Margin = new Thickness();
                button.IsEnabled = enabled;
                button.ToolTip = hint;
                DockPanel.SetDock(button,side);
                nav.Children.Add(button);
            }
            Arrow("‹","上一周",start>EarliestPeriod,-7,Dock.Left);
            Arrow("›","下一周",!current,7,Dock.Right);
            var title = current ? "本周" : start == monday.AddDays(-7) ? "上周" : $"{start.Year} 年";
            nav.Children.Add(new TextBlock { Text=$"{title}　{start:M/d} – {start.AddDays(6):M/d}",
                HorizontalAlignment=HorizontalAlignment.Center, VerticalAlignment=VerticalAlignment.Center, FontWeight=FontWeights.SemiBold });
            panel.Children.Add(nav);
            var header = new StackPanel();
            header.Children.Add(DrawerNote(current ? $"截至今天 {DateTime.Now:HH:mm} · 活跃使用时长" : "全周 · 活跃使用时长"));
            header.Children.Add(DrawerNumber(UsageChart.FormatDuration(week.Total)));
            header.Children.Add(DrawerNote(Compare(week.Total,previous.Total,previous.Total>TimeSpan.Zero,current ? "上周同期" : "前一周")));
            panel.Children.Add(new Border { Background=(Brush)FindResource("SelectedBrush"),
                CornerRadius=new(12), Padding=new(16,10,16,14), Child=header });
            var dates=Enumerable.Range(0,7).Select(i=>start.AddDays(i)).Where(d=>d<=today && d>=EarliestPeriod).ToArray();
            var tasks=dates.Select(d=>todo.On(d).ToArray()).ToArray();
            var stats=new System.Windows.Controls.Primitives.UniformGrid { Columns=3,Margin=new(4,10,4,0) };
            void Stat(string name,string value)
            {
                var item=new StackPanel();
                item.Children.Add(DrawerNote(name));
                item.Children.Add(new TextBlock { Text=value,FontSize=15,FontWeight=FontWeights.SemiBold,
                    Margin=new(0,4,0,0),TextTrimming=TextTrimming.CharacterEllipsis });
                stats.Children.Add(item);
            }
            Stat("日均时长", CompactDuration(Average(week.Total,dates.Length)));
            Stat("主要分类",week.Total==TimeSpan.Zero?"—":week.Categories.FirstOrDefault()?.Category?.Name??"未分类");
            Stat("待办完成",$"{tasks.Sum(row=>row.Count(t=>t.Completed))} / {tasks.Sum(row=>row.Length)}");
            panel.Children.Add(stats);
            void Drill(DateOnly date)
            {
                if(date>today||date<EarliestPeriod)return;
                UsageDrawer.Dismiss();
                HomePage.PickDay(date);
            }
            AddSection(panel,"每日使用");
            var chart=NewDrawerChart();
            chart.SetReport(week);
            chart.PointInvoked+=i=>Drill(start.AddDays(i));
            panel.Children.Add(chart);
            AddSection(panel,"分类占比");
            panel.Children.Add(DrawerComposition(week.Categories,week.Total,g=>ShowCategoryDetail(g.Category,range)));
            AddGroupRows(panel,week.Categories,week.Total,g=>ShowCategoryDetail(g.Category,range));
            AddSection(panel,"常用软件");
            AddRankRows(panel,week.Rankings,week.Total,range);
            AddSection(panel,"每日待办");
            for(int i=0;i<dates.Length;i++)
            {
                var date=dates[i];
                var button=DrawerButton($"{date.ToString("M/d ddd", ClockCulture)}　　　　{tasks[i].Count(t=>t.Completed)} / {tasks[i].Length} 已完成　›",()=>Drill(date));
                button.HorizontalAlignment=HorizontalAlignment.Stretch;
                button.Margin=new Thickness(0,4,0,0);
                panel.Children.Add(button);
            }
            panel.Children.Add(DrawerButton("在使用时间中查看",()=>OpenUsageDetails(dates[^1],7)));
            return panel;
        });
    }

    private static string WeeklyOverviewText(HomeData data) =>
        $"本周累计 {CompactDuration(data.Week)}，{Compare(data.Week, data.PreviousWeek, data.PreviousWeek > TimeSpan.Zero, "上周同期")}。"
        + $"日均 {CompactDuration(Average(data.Week, data.WeekDays))}。";

    private static TimeSpan Average(TimeSpan duration, int days) => TimeSpan.FromTicks(duration.Ticks / days);

    private static string ShortChange(TimeSpan current, TimeSpan previous, bool hasHistory)
    {
        var difference = current - previous;
        return !hasHistory ? "—" : difference == TimeSpan.Zero ? "持平" : $"{(difference > TimeSpan.Zero ? "+" : "−")}{CompactDuration(difference.Duration())}";
    }
}
