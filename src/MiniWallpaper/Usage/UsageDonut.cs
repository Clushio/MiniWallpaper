using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MiniWallpaper.Usage;

public sealed class UsageDonut : FrameworkElement
{
    private const double Thickness = 13;
    private static readonly Brush Track = UsageChart.ChartBrush("#303744");
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(UsageDonut), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    private IReadOnlyList<UsageGroup> groups = [];
    private long total;
    private int hovered = -1;
    internal event Action<UsageGroup>? GroupInvoked;

    internal void SetGroups(IReadOnlyList<UsageGroup> values, bool animate = false)
    {
        groups = values;
        total = groups.Sum(group => group.Duration.Ticks);
        if (hovered >= groups.Count)
            Select(-1);
        if (animate && SystemParameters.ClientAreaAnimation && total > 0)
            BeginAnimation(RevealProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(475))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
        InvalidateVisual();
    }

    private double Radius => Math.Max(0, (Math.Min(ActualWidth, ActualHeight) - Thickness - 8) / 2);
    private Point Center => new(ActualWidth / 2, ActualHeight / 2);

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (Radius <= 0)
            return;
        drawing.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        drawing.DrawEllipse(null, new Pen(Track, Thickness), Center, Radius, Radius);
        var end = (double)GetValue(RevealProperty) * 360;
        var angle = 0d;
        for (var index = 0; index < groups.Count && angle < end; index++)
        {
            var group = groups[index];
            var sweep = group.Duration.Ticks * 360d / total;
            var visible = Math.Min(sweep, end - angle);
            var gap = groups.Count > 1 ? Math.Min(2, visible * .18) : 0;
            var pen = new Pen(UsageChart.ColorFor(group.Category), Thickness + (index == hovered ? 4 : 0));
            if (visible >= 359.9999)
                drawing.DrawEllipse(null, pen, Center, Radius, Radius);
            else if (visible > 0)
            {
                var arc = new StreamGeometry();
                using (var path = arc.Open())
                {
                    path.BeginFigure(AtAngle(angle + gap / 2), false, false);
                    path.ArcTo(AtAngle(angle + visible - gap / 2), new(Radius, Radius), 0,
                        visible - gap > 180, SweepDirection.Clockwise, true, false);
                }
                drawing.DrawGeometry(null, pen, arc);
            }
            angle += sweep;
        }
    }

    private Point AtAngle(double degrees)
    {
        var angle = (degrees - 90) * Math.PI / 180;
        return Center + new Vector(Math.Cos(angle) * Radius, Math.Sin(angle) * Radius);
    }

    private int HitGroup(Point location)
    {
        var delta = location - Center;
        if (total == 0 || Math.Abs(delta.Length - Radius) > (Thickness + 8) / 2)
            return -1;
        var position = (Math.Atan2(delta.Y, delta.X) / Math.PI * 180 + 450) % 360;
        var cumulative = 0L;
        for (var index = 0; index < groups.Count; index++)
        {
            cumulative += groups[index].Duration.Ticks;
            if (position < cumulative * 360d / total)
                return index;
        }
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Select(HitGroup(e.GetPosition(this)));
        Cursor = hovered >= 0 && GroupInvoked is not null ? Cursors.Hand : Cursors.Arrow;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Select(-1);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var index = HitGroup(e.GetPosition(this));
        if (index >= 0 && GroupInvoked is not null)
        {
            GroupInvoked.Invoke(groups[index]);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (groups.Count == 0)
            return;
        if (e.Key is Key.Left or Key.Right)
        {
            Select(Math.Clamp(hovered + (e.Key == Key.Right ? 1 : -1), 0, groups.Count - 1));
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space && hovered >= 0 && GroupInvoked is not null)
        {
            GroupInvoked.Invoke(groups[hovered]);
            e.Handled = true;
        }
    }

    private void Select(int index)
    {
        if (hovered == index)
            return;
        hovered = index;
        var tooltip = index < 0 ? null : GroupLabel(groups[index], total);
        ToolTip = tooltip;
        AutomationProperties.SetHelpText(this, tooltip ?? "用方向键选择分类。");
        InvalidateVisual();
    }

    internal static string GroupLabel(UsageGroup group, long total) =>
        $"{group.Category?.Name ?? "未分类"}　{UsageChart.FormatDuration(group.Duration)}　{group.Duration.Ticks / (double)total:P0}";
}
