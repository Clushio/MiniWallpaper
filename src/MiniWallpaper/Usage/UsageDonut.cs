using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace MiniWallpaper.Usage;

public sealed class UsageDonut : FrameworkElement
{
    private const double Thickness = 13;
    private static readonly Brush Track = UsageChart.ChartBrush("ChartTrackBrush");
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(UsageDonut), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    private IReadOnlyList<UsageGroup> groups = [];
    private long total;
    private int hovered = -1;
    private string? selectedCategory;
    private UsageGroup? focusedGroup;
    internal event Action<UsageGroup>? GroupInvoked;
    internal event Action<UsageGroup?>? FocusGroupChanged;
    internal double Reveal { get => (double)GetValue(RevealProperty); set => SetValue(RevealProperty, value); }

    internal void SetGroups(IReadOnlyList<UsageGroup> values)
    {
        var hoverKey = hovered >= 0 ? CategoryKey(groups[hovered]) : null;
        groups = values;
        total = groups.Sum(group => group.Duration.Ticks);
        hovered = FindGroup(hoverKey);
        if (FindGroup(selectedCategory) < 0)
            selectedCategory = null;
        UpdateFocus();
        InvalidateVisual();
    }

    internal void SelectGroup(UsageGroup group)
    {
        selectedCategory = CategoryKey(group);
        hovered = -1;
        UpdateFocus();
    }

    internal void ClearSelection()
    {
        selectedCategory = null;
        hovered = -1;
        UpdateFocus();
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
        var end = Reveal * 360;
        var angle = 0d;
        for (var index = 0; index < groups.Count && angle < end; index++)
        {
            var group = groups[index];
            var sweep = group.Duration.Ticks * 360d / total;
            var visible = Math.Min(sweep, end - angle);
            var gap = groups.Count > 1 ? Math.Min(2, visible * .18) : 0;
            var active = focusedGroup == group;
            var dimmed = focusedGroup is not null && !active;
            var pen = new Pen(UsageChart.ColorFor(group.Category), Thickness + (active ? 4 : 0));
            if (dimmed)
                drawing.PushOpacity(.6);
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
            if (dimmed)
                drawing.Pop();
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
        if (position >= Reveal * 360)
            return -1;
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
        Hover(HitGroup(e.GetPosition(this)));
        Cursor = hovered >= 0 && GroupInvoked is not null ? Cursors.Hand : Cursors.Arrow;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Hover(-1);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var index = HitGroup(e.GetPosition(this));
        if (index >= 0)
        {
            SelectGroup(groups[index]);
            GroupInvoked?.Invoke(groups[index]);
            e.Handled = true;
        }
        else
            ClearSelection();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (groups.Count == 0)
            return;
        if (e.Key is Key.Left or Key.Right)
        {
            var index = hovered >= 0 ? hovered : FindGroup(selectedCategory);
            Hover(Math.Clamp(index + (e.Key == Key.Right ? 1 : -1), 0, groups.Count - 1));
            e.Handled = true;
        }
        else if (e.Key is Key.Enter or Key.Space && hovered >= 0)
        {
            var group = groups[hovered];
            SelectGroup(group);
            GroupInvoked?.Invoke(group);
            e.Handled = true;
        }
    }

    private void Hover(int index)
    {
        if (hovered == index)
            return;
        hovered = index;
        UpdateFocus();
    }

    private void UpdateFocus()
    {
        var index = hovered >= 0 ? hovered : FindGroup(selectedCategory);
        var group = index < 0 ? null : groups[index];
        var tooltip = group is null ? null : GroupLabel(group, total);
        ToolTip = tooltip;
        AutomationProperties.SetHelpText(this, tooltip ?? "用方向键选择分类。");
        if (focusedGroup != group)
        {
            focusedGroup = group;
            FocusGroupChanged?.Invoke(group);
        }
        InvalidateVisual();
    }

    private int FindGroup(string? key)
    {
        if (key is not null)
            for (var index = 0; index < groups.Count; index++)
                if (CategoryKey(groups[index]) == key)
                    return index;
        return -1;
    }

    private static string CategoryKey(UsageGroup group) => group.Category?.Id ?? "";

    internal static string GroupLabel(UsageGroup group, long total) =>
        $"{group.Category?.Name ?? "未分类"}　{UsageChart.FormatDuration(group.Duration)}　{group.Duration.Ticks / (double)total:P0}";
}
