using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

public partial class HomeView : UserControl
{
    private int shownDays = 1;
    public HomeView() => InitializeComponent();

    internal event Action? RangeChanged;
    internal event Action? ChartModeChanged;
    internal event Action? RecordingRequested;
    internal event Action? ReportRequested;
    internal event Action? AllApplicationsRequested;
    internal event Action<object>? CategoryRequested;
    internal event Action<object>? ApplicationRequested;
    internal event Action<int>? DistributionStepped;
    internal int Days => shownDays;
    internal bool ShowTotals => DailyTotals.IsChecked == true;

    private void ArrangeCategories(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged)
            return;
        var stacked = e.NewSize.Width < 298;
        Grid.SetColumnSpan(Ring, stacked ? 2 : 1);
        Grid.SetColumnSpan(CategoryLegend, stacked ? 2 : 1);
        Grid.SetColumn(CategoryLegend, stacked ? 0 : 1);
        Grid.SetRow(CategoryLegend, stacked ? 1 : 0);
        CategoryLegend.Margin = stacked ? new Thickness(0, 4, 0, 0) : new Thickness(10, 0, 0, 0);
    }

    private void SelectRange(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tag } || !int.TryParse(tag, out var days) || days == shownDays)
            return;
        shownDays = days;
        RangeChanged?.Invoke();
    }

    internal void SetTotal(TimeSpan duration, bool animate)
    {
        if (!animate || !SystemParameters.ClientAreaAnimation || duration <= TimeSpan.Zero)
        {
            BeginAnimation(TimeSpanSecondsProperty, null);
            Total.Text = UsageChart.FormatDuration(duration);
            return;
        }
        var animation = new DoubleAnimation(0, duration.TotalSeconds, TimeSpan.FromMilliseconds(450))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(TimeSpanSecondsProperty, animation);
    }

    private static readonly DependencyProperty TimeSpanSecondsProperty = DependencyProperty.Register(
        "TimeSpanSeconds", typeof(double), typeof(HomeView), new PropertyMetadata(0d, UpdateTotal));

    private static void UpdateTotal(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        var view = (HomeView)sender;
        view.Total.Text = UsageChart.FormatDuration(TimeSpan.FromSeconds((double)e.NewValue));
    }

    private void SelectChartMode(object sender, RoutedEventArgs e) => ChartModeChanged?.Invoke();
    private void StartRecording(object sender, RoutedEventArgs e) => RecordingRequested?.Invoke();
    private void OpenWeeklyReport(object sender, RoutedEventArgs e) => ReportRequested?.Invoke();
    private void OpenAllApplications(object sender, RoutedEventArgs e) => AllApplicationsRequested?.Invoke();
    private void OpenCategory(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: { } row })
            CategoryRequested?.Invoke(row);
    }
    private void OpenApp(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: { } row })
            ApplicationRequested?.Invoke(row);
    }
    private void PreviousDistribution(object sender, RoutedEventArgs e) => DistributionStepped?.Invoke(-1);
    private void NextDistribution(object sender, RoutedEventArgs e) => DistributionStepped?.Invoke(1);
}
