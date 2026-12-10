using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MiniWallpaper.Presentation;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const double CompactRailWidth = 58;
    private const double ExpandedRailWidth = 172;

    private void ToggleNavigationRail(object sender, RoutedEventArgs e)
    {
        var current = NavigationRail.ActualWidth;
        var target = RailExpand.IsChecked == true ? ExpandedRailWidth : CompactRailWidth;
        NavigationRail.BeginAnimation(WidthProperty, null);
        NavigationRail.Width = target;
        if (InterfaceMotion.Enabled && current > 0)
        {
            NavigationRail.BeginAnimation(WidthProperty, new DoubleAnimation(current, target, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop,
            });
        }
    }

    private void UpdateRailRecording(RecordingPreference preference, string action)
    {
        UsageStateText.Text = usage.State;
        var recording = preference == RecordingPreference.Enabled && usage.Error is null && !usage.PrivacyMode;
        var active = usage.IsRecording;
        UsageStateDot.Fill = (Brush)FindResource(active ? "ActivityBrush" : "SecondaryInkBrush");
        UsageToggleLabel.Text = action;
        UsageToggleGlyph.OpacityMask = (Brush)FindResource(recording ? "Glyph.Pause" : "Glyph.Play");
        UsageToggle.ToolTip = $"{usage.State}。{action}";
        AutomationProperties.SetName(UsageToggle, action);
        AutomationProperties.SetHelpText(UsageToggle, usage.State);
    }
}
