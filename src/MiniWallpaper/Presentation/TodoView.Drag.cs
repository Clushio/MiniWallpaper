using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class TodoView
{
    private readonly DispatcherTimer hover = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private FrameworkElement? hoveredDate;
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
            if (InterfaceMotion.Enabled)
                DragCard.BeginAnimation(OpacityProperty, InterfaceMotion.Reveal(.25, 140));
        }
        const double gap = 14;
        var width = DragCard.Width + gap;
        var height = DragCard.ActualHeight + gap;
        Canvas.SetLeft(DragCard, Math.Max(0, p.X + width < ActualWidth ? p.X + gap : p.X - width));
        Canvas.SetTop(DragCard, Math.Max(0, p.Y + height < ActualHeight ? p.Y + gap : p.Y - height));
        if (TimelineHost.IsVisible && !state.Item.Completed)
            timeline.FollowEdge(e);
        if (TodoScroll.ScrollableHeight > 0 && (p.Y < 25 || p.Y > ActualHeight - 25))
            TodoScroll.ScrollToVerticalOffset(TodoScroll.VerticalOffset + (p.Y < 25 ? -14 : 14));
        if (hoveredDate is { } button && !new Rect(button.RenderSize).Contains(e.GetPosition(button)))
            StopHover();
    }

    private void HoverDate(FrameworkElement button)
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
        RenderCalendar(duringDrag: true);
    }
}
