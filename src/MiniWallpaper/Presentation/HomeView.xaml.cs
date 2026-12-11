using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

public partial class HomeView : UserControl
{
    private int shownDays = 1;
    private TimeSpan total;
    private TimeSpan? average;
    private int activeApps;
    private UsageGroup? focusedGroup;
    private Func<double, string>? formatChange;
    public HomeView()
    {
        InitializeComponent();
        Composition.FocusGroupChanged += group =>
        {
            focusedGroup = group;
            RenderMetrics();
        };
    }

    public static readonly DependencyProperty AnimationProgressProperty = DependencyProperty.Register(
        nameof(AnimationProgress), typeof(double), typeof(HomeView), new PropertyMetadata(1d, OnProgressChanged));
    private static readonly DependencyProperty RangeRevealProperty = DependencyProperty.Register(
        "RangeReveal", typeof(double), typeof(HomeView), new PropertyMetadata(1d, OnRangeRevealChanged));
    public double AnimationProgress => (double)GetValue(AnimationProgressProperty);
    internal event Action? RangeChanged;
    internal event Action? RecordingRequested;
    internal event Action? ReportRequested;
    internal event Action<object>? CategoryRequested;
    internal event Action<int>? DistributionStepped;
    internal int Days => shownDays;

    private void ArrangeCategories(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged)
            return;
        var stacked = e.NewSize.Width < 320;
        Grid.SetColumnSpan(Ring, stacked ? 2 : 1);
        Grid.SetColumnSpan(CategoryLegend, stacked ? 2 : 1);
        Grid.SetColumn(CategoryLegend, stacked ? 0 : 1);
        Grid.SetRow(CategoryLegend, stacked ? 1 : 0);
        CategoryLegend.Margin = stacked ? new Thickness(0, 4, 0, 0) : new Thickness(10, 0, 0, 0);
    }

    private void ArrangeModules(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged)
            return;
        var wide = e.NewSize.Width >= 740;
        ModuleGutter.Width = new(wide ? 12 : 0);
        TodoColumn.Width = wide ? new(1, GridUnitType.Star) : new(0);
        Grid.SetColumn(TodayTasks, wide ? 2 : 0);
        Grid.SetRow(TodayTasks, wide ? 0 : 1);
        TodayTasks.Margin = wide ? new Thickness(0) : new Thickness(0, 12, 0, 0);
    }

    private void SelectRange(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out var days) || days == shownDays)
            return;
        shownDays = days;
        Composition.ClearSelection();
        RangeChanged?.Invoke();
    }

    internal void SetMetrics(TimeSpan duration, TimeSpan? dailyAverage, int appCount, Func<double, string> change)
    {
        total = duration;
        average = dailyAverage;
        activeApps = appCount;
        formatChange = change;
        RenderMetrics();
    }

    internal void PlayEntrance(bool firstVisit)
    {
        FinishMotion();
        if (!InterfaceMotion.Enabled)
            return;
        BeginAnimation(AnimationProgressProperty, InterfaceMotion.Reveal(0, firstVisit ? 950 : 780));
        AnimateSection(SummarySection, firstVisit ? 440 : 250, 0, firstVisit ? 8 : 4);
        AnimateSection(ChartsSection, firstVisit ? 440 : 250, firstVisit ? 55 : 20, firstVisit ? 8 : 4);
        AnimateSection(ModulesSection, firstVisit ? 440 : 250, firstVisit ? 110 : 40, firstVisit ? 8 : 4);
    }

    internal void PlayRangeChange()
    {
        FinishMotion();
        if (!InterfaceMotion.Enabled)
            return;
        BeginAnimation(RangeRevealProperty, InterfaceMotion.Reveal(.35, 480));
        AnimateSection(SummarySection, 170, 0, 0);
        AnimateSection(ModulesSection, 200, 0, 0);
    }

    internal void FinishMotion()
    {
        BeginAnimation(AnimationProgressProperty, null);
        BeginAnimation(RangeRevealProperty, null);
        foreach (var section in new FrameworkElement[] { SummarySection, ChartsSection, ModulesSection })
        {
            section.BeginAnimation(OpacityProperty, null);
            section.RenderTransform = Transform.Identity;
        }
    }

    private static void AnimateSection(FrameworkElement section, int duration, int delay, double offset)
    {
        var translation = new TranslateTransform();
        section.RenderTransform = translation;
        translation.BeginAnimation(TranslateTransform.YProperty, InterfaceMotion.Ease(offset, 0, duration, delay));
        section.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(offset > 0 ? .38 : .78, 1, duration, delay));
    }

    private static void OnProgressChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var view = (HomeView)sender;
        view.UpdateChartReveal();
        view.Distribution.Reveal = view.AnimationProgress;
        view.RenderMetrics();
    }

    private static void OnRangeRevealChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e) =>
        ((HomeView)sender).UpdateChartReveal();

    private void UpdateChartReveal()
    {
        var progress = Math.Min(AnimationProgress, (double)GetValue(RangeRevealProperty));
        Trend.Reveal = progress;
        Composition.Reveal = progress;
        ApplicationsSection.Progress = progress;
    }

    private void RenderMetrics()
    {
        var progress = AnimationProgress;
        Total.Text = UsageChart.FormatDuration(UsageCountText.Scale(total, progress));
        DailyAverage.Text = average is { } mean
            ? UsageChart.FormatCompactDuration(UsageCountText.Scale(mean, progress))
            : $"{(int)Math.Round(activeApps * progress)} 个";
        RingTotal.Text = UsageChart.FormatCompactDuration(UsageCountText.Scale(focusedGroup?.Duration ?? total, progress));
        RingCaption.Text = focusedGroup is { } group ? group.Category?.Name ?? "未分类" : "活跃时长";
        PeriodChange.Text = formatChange?.Invoke(progress) ?? "";
    }

    private void StartRecording(object sender, RoutedEventArgs e) => RecordingRequested?.Invoke();
    private void OpenWeeklyReport(object sender, RoutedEventArgs e) => ReportRequested?.Invoke();
    private void OpenCategory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: { } row })
            CategoryRequested?.Invoke(row);
    }
    private void PreviousDistribution(object sender, RoutedEventArgs e) => DistributionStepped?.Invoke(-1);
    private void NextDistribution(object sender, RoutedEventArgs e) => DistributionStepped?.Invoke(1);
}
