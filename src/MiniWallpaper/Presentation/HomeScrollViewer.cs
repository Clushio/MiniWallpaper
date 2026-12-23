using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MiniWallpaper.Presentation;

public sealed class HomeScrollViewer : ScrollViewer
{
    private const double DurationMs = 112;
    private double position, target, remaining;
    private long lastFrame;

    public HomeScrollViewer()
    {
        Unloaded += (_, _) => StopWheel();
        IsVisibleChanged += (_, _) => { if (!IsVisible) StopWheel(); };
        PreviewMouseDown += (_, _) => StopWheel();
        PreviewKeyDown += (_, _) => StopWheel();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0) return;
        e.Handled = true;
        int lines = SystemParameters.WheelScrollLines;
        if (lines == 0 || ScrollableHeight <= 0) return;

        // Match WPF's 16 DIP line step but preserve fractional detents from
        // precision wheels. Only the unconsumed distance in this direction carries over.
        double distance = -(double)e.Delta / Mouse.MouseWheelDeltaForOneLine *
            (lines < 0 ? ViewportHeight : 16d * lines);
        bool starting = remaining <= 0;
        if (starting || (target - position) * distance < 0)
            target = position = VerticalOffset;
        target = Math.Clamp(target + distance, 0, ScrollableHeight);
        if (!InterfaceMotion.Enabled || !IsVisible || target == position)
        {
            StopWheel();
            ScrollInfo?.SetVerticalOffset(target);
            return;
        }

        remaining = DurationMs;
        if (starting)
        {
            lastFrame = Stopwatch.GetTimestamp();
            CompositionTarget.Rendering += AdvanceWheel;
            // Respond in the input frame instead of waiting for the next layout.
            MoveByTime(8);
        }
    }

    private void AdvanceWheel(object? sender, EventArgs args)
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = Stopwatch.GetElapsedTime(lastFrame, now).TotalMilliseconds;
        if (elapsed < 4) return;
        lastFrame = now;
        MoveByTime(Math.Min(elapsed, 24));
    }

    private void MoveByTime(double elapsed)
    {
        target = Math.Min(target, ScrollableHeight);
        // Quadratic ease-out, retargeted in place. A burst of wheel messages
        // still queues just one physical scroll for each rendering frame.
        double step = Math.Min(remaining, elapsed);
        double t = step / remaining;
        position += (target - position) * t * (2 - t);
        if (step >= remaining || Math.Abs(target - position) < .5 || !InterfaceMotion.Enabled)
        {
            position = target;
            StopWheel();
        }
        else remaining -= step;
        // We're already on the UI thread just before layout. Updating the presenter
        // directly avoids a queued ScrollViewer command one frame behind the wheel.
        ScrollInfo?.SetVerticalOffset(position);
    }

    internal void StopWheel()
    {
        if (remaining <= 0) return;
        CompositionTarget.Rendering -= AdvanceWheel;
        remaining = 0;
    }
}
