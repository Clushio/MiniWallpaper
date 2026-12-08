using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace MiniWallpaper.Usage;

public sealed class UsageChart : FrameworkElement
{
    private static readonly Brush GridBrush = Brush("#343A45");
    private static readonly Brush TextBrush = Brush("#AAB3C3");
    private static readonly Brush[] Palette = [Brush("#8DAEFA"), Brush("#75C6B6"), Brush("#DBAB72"), Brush("#B69EEB")];
    private static readonly Brush Unclassified = Brush("#768397");
    private static readonly Typeface Labels = new("Segoe UI");
    private IReadOnlyList<UsageColumn> columns = [];
    private bool week;
    private int selection = -1;

    internal void SetReport(UsageReport report)
    {
        columns = report.Columns;
        week = report.Range.Days > 1;
        if (selection >= columns.Count)
            selection = -1;
        InvalidateVisual();
    }

    internal static Brush ColorFor(UsageCategory? category) =>
        category is null ? Unclassified : Palette[(uint)category.ColorIndex % (uint)Palette.Length];

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (columns.Count == 0 || ActualWidth < 140 || ActualHeight < 70)
            return;

        const double left = 38;
        const double top = 8;
        var bottom = ActualHeight - 23;
        var width = ActualWidth - left - 4;
        var unit = width / columns.Count;
        var max = columns.Max(column => column.Ticks) / (double)TimeSpan.TicksPerMinute;
        var limit = new[] { 15d, 30, 60, 120, 180, 240, 360, 480, 720, 960, 1440 }.FirstOrDefault(value => value >= max, max);
        var pen = new Pen(GridBrush, 1);
        drawing.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));

        for (var step = 0; step < 3; step++)
        {
            var y = bottom - (bottom - top) * step / 2;
            drawing.DrawLine(pen, new(left, y), new(ActualWidth - 4, y));
            var minutes = limit * step / 2;
            var label = minutes >= 60 ? $"{minutes / 60:0.#}h" : $"{minutes:0.#}m";
            DrawLabel(drawing, label, 0, y - 7, rightEdge: left - 7);
        }

        for (var i = 0; i < columns.Count; i++)
        {
            var center = left + (i + .5) * unit;
            var barWidth = Math.Min(unit * (week ? .55 : .64), 66);
            if (i == selection)
                drawing.DrawRectangle(Brush("#202C44"), null, new(left + i * unit, top, unit, bottom - top));

            var y = bottom;
            if (!week)
            {
                var height = TimeSpan.FromTicks(columns[i].Ticks).TotalMinutes / limit * (bottom - top);
                drawing.DrawRectangle(Palette[0], null, new(center - barWidth / 2, y - height, barWidth, height));
            }
            foreach (var group in week ? columns[i].Groups : [])
            {
                var height = group.Duration.TotalMinutes / limit * (bottom - top);
                drawing.DrawRectangle(ColorFor(group.Category), null, new(center - barWidth / 2, y - height, barWidth, height));
                y -= height;
            }

            if (week || i % 4 == 0)
                DrawLabel(drawing, columns[i].Label, center, bottom + 5, centered: true);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (columns.Count > 0 && ActualWidth > 42)
            Select(Math.Clamp((int)((e.GetPosition(this).X - 38) * columns.Count / (ActualWidth - 42)), 0, columns.Count - 1));
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsKeyboardFocused)
            Select(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (columns.Count == 0 || e.Key is not (Key.Left or Key.Right))
            return;
        Select(Math.Clamp(selection + (e.Key == Key.Right ? 1 : -1), 0, columns.Count - 1));
        e.Handled = true;
    }

    private void Select(int index)
    {
        if (index == selection)
            return;
        selection = index;
        var label = index < 0 ? "" : $"{columns[index].Detail}  {FormatDuration(TimeSpan.FromTicks(columns[index].Ticks))}";
        ToolTip = index < 0 ? null : label;
        AutomationProperties.SetHelpText(this, label);
        InvalidateVisual();
    }

    private void DrawLabel(DrawingContext drawing, string text, double x, double y, bool centered = false, double? rightEdge = null)
    {
        var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Labels, 11, TextBrush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        drawing.DrawText(label, new(rightEdge is double right ? right - label.Width : centered ? x - label.Width / 2 : x, y));
    }

    internal static string FormatDuration(TimeSpan time)
    {
        if (time == TimeSpan.Zero)
            return "0 分钟";
        if (time.TotalMinutes < 1)
            return $"{Math.Max(1, (int)time.TotalSeconds)} 秒";
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} 小时 {time.Minutes} 分钟"
            : $"{(int)time.TotalMinutes} 分钟";
    }

    private static Brush Brush(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}
