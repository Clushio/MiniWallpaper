using System.Windows;
using System.Windows.Controls;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private static readonly DateOnly EarliestPeriod = TodoDraft.FirstSupportedDate;
    private DateOnly? usageAnchor;
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);
    private DateOnly LatestUsageDay => todo.Items.Select(item => item.Draft.Date).Max() is { } latest && latest > Today ? latest : Today;

    private UsageRange UsagePeriod
    {
        get
        {
            var selected = usageAnchor ?? Today;
            if (usageDays == UsageRange.MonthDays)
                return UsageRange.CalendarMonth(selected, TimeZoneInfo.Local);
            if (usageDays == UsageRange.WeekDays)
                return new(UsageRange.Monday(selected), UsageRange.WeekDays, TimeZoneInfo.Local);
            return new(selected, 1, TimeZoneInfo.Local);
        }
    }

    private void SetUsagePeriod(DateOnly date)
    {
        usageAnchor = date == Today ? null : date;
        RequestUsageRefresh();
    }

    private void OpenUsageDetails(DateOnly day, int days)
    {
        UsageDrawer.Dismiss(animate: false);
        usageDays = days;
        usageAnchor = day == Today ? null : day;
        var button = days switch { 1 => UsageDay, UsageRange.WeekDays => UsageWeek, _ => UsageMonth };
        button.IsChecked = true;
        UsagePageNav.IsChecked = true;
        SwitchPage(AppPage.Usage);
        UsagePage.ScrollToTop();
    }

    private void StepUsagePeriod(object sender, RoutedEventArgs e)
    {
        if (sender is Button { IsEnabled: false })
            return;
        var direction = ReferenceEquals(sender, PreviousPeriod) ? -1 : 1;
        var first = UsagePeriod.FirstDay;
        var date = usageDays == UsageRange.MonthDays ? first.AddMonths(direction) : first.AddDays(direction * usageDays);
        SetUsagePeriod(date < EarliestPeriod ? EarliestPeriod : date);
    }

    private void UpdateUsagePeriodLabel(UsageRange range)
    {
        var last = range.FirstDay.AddDays(range.Days - 1);
        UsageDate.Content = usageDays == UsageRange.MonthDays ? $"{range.FirstDay:yyyy 年 M 月}"
            : range.Days == 1 ? $"{range.FirstDay:yyyy 年 M 月 d 日}" : $"{range.FirstDay:yyyy/M/d} 至 {last:M/d}";
        NextPeriod.IsEnabled = last < LatestUsageDay;
        PreviousPeriod.IsEnabled = range.FirstDay > EarliestPeriod;
    }

    private void PickUsagePeriod(object sender, RoutedEventArgs e)
    {
        var selected = usageAnchor ?? Today;
        var latest = LatestUsageDay;
        if (selected > latest)
            latest = selected;
        var monthOnly = usageDays == UsageRange.MonthDays;
        var dialog = new PopupWindow(monthOnly ? "选择月份" : "选择日期", this, 380);
        var panel = new StackPanel();
        var year = AddChoice("年份", Enumerable.Range(EarliestPeriod.Year, latest.Year - EarliestPeriod.Year + 1).Reverse());
        var month = AddChoice("月份", []);
        var day = monthOnly ? null : AddChoice("日期", []);
        year.SelectedItem = selected.Year;

        void UpdateDays(int preferred)
        {
            if (day is null || year.SelectedItem is not int selectedYear || month.SelectedItem is not int selectedMonth)
                return;
            var count = selectedYear == latest.Year && selectedMonth == latest.Month ? latest.Day : DateTime.DaysInMonth(selectedYear, selectedMonth);
            day.ItemsSource = Enumerable.Range(1, count);
            day.SelectedItem = Math.Clamp(preferred, 1, count);
        }

        void UpdateMonths(int preferred)
        {
            if (year.SelectedItem is not int selectedYear)
                return;
            var count = selectedYear == latest.Year ? latest.Month : 12;
            month.ItemsSource = Enumerable.Range(1, count);
            month.SelectedItem = Math.Clamp(preferred, 1, count);
        }

        UpdateMonths(selected.Month);
        UpdateDays(selected.Day);
        year.SelectionChanged += (_, _) => UpdateMonths(month.SelectedItem as int? ?? 1);
        month.SelectionChanged += (_, _) => UpdateDays(day?.SelectedItem as int? ?? 1);
        dialog.Body.Content = panel;
        dialog.SetActions("查看");
        dialog.InitialFocus = year;
        if (dialog.ShowDialog() == true)
            SetUsagePeriod(new((int)year.SelectedItem, (int)month.SelectedItem, day?.SelectedItem as int? ?? 1));

        ComboBox AddChoice(string label, IEnumerable<int> choices)
        {
            var box = new ComboBox { Style = (Style)FindResource("UsageCombo"), ItemsSource = choices };
            panel.Children.Add(new TextBlock { Text = label, Margin = new(0, 8, 0, 5) });
            panel.Children.Add(box);
            return box;
        }
    }
}
