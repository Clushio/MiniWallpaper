using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class TodoView
{
    private readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromSeconds(3) };
    private Button? hoveredDate;
    private DateOnly? monthOrigin;

    private void ConfigureDrag()
    {
        AllowDrop = true;
        PreviewDragEnter += FollowTask;
        PreviewDragOver += FollowTask;
        PreviewDragLeave += (_, e) =>
        {
            if (!new Rect(RenderSize).Contains(e.GetPosition(this)))
            {
                DragCard.Visibility = Visibility.Collapsed;
                StopHover();
                timeline.StopScrolling();
            }
        };
        TaskPanel.AllowDrop = true;
        TaskPanel.PreviewDragOver += (_, _) => ReturnToMonth();
        hover.Tick += (_, _) =>
        {
            var button = hoveredDate;
            StopHover();
            if (!TodoDrag.InProgress || calendarMode != CalendarMode.Month ||
                button?.DataContext is not DayCell { Date: { } day })
                return;
            monthOrigin = selectedDate;
            selectedDate = day;
            WeekMode.IsChecked = true;
            calendarMode = CalendarMode.Week;
            RenderCalendar(duringDrag: true);
            DragHint.Text = "拖入时间轴安排时段，拖回左栏返回月历";
            timeline.RevealDate(day);
        };
    }

    private void FollowTask(object sender, DragEventArgs e)
    {
        if (TodoDrag.Current is not { } state)
            return;
        var p = e.GetPosition(this);
        if (DragCard.Visibility != Visibility.Visible)
        {
            DragTitle.Text = state.Item.Draft.Title;
            DragCard.Visibility = Visibility.Visible;
            DragHint.Text = calendarMode == CalendarMode.Month ? "悬停 3 秒进入周视图" : "拖到目标时段";
            if (InterfaceMotion.Enabled)
                DragCard.BeginAnimation(OpacityProperty, InterfaceMotion.Reveal(.25, 140));
        }
        Canvas.SetLeft(DragCard, Math.Max(0, p.X + 234 < ActualWidth ? p.X + 14 : p.X - 234));
        Canvas.SetTop(DragCard, Math.Max(0, p.Y + 76 < ActualHeight ? p.Y + 14 : p.Y - 72));
        if (TimelineHost.IsVisible && !state.Item.Completed)
            timeline.FollowEdge(e);
        if (monthOrigin is null && !new Rect(TaskPanel.RenderSize).Contains(e.GetPosition(TaskPanel)))
            DragHint.Text = calendarMode == CalendarMode.Month ? "悬停 3 秒进入周视图" : "拖到目标时段";
        if (TodoScroll.ScrollableHeight > 0 && (p.Y < 25 || p.Y > ActualHeight - 25))
            TodoScroll.ScrollToVerticalOffset(TodoScroll.VerticalOffset + (p.Y < 25 ? -14 : 14));
        if (hoveredDate is { } button && !new Rect(button.RenderSize).Contains(e.GetPosition(button)))
            StopHover();
    }

    private void HoverDate(Button button)
    {
        if (hoveredDate == button)
            return;
        StopHover();
        hoveredDate = button;
        button.Opacity = .72;
        hover.Start();
    }

    private void StopHover()
    {
        hover.Stop();
        if (hoveredDate is { } button)
            button.Opacity = 1;
        hoveredDate = null;
    }

    private void ReturnToMonth()
    {
        if (monthOrigin is not { } original)
            return;
        monthOrigin = null;
        selectedDate = original;
        calendarMode = CalendarMode.Month;
        MonthMode.IsChecked = true;
        DragHint.Text = "悬停 3 秒进入周视图";
        RenderCalendar(duringDrag: true);
    }
}
