using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MiniWallpaper.Presentation;

public sealed class HomeScrollViewer : ScrollViewer
{
    private readonly TranslateTransform shift = new();
    private double position, target, origin, initialSlope, duration;
    private long started, lastCommit;
    private double scale;
    private TimeSpan lastRender;
    internal event Action? WheelMoved;
    internal bool Moving => started != 0;
    internal double DisplayedOffset => VerticalOffset - shift.Y;

    public HomeScrollViewer()
    {
        Unloaded += (_, _) => StopWheel();
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopWheel(); };
        PreviewMouseMove += (_, e) =>
        {
            // A stationary pointer can otherwise select each chart under it
            // while the page moves. Mouse-down ends the animation before clicks.
            if (Moving && e.LeftButton == MouseButtonState.Released) e.Handled = true;
        };
        PreviewMouseDown += (_, _) => StopWheel();
        PreviewKeyDown += (_, _) => StopWheel();
        SizeChanged += (_, _) => StopWheel();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0) return;
        e.Handled = true;
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0 || ScrollableHeight <= 0 || ScrollInfo is null) return;

        double distance = -(double)e.Delta / Mouse.MouseWheelDeltaForOneLine *
            (lines < 0 ? ViewportHeight : 16d * lines);
        if (!InterfaceMotion.Enabled || !IsVisible || Content is not FrameworkElement content)
        {
            StopWheel();
            ScrollInfo.SetVerticalOffset(Math.Clamp(VerticalOffset + distance, 0, ScrollableHeight));
            return;
        }

        var now = Stopwatch.GetTimestamp();
        bool starting = !Moving;
        if (starting) position = target = VerticalOffset;
        double speed = starting ? 0 : Velocity(now);
        if ((target - position) * distance < 0)
        {
            // Reverse from the displayed position, discarding outstanding travel.
            target = position;
            speed = 0;
        }
        double next = Math.Clamp(target + distance, 0, ScrollableHeight);
        if (next == target)
        {
            if (target == position) StopWheel();
            return;
        }
        target = next;
        origin = position;
        duration = Math.Abs(distance) < 24 ? 78 : 112;
        // Cubic Hermite easing preserves velocity across successive detents.
        // Bound the initial slope to keep each segment monotonic.
        initialSlope = speed == 0 ? 1.55 : Math.Clamp(speed * duration / (target - origin), .65, 2.5);
        started = now;
        if (starting)
        {
            scale = VisualTreeHelper.GetDpi(this).DpiScaleY;
            if (content.RenderTransform != shift) content.RenderTransform = shift;
            lastRender = TimeSpan.MinValue;
            CompositionTarget.Rendering += AdvanceWheel;
            Move(8 / duration);
        }
        // Commit the logical destination only on input. Intervening frames use
        // a render translation instead of rearranging the entire dashboard.
        if (starting || Stopwatch.GetElapsedTime(lastCommit, now).TotalMilliseconds >= 42)
        {
            lastCommit = now;
            ScrollInfo.SetVerticalOffset(target);
        }
    }

    private double Progress(long now) => Math.Min(1, Stopwatch.GetElapsedTime(started, now).TotalMilliseconds / duration);

    private double Velocity(long now)
    {
        double t = Progress(now);
        return (target - origin) / duration * (1 - t) * (6 * t + initialSlope * (1 - 3 * t));
    }

    private void AdvanceWheel(object? sender, EventArgs args)
    {
        var time = ((RenderingEventArgs)args).RenderingTime;
        if (lastRender == time) return;
        lastRender = time;
        double t = Progress(Stopwatch.GetTimestamp());
        if (t >= 1 || !InterfaceMotion.Enabled)
        {
            position = Math.Min(target, ScrollableHeight);
            StopWheel();
            return;
        }
        Move(Math.Max(t, 8 / duration));
    }

    private void Move(double t)
    {
        double blend = t * (t * (3 - 2 * t) + initialSlope * (1 - t) * (1 - t));
        position = Math.Clamp(origin + (target - origin) * blend, 0, ScrollableHeight);
        UpdateShift();
    }

    private void UpdateShift()
    {
        // Snap to device pixels so glyphs keep their edge as the dashboard moves.
        double next = Math.Round((VerticalOffset - position) * scale) / scale;
        if (next == shift.Y) return;
        shift.Y = next;
        WheelMoved?.Invoke();
    }

    protected override void OnScrollChanged(ScrollChangedEventArgs e)
    {
        if (Moving)
        {
            if (e.ExtentHeightChange != 0 || e.ViewportHeightChange != 0) StopWheel();
            else UpdateShift();
        }
        base.OnScrollChanged(e);
    }

    internal void StopWheel()
    {
        if (!Moving) return;
        CompositionTarget.Rendering -= AdvanceWheel;
        started = 0;
        shift.Y = 0;
        ScrollInfo?.SetVerticalOffset(position);
        WheelMoved?.Invoke();
    }
}
