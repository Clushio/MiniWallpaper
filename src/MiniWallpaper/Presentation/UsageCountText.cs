using System.Globalization;
using System.Windows;
using System.Windows.Data;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

public sealed class UsageCountText : IMultiValueConverter
{
    internal static TimeSpan Scale(TimeSpan value, double progress) =>
        TimeSpan.FromTicks((long)Math.Round(value.Ticks * progress));

    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length != 2 || values[1] is not double progress)
            return DependencyProperty.UnsetValue;
        if (values[0] is double share)
            return $"{share * progress:P0}";
        if (values[0] is not TimeSpan duration)
            return "—";
        var shown = Scale(duration, progress);
        if (!Equals(parameter, "Change"))
            return UsageChart.FormatCompactDuration(shown);
        return duration == TimeSpan.Zero ? "持平"
            : $"{(duration > TimeSpan.Zero ? "+" : "−")}{UsageChart.FormatCompactDuration(shown.Duration())}";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
