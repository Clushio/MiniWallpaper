using System.ComponentModel;
using System.Windows;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private bool rankingsExpanded = true;
    private IReadOnlyList<RankedUsageRow> rankedRows = [];

    private sealed class RankedUsageRow(UsageRow application) : INotifyPropertyChanged
    {
        public UsageRow Application { get; private set; } = application;
        public int Rank { get; private set; }
        public double Progress { get; private set; }
        public string Share => fraction is > 0 and < .01 ? "<1%" : $"{fraction * 100:0}%";
        public string ShareDetail => $"占本时段总用时的 {fraction * 100:0.##}%";
        public event PropertyChangedEventHandler? PropertyChanged;

        private double fraction;

        internal void Update(UsageRow row, int rank, long total, long longest)
        {
            var share = (double)row.Duration.Ticks / total;
            var progress = (double)row.Duration.Ticks / longest;
            if (row == Application && rank == Rank && share == fraction && progress == Progress)
                return;
            Application = row;
            Rank = rank;
            fraction = share;
            Progress = progress;
            PropertyChanged?.Invoke(this, new(null));
        }
    }

    private void ShowUsageRankings(UsageReport report)
    {
        var previous = rankedRows.ToDictionary(row => row.Application.App.Key);
        var longest = report.Rankings.FirstOrDefault()?.Duration.Ticks ?? 0;
        var rows = report.Rankings.Select((item, index) =>
        {
            var application = MakeRow(item.App, item.Category, item.Duration);
            var row = previous.GetValueOrDefault(item.App.Key) ?? new RankedUsageRow(application);
            row.Update(application, index + 1, report.Total.Ticks, longest);
            return row;
        }).ToArray();
        if (!rankedRows.SequenceEqual(rows))
            UsageRanking.ItemsSource = rankedRows = rows;
        UpdateRankingVisibility();
    }

    private void UpdateRankingVisibility()
    {
        var hasApps = rankedRows.Count > 0;
        RankingToggle.Visibility = hasApps ? Visibility.Visible : Visibility.Collapsed;
        RankingToggle.Content = rankingsExpanded ? "收起" : "展开";
        RankingEmpty.Visibility = hasApps ? Visibility.Collapsed : Visibility.Visible;
        UsageRanking.Visibility = hasApps && rankingsExpanded ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ToggleUsageRanking(object sender, RoutedEventArgs e)
    {
        rankingsExpanded = !rankingsExpanded;
        UpdateRankingVisibility();
    }
}
