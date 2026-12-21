using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

namespace MiniWallpaper.Usage;

public sealed class UsageHeatmap : FrameworkElement
{
    private const int HoursPerDay = 24;
    private const double Left = 37;
    private const double Top = 21;
    private const double Gap = 4;
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");
    private static readonly Brush Empty = UsageChart.ChartBrush("CalendarEmptyBrush");
    private static readonly Pen Outline = new(UsageChart.ChartBrush("AccentBrush"), 1);
    private IReadOnlyList<UsageHourRow> rows = [];
    private int selected = -1;
    internal event Action<DateOnly, int>? HourInvoked;

    internal void SetReport(UsageReport report)
    {
        rows = report.Hours;
        if (selected >= rows.Count * HoursPerDay)
            selected = -1;
        UpdateSelectionText();
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (rows.Count == 0 || ActualWidth < Left + 100 || ActualHeight < Top + 40)
            return;

        var width = (ActualWidth - Left) / HoursPerDay;
        var height = (ActualHeight - Top) / rows.Count;
        drawing.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));
        for (var hour = 0; hour < HoursPerDay; hour += 6)
            UsageChart.DrawLabel(this, drawing, $"{hour:00}", Left + (hour + .5) * width, 0);

        for (var day = 0; day < rows.Count; day++)
        {
            var y = Top + day * height;
            UsageChart.DrawLabel(this, drawing, rows[day].Day.ToString("ddd", Chinese), 16, y + (height - 16) / 2);
            for (var hour = 0; hour < HoursPerDay; hour++)
            {
                var rect = new Rect(Left + hour * width, y, width - Gap, height - Gap);
                DrawCell(drawing, rect, rows[day].Hours[hour], selected == day * HoursPerDay + hour);
            }
        }
    }

    private static void DrawCell(DrawingContext drawing, Rect cell, IReadOnlyList<UsageGroup> groups, bool selected)
    {
        drawing.DrawRoundedRectangle(Empty, null, cell, 4, 4);
        var ticks = groups.Sum(group => group.Duration.Ticks);
        if (ticks > 0)
        {
            var bar = Math.Clamp(cell.Height * ticks / TimeSpan.TicksPerHour, Math.Min(5, cell.Height), cell.Height);
            var y = cell.Bottom;
            drawing.PushClip(new RectangleGeometry(cell, 4, 4));
            foreach (var group in groups)
            {
                var part = bar * group.Duration.Ticks / ticks;
                y -= part;
                drawing.DrawRectangle(UsageChart.ColorFor(group.Category), null, new(cell.Left, y, cell.Width, part));
            }
            drawing.Pop();
        }
        if (selected)
            drawing.DrawRoundedRectangle(null, Outline, cell, 4, 4);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Select(GetCell(e.GetPosition(this)));
        Cursor = selected >= 0 && HourInvoked is not null ? Cursors.Hand : Cursors.Arrow;
    }

    private int GetCell(Point point)
    {
        if (rows.Count == 0 || ActualWidth <= Left || ActualHeight <= Top)
            return -1;
        var hours = (point.X - Left) / (ActualWidth - Left) * HoursPerDay;
        var days = (point.Y - Top) / (ActualHeight - Top) * rows.Count;
        return hours is >= 0 and < HoursPerDay && days >= 0 && days < rows.Count
            ? (int)days * HoursPerDay + (int)hours : -1;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (GetCell(e.GetPosition(this)) is var cell && cell >= 0 && HourInvoked is not null)
        {
            Select(cell);
            OpenHour();
            e.Handled = true;
        }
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
        if (selected >= 0 && e.Key is Key.Enter or Key.Space && HourInvoked is not null)
        {
            OpenHour();
            e.Handled = true;
            return;
        }
        var step = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -HoursPerDay, Key.Down => HoursPerDay, _ => 0 };
        if (rows.Count == 0 || step == 0)
            return;
        Select(Math.Clamp(selected + step, 0, rows.Count * HoursPerDay - 1));
        e.Handled = true;
    }

    private void OpenHour() => HourInvoked?.Invoke(rows[selected / HoursPerDay].Day, selected % HoursPerDay);

    private void Select(int value)
    {
        if (selected == value)
            return;
        selected = value;
        UpdateSelectionText();
        InvalidateVisual();
    }

    private void UpdateSelectionText()
    {
        if (selected < 0)
        {
            ToolTip = null;
            AutomationProperties.SetHelpText(this, "用方向键查看每一天的小时记录。");
            return;
        }
        var day = rows[selected / HoursPerDay];
        var hour = selected % HoursPerDay;
        var groups = day.Hours[hour];
        var total = UsageChart.FormatDuration(TimeSpan.FromTicks(groups.Sum(group => group.Duration.Ticks)));
        var detail = $"{day.Day:M 月 d 日} {hour:00}:00　{total}";
        if (groups.Count > 0)
            detail += "\n" + string.Join("\n", groups.Select(group => $"{group.Category?.Name ?? "未分类"}　{UsageChart.FormatDuration(group.Duration)}"));
        ToolTip = detail;
        AutomationProperties.SetHelpText(this, detail);
    }
}
