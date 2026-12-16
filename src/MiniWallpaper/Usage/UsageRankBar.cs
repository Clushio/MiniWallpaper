using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MiniWallpaper.Presentation;

namespace MiniWallpaper.Usage;

public sealed class UsageRankBar : FrameworkElement
{
    private static readonly Brush Track = UsageChart.ChartBrush("ChartTrackBrush");

    public static readonly DependencyProperty RatioProperty = DependencyProperty.Register(nameof(Ratio), typeof(double),
        typeof(UsageRankBar), new PropertyMetadata(0d, OnRatioChanged));

    public static readonly DependencyProperty FillProperty = DependencyProperty.Register(nameof(Fill), typeof(Brush),
        typeof(UsageRankBar), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RevealProperty = DependencyProperty.Register(nameof(Reveal), typeof(double),
        typeof(UsageRankBar), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly DependencyProperty DrawnRatioProperty = DependencyProperty.Register("DrawnRatio", typeof(double),
        typeof(UsageRankBar), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Ratio
    {
        get => (double)GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    public Brush? Fill
    {
        get => (Brush?)GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double Reveal
    {
        get => (double)GetValue(RevealProperty);
        set => SetValue(RevealProperty, value);
    }

    private static void OnRatioChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args)
    {
        var bar = (UsageRankBar)sender;
        var current = (double)bar.GetValue(DrawnRatioProperty);
        var next = Math.Clamp((double)args.NewValue, 0, 1);
        bar.BeginAnimation(DrawnRatioProperty, null);
        bar.SetValue(DrawnRatioProperty, next);
        if (bar.IsVisible && bar.IsLoaded && InterfaceMotion.Enabled)
            bar.BeginAnimation(DrawnRatioProperty, new DoubleAnimation(current, next, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var radius = ActualHeight / 2;
        var width = ActualWidth * (double)GetValue(DrawnRatioProperty) * Math.Clamp(Reveal, 0, 1);
        drawing.DrawRoundedRectangle(Track, null, new Rect(0, 0, ActualWidth, ActualHeight), radius, radius);
        if (width > 0)
            drawing.DrawRoundedRectangle(Fill ?? UsageChart.Highlight, null, new Rect(0, 0, width, ActualHeight), radius, radius);
    }
}
