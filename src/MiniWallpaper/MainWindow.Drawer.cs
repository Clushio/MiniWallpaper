using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MiniWallpaper.Presentation;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private int drawerRequest;

    private void ConfigureDetailDrawer()
    {
        ActivityChart.PointInvoked += index =>
        {
            if (currentUsageReport is { } report && report.Range == UsagePeriod)
                ShowDateDetail(report.Range.FirstDay.AddDays(report.Range.Days == 1 ? 0 : index), report.Range.Days == 1 ? index : null);
        };
        WeeklyTrend.PointInvoked += index =>
        {
            if (currentUsageReport is { } report && report.Range == UsagePeriod)
                ShowDateDetail(report.Range.FirstDay.AddDays(index));
        };
        ActivityHeatmap.HourInvoked += (day, hour) => ShowDateDetail(day, hour);
        UsageDrawer.Dismissed += () =>
        {
            drawerRequest++;
            CloseLinkedEditor();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && UsageDrawer.IsOpen)
            {
                UsageDrawer.Dismiss();
                e.Handled = true;
            }
        };
    }

    private async void ShowDateDetail(DateOnly day, int? hour = null)
    {
        var range = new UsageRange(day, 1, TimeZoneInfo.Local);
        await PresentDrawerAsync(TodoDateTitle(day), async () =>
        {
            UsageReport daily;
            UsageReport? hourly = null;
            if (hour is int index)
            {
                var start = day.ToDateTime(new TimeOnly(index, 0));
                var reports = await usage.ReadReportsAsync(range, range with
                {
                    From = range.LocalTimeUtc(start), Through = range.LocalTimeUtc(start.AddHours(1)),
                });
                daily = reports[0];
                hourly = reports[1];
            }
            else
                daily = await usage.ReadReportAsync(range);

            var body = new StackPanel();
            var groups = daily.Categories;
            void OpenGroup(UsageGroup group) => ShowCategoryDetail(group.Category, range);
            body.Children.Add(DrawerComposition(groups, daily.Total, OpenGroup));
            AddGroupRows(body, groups, daily.Total, OpenGroup);
            AddDateTodos(body, day, () => ShowDateDetail(day, hour));
            AddSection(body, "当天时间分布");
            var chart = NewDrawerChart();
            chart.SetReport(daily);
            chart.PointInvoked += index => ShowDateDetail(day, index);
            body.Children.Add(chart);
            if (hourly is not null)
            {
                AddSection(body, $"{hour:00}:00–{hour + 1:00}:00　{UsageChart.FormatDuration(hourly.Total)}");
                AddGroupRows(body, hourly.Categories, hourly.Total);
                AddRankRows(body, hourly.Rankings, hourly.Total, hourly.Range);
            }
            AddSection(body, "当天应用排行");
            AddRankRows(body, daily.Rankings, daily.Total, range);
            body.Children.Add(DrawerButton("在使用时间中查看", () => OpenUsageDetails(day, 1)));
            return body;
        });
    }

    private async void ShowCategoryDetail(UsageCategory? category, UsageRange selected)
    {
        var range = LimitToNow(selected);
        await PresentDrawerAsync(category?.Name ?? "未分类", async () =>
        {
            var reports = await usage.ReadReportsAsync(range, range.Previous());
            var current = reports[0];
            var previous = reports[1];
            var rows = current.Rankings.Where(row => row.Category?.Id == category?.Id).ToArray();
            var total = SumRanks(rows);
            var before = SumRanks(previous.Rankings.Where(row => row.Category?.Id == category?.Id));
            var panel = new StackPanel();
            var headline = new StackPanel { Orientation = Orientation.Horizontal };
            headline.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Fill = UsageChart.ColorFor(category), Width = 10, Height = 10, Margin = new(0, 0, 8, 0),
            });
            headline.Children.Add(DrawerNumber(UsageChart.FormatDuration(total)));
            panel.Children.Add(headline);
            panel.Children.Add(DrawerNote(RangeLabel(range)));
            panel.Children.Add(DrawerNote($"占总时长 {Percent(total, current.Total)}"));
            panel.Children.Add(DrawerNote(Compare(total, before, previous.Total > TimeSpan.Zero)));
            AddSection(panel, "每日趋势");
            var chart = NewDrawerChart();
            chart.SetDailySeries(current.DailyTrend(row => row.Category?.Id == category?.Id), line: true, stroke: UsageChart.ColorFor(category));
            chart.PointInvoked += index => ShowDateDetail(range.FirstDay.AddDays(index));
            panel.Children.Add(chart);
            AddSection(panel, "分类内应用");
            AddRankRows(panel, rows, total, range);
            return panel;
        });
    }

    private async void ShowApplicationDetail(UsageApp requested, UsageRange? selected = null)
    {
        var app = usage.Apps.FirstOrDefault(item => item.Key == requested.Key) ?? requested;
        await PresentDrawerAsync(app.Name, async () =>
        {
            var now = DateTimeOffset.UtcNow;
            var zone = TimeZoneInfo.Local;
            var day = UsageRange.Current(1, now, zone);
            var week = UsageRange.Current(7, now, zone);
            var month = UsageRange.Current(30, now, zone);
            var period = selected ?? week;
            var reports = await usage.ReadReportsAsync(day, week, month, period);
            var last = await usage.ReadLastActiveAsync(app);
            var category = usage.Categories.FirstOrDefault(item => item.Id == app.CategoryId);
            var panel = new StackPanel();
            var title = new DockPanel { Margin = new(0, 0, 0, 12) };
            var icon = new ContentControl { Content = MakeRow(app, category, RankTime(reports[3], app.Key)), ContentTemplate = (DataTemplate)FindResource("UsageAppIcon") };
            DockPanel.SetDock(icon, Dock.Left);
            title.Children.Add(icon);
            title.Children.Add(new TextBlock
            {
                Text = $"  {category?.Name ?? "未分类"}　{Percent(RankTime(reports[3], app.Key), reports[3].Total)}",
                Foreground = UsageChart.CategoryInk(category?.ColorIndex), VerticalAlignment = VerticalAlignment.Center,
                ToolTip = $"占 {RangeLabel(period)} 总时长的比例",
            });
            panel.Children.Add(title);
            var caption = new TextBlock
            {
                Text = last is null ? "暂无活跃记录" : $"最近活跃 {last.Value.ToLocalTime():yyyy/MM/dd HH:mm}",
                Foreground = (Brush)FindResource("SecondaryInkBrush"), Margin = new(0, 2, 0, 12),
            };
            panel.Children.Add(caption);
            AddValueRow(panel, "今天", UsageChart.FormatDuration(RankTime(reports[0], app.Key)));
            AddValueRow(panel, "近 7 天", UsageChart.FormatDuration(RankTime(reports[1], app.Key)));
            AddValueRow(panel, "近 30 天", UsageChart.FormatDuration(RankTime(reports[2], app.Key)));
            AddSection(panel, "近 30 天趋势");
            var chart = NewDrawerChart();
            chart.SetDailySeries(reports[2].DailyTrend(row => row.App.Key == app.Key), line: true, stroke: UsageChart.ColorFor(category));
            chart.PointInvoked += index => ShowDateDetail(month.FirstDay.AddDays(index));
            panel.Children.Add(chart);
            AddSection(panel, "记录设置");
            AddApplicationControls(panel, app, period);
            return panel;
        });
    }

    private void AddApplicationControls(Panel panel, UsageApp app, UsageRange period)
    {
        panel.Children.Add(DrawerNote("应用分类"));
        var category = new ComboBox
        {
            Style = (Style)FindResource("UsageCombo"), ItemsSource = categoryChoices,
            DisplayMemberPath = "Name", SelectedValuePath = "Id", SelectedValue = app.CategoryId ?? "",
        };
        panel.Children.Add(category);
        panel.Children.Add(DrawerNote("前台空闲阈值"));
        var idle = new ComboBox
        {
            Style = (Style)FindResource("UsageCombo"), ItemsSource = new[] { "跟随全局设置", "10 分钟", "30 分钟" },
            SelectedIndex = app.IdleMinutes switch { 10 => 1, 30 => 2, _ => 0 },
        };
        panel.Children.Add(idle);
        var toggle = new CheckBox
        {
            Style = (Style)FindResource("SettingsSwitch"), IsChecked = app.Excluded,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(toggle, "排除统计");
        var exclusion = new DockPanel { Margin = new(0, 14, 0, 0) };
        DockPanel.SetDock(toggle, Dock.Right);
        exclusion.Children.Add(toggle);
        exclusion.Children.Add(DrawerNote("排除统计"));
        panel.Children.Add(exclusion);
        panel.Children.Add(DrawerNote("开启后历史时长会隐藏，重新启用统计后可恢复显示。"));
        var version = drawerRequest;
        category.SelectionChanged += async (_, _) =>
        {
            if (category.SelectedValue is not string id)
                return;
            var current = usage.Apps.FirstOrDefault(item => item.Key == app.Key) ?? app;
            await usage.AssignCategoryAsync([current], id.Length == 0 ? null : id);
            if (version == drawerRequest)
                ShowApplicationDetail(current, period);
        };
        idle.SelectionChanged += async (_, _) =>
        {
            var current = usage.Apps.FirstOrDefault(item => item.Key == app.Key) ?? app;
            await usage.SetAppIdleAsync(current, idle.SelectedIndex switch { 1 => 10, 2 => 30, _ => null });
            if (version == drawerRequest)
                ShowApplicationDetail(current, period);
        };
        toggle.Click += async (_, _) =>
        {
            await usage.SetAppExclusionAsync(app, toggle.IsChecked == true);
            if (version == drawerRequest)
                ShowApplicationDetail(app, period);
        };
    }

    private async Task PresentDrawerAsync(string title, Func<Task<StackPanel>> load)
    {
        CloseLinkedEditor();
        var request = ++drawerRequest;
        UsageDrawer.Open(title, DrawerNote("正在读取记录…"));
        try
        {
            var content = await load();
            if (!closed && request == drawerRequest)
                UsageDrawer.SetContent(title, content);
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            if (!closed && request == drawerRequest)
                UsageDrawer.SetContent(title, DrawerNote("无法读取本地使用记录。"));
        }
    }

    private Grid DrawerComposition(IReadOnlyList<UsageGroup> groups, TimeSpan total, Action<UsageGroup> select)
    {
        var container = new Grid { Height = 152, Margin = new(0, 0, 0, 8) };
        var donut = new UsageDonut { Focusable = true };
        System.Windows.Automation.AutomationProperties.SetName(donut, "当日分类占比");
        donut.GroupInvoked += select;
        donut.SetGroups(groups);
        container.Children.Add(donut);
        var labels = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        labels.Children.Add(new TextBlock { Text = "活跃时长", HorizontalAlignment = HorizontalAlignment.Center, Foreground = (Brush)FindResource("SecondaryInkBrush") });
        labels.Children.Add(new TextBlock { Text = CompactDuration(total), HorizontalAlignment = HorizontalAlignment.Center, FontSize = 17, FontWeight = FontWeights.SemiBold });
        container.Children.Add(labels);
        return container;
    }

    private void AddGroupRows(Panel panel, IReadOnlyList<UsageGroup> groups, TimeSpan total, Action<UsageGroup>? click = null)
    {
        if (groups.Count == 0)
            panel.Children.Add(DrawerNote("这个时段暂无活跃记录。"));
        foreach (var group in groups)
        {
            var label = UsageDonut.GroupLabel(group, total.Ticks);
            var row = new DockPanel();
            var swatch = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = UsageChart.ColorFor(group.Category), Margin = new(0, 0, 8, 0) };
            DockPanel.SetDock(swatch, Dock.Left);
            row.Children.Add(swatch);
            row.Children.Add(new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis });
            if (click is null)
                panel.Children.Add(row);
            else
                panel.Children.Add(DrawerRow(row, label, () => click(group)));
        }
    }

    private void AddRankRows(Panel panel, IEnumerable<UsageRank> rankings, TimeSpan total, UsageRange period)
    {
        foreach (var ranking in rankings)
        {
            var row = MakeRow(ranking.App, ranking.Category, ranking.Duration);
            var layout = new DockPanel();
            var icon = new ContentControl { Content = row, ContentTemplate = (DataTemplate)FindResource("UsageAppIcon") };
            var value = new TextBlock { Text = $"{CompactDuration(row.Duration)}  {Percent(row.Duration, total)}", Margin = new(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(value, Dock.Right);
            layout.Children.Add(icon);
            layout.Children.Add(value);
            layout.Children.Add(new TextBlock { Text = row.Name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new(6, 0, 0, 0) });
            panel.Children.Add(DrawerRow(layout, row.Name, () => ShowApplicationDetail(row.App, period)));
        }
    }

    private Button DrawerRow(FrameworkElement content, string name, Action click)
    {
        var button = new Button { Style = (Style)FindResource("UsageRowButton"), Content = content, ToolTip = name };
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        button.Click += (_, _) => click();
        return button;
    }

    private Button DrawerButton(string text, Action click)
    {
        var button = new Button { Style = (Style)FindResource("FlatButton"), Content = text, HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 16, 0, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private void AddSection(Panel panel, string label) => panel.Children.Add(new TextBlock
    {
        Text = label, Style = (Style)FindResource("DashboardSectionTitle"), Margin = new(0, 18, 0, 6),
    });

    private TextBlock DrawerNumber(string label) => new()
    {
        Text = label, Style = (Style)FindResource("DashboardNumber"), FontSize = 29,
    };

    private TextBlock DrawerNote(string label) => new()
    {
        Text = label, Style = (Style)FindResource("SettingsHint"), Margin = new(0, 6, 0, 5),
    };

    private static UsageChart NewDrawerChart()
    {
        var chart = new UsageChart { Height = 118, Focusable = true, Margin = new(0, 5, 0, 0) };
        chart.Loaded += (_, _) => chart.AnimateReveal();
        return chart;
    }

    private void AddValueRow(Panel panel, string label, string value)
    {
        var row = new DockPanel { Margin = new(0, 4, 0, 5) };
        var number = new TextBlock { Text = value, Style = (Style)FindResource("DashboardNumber") };
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(number);
        row.Children.Add(new TextBlock { Text = label, Foreground = (Brush)FindResource("SecondaryInkBrush") });
        panel.Children.Add(row);
    }

    private static UsageRange LimitToNow(UsageRange range)
    {
        var now = DateTimeOffset.UtcNow;
        return range.EndUtc > now && range.StartUtc <= now ? range with { Through = now } : range;
    }

    private static TimeSpan SumRanks(IEnumerable<UsageRank> rows) => TimeSpan.FromTicks(rows.Sum(row => row.Duration.Ticks));
    private static TimeSpan RankTime(UsageReport report, string key) =>
        report.Rankings.FirstOrDefault(row => row.App.Key == key)?.Duration ?? TimeSpan.Zero;
    private static string Percent(TimeSpan value, TimeSpan total) => total <= TimeSpan.Zero ? "—" : $"{value.Ticks / (double)total.Ticks:P0}";
    private static string RangeLabel(UsageRange range) => range.Days == 1 ? $"{range.FirstDay:M/d}" : $"{range.FirstDay:M/d} 至 {range.FirstDay.AddDays(range.Days - 1):M/d}";

    private static string Compare(TimeSpan current, TimeSpan previous, bool hasHistory, string previousLabel = "上期", double progress = 1)
    {
        if (!hasHistory)
            return $"{previousLabel}暂无记录";
        var difference = current - previous;
        if (difference == TimeSpan.Zero)
            return $"与{previousLabel}持平";
        var direction = difference > TimeSpan.Zero ? "增加" : "减少";
        var percentage = previous > TimeSpan.Zero ? $"（{Math.Abs(difference.Ticks / (double)previous.Ticks) * progress:P0}）" : "";
        return $"较{previousLabel}{direction} {CompactDuration(UsageCountText.Scale(difference.Duration(), progress))}{percentage}";
    }
}
