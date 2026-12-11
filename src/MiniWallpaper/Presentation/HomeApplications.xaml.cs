using System.Windows;
using System.Windows.Controls;

namespace MiniWallpaper.Presentation;

public partial class HomeApplications : UserControl
{
    public HomeApplications() => InitializeComponent();

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(HomeApplications), new PropertyMetadata(1d));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    internal event Action? AllRequested;
    internal event Action<object>? ApplicationRequested;

    private void OpenAll(object sender, RoutedEventArgs e) => AllRequested?.Invoke();

    private void OpenApplication(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: { } row })
            ApplicationRequested?.Invoke(row);
    }
}
