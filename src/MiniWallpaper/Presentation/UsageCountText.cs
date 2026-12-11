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
        return values[0] is TimeSpan duration ? UsageChart.FormatCompactDuration(Scale(duration, progress)) : "—";
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
