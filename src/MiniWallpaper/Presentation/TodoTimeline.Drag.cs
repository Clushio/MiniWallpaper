using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal sealed partial class TodoTimeline
{
    private DayTrack? previewTrack;
    private Border? previewBlock;
    private TextBlock? previewLabel;
    private bool resizing;
    internal bool IsResizing => resizing;
    internal event Action<Guid, TodoSlot>? ScheduleRequested;
    internal event Action? GestureEnded;

    private readonly DispatcherTimer scrollTimer = new() { Interval = TimeSpan.FromMilliseconds(32) };
    private double scrollSpeed;
    private Action? refreshSlot;

    internal void RevealDate(DateOnly day)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            var track = dayTracks.FirstOrDefault(track => track.Date == day);
            if (track is null || !IsVisible)
                return;
            var x = track.TranslatePoint(new Point(), this).X;
            ScrollToHorizontalOffset(HorizontalOffset + x - (ViewportWidth - track.ActualWidth) / 2);
        });
    }

    internal FrameworkElement? ViewportHost { get; init; }

    internal void FollowEdge(DragEventArgs e)
    {
        var p = e.GetPosition(vertical);
        if (p.X < Gutter || p.X > vertical.ActualWidth || p.Y < -16 || p.Y > vertical.ActualHeight + 75)
            StopScrolling();
        else if (p.Y < 0 || p.Y >= vertical.ViewportHeight)
            AutoScroll(p.Y, null);
    }

    private void AutoScroll(double y, Action? update)
    {
        var viewport = Math.Min(vertical.ViewportHeight, vertical.ActualHeight);
        if (ViewportHost is { IsVisible: true } host)
            viewport = Math.Min(viewport, host.ActualHeight - vertical.TranslatePoint(new Point(), host).Y);
        var edge = Math.Min(42, viewport / 4);
        var distance = y < edge ? y - edge : Math.Max(0, y - viewport + edge);
        scrollSpeed = Math.Clamp(distance * .38, -17, 17);
        if (Math.Abs(scrollSpeed) < 1 || viewport <= 0)
        {
            StopScrolling();
            return;
        }
        refreshSlot = update;
        scrollTimer.Start();
    }

    private void ScrollStep(object? sender, EventArgs e)
    {
        if ((!TodoDrag.InProgress && !resizing) || !IsVisible)
        {
            StopScrolling();
            return;
        }
        var next = Math.Clamp(vertical.VerticalOffset + scrollSpeed, 0, vertical.ScrollableHeight);
        if (next == vertical.VerticalOffset)
            return;
        vertical.ScrollToVerticalOffset(next);
        vertical.UpdateLayout();
        refreshSlot?.Invoke();
    }

    internal void StopScrolling()
    {
        scrollTimer.Stop();
        refreshSlot = null;
    }

    private void EnableTrackDrop(DayTrack track, IReadOnlyList<TodoItem> items, TodoOptions options)
    {
        TodoDrag.Target(track, (state, point) =>
        {
            var y = point.Y - vertical.VerticalOffset;
            TodoSlot Slot() => TodoPlan.Place(state.Item, track.Date,
                (y + vertical.VerticalOffset) / MinuteHeight - state.OffsetMinutes, options.DefaultDuration);
            AutoScroll(y, () => PreviewTime(track, state.Item, Slot(), items));
            return Slot();
        },
            (state, slot) => PreviewTime(track, state.Item, slot, items), () => ClearPreview(track),
            (id, slot) => ScheduleRequested?.Invoke(id, slot));
    }

    private void EnableAllDayDrop(FrameworkElement field, DateOnly date)
    {
        TodoDrag.Target(field, (_, _) => new(date),
            (_, _) => { ClearPreview(); field.Opacity = .72; }, () => field.Opacity = 1,
            (id, slot) => ScheduleRequested?.Invoke(id, slot));
    }

    private void AddResizeHandles(Grid block, DayTrack track, TodoItem item, IReadOnlyList<TodoItem> items)
    {
        if (item.Completed)
            return;
        AddHandle(true);
        AddHandle(false);

        void AddHandle(bool upper)
        {
            var thumb = new Thumb
            {
                Height = block.Parent is Border { Height: < 22 } ? 3 : 6, HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = upper ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                Cursor = Cursors.SizeNS, Background = Brushes.Transparent, Focusable = true,
                ToolTip = upper ? "调整开始时间" : "调整结束时间",
            };
            var template = new ControlTemplate(typeof(Thumb));
            var panel = new FrameworkElementFactory(typeof(Border));
            panel.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            var grip = new FrameworkElementFactory(typeof(Border));
            grip.SetValue(Border.BackgroundProperty, Brush("AccentBrush"));
            grip.SetValue(FrameworkElement.WidthProperty, 17d);
            grip.SetValue(FrameworkElement.HeightProperty, 2d);
            grip.SetValue(FrameworkElement.VerticalAlignmentProperty, upper ? VerticalAlignment.Top : VerticalAlignment.Bottom);
            grip.SetValue(Border.CornerRadiusProperty, new CornerRadius(1));
            panel.AppendChild(grip);
            template.VisualTree = panel;
            thumb.Opacity = .36;
            thumb.MouseEnter += (_, _) => thumb.Opacity = 1;
            thumb.MouseLeave += (_, _) => thumb.Opacity = .36;
            thumb.Template = template;
            block.Children.Add(thumb);
            var origin = TodoPlan.Minute((upper ? item.Draft.Start : item.Draft.End)!.Value);
            TodoSlot? candidate = null;
            thumb.DragStarted += (_, _) =>
            {
                resizing = true;
                candidate = null;
                thumb.Focus();
            };
            thumb.DragDelta += (_, movement) =>
            {
                // Thumb reports displacement relative to its original grab point. The block stays fixed until release.
                var y = origin * MinuteHeight - vertical.VerticalOffset + movement.VerticalChange;
                void Update()
                {
                    candidate = TodoPlan.Resize(item, upper, (y + vertical.VerticalOffset) / MinuteHeight);
                    if (candidate is { } slot)
                        PreviewTime(track, item, slot, items);
                }
                Update();
                if (thumb.IsDragging)
                    AutoScroll(y, Update);
            };
            thumb.DragCompleted += (_, result) =>
            {
                resizing = false;
                StopScrolling();
                ClearPreview();
                if (!result.Canceled && candidate is { } slot)
                    ScheduleRequested?.Invoke(item.Id, slot);
                GestureEnded?.Invoke();
            };
            thumb.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape && thumb.IsDragging)
                {
                    thumb.CancelDrag();
                    e.Handled = true;
                }
            };
        }
    }

    private void PreviewTime(DayTrack track, TodoItem item, TodoSlot slot, IReadOnlyList<TodoItem> items)
    {
        if (slot is not { Start: { } start, End: { } end })
            return;
        if (!ReferenceEquals(previewTrack, track))
        {
            ClearPreview();
            previewTrack = track;
            previewLabel = new TextBlock { FontSize = 11, Margin = new(5, 2, 4, 0), TextTrimming = TextTrimming.CharacterEllipsis };
            previewBlock = new Border
            {
                Background = Brush("SelectedBrush"), BorderThickness = new(1), CornerRadius = new(5),
                Opacity = .84, Child = previewLabel, IsHitTestVisible = false, ClipToBounds = true,
            };
            Canvas.SetLeft(previewBlock, 1);
            Panel.SetZIndex(previewBlock, 4);
            track.Children.Add(previewBlock);
            if (InterfaceMotion.Enabled)
                previewBlock.BeginAnimation(OpacityProperty, new DoubleAnimation(.46, .84, TimeSpan.FromMilliseconds(110)));
        }
        var conflicts = TodoPlan.Conflicts(items, item.Id, slot).Length > 0;
        Canvas.SetTop(previewBlock!, TodoPlan.Minute(start) * MinuteHeight);
        previewBlock!.Height = Math.Max(12, (end - start).TotalMinutes * MinuteHeight);
        previewBlock.Width = Math.Max(1, track.ActualWidth - 2);
        previewBlock.BorderBrush = Brush(conflicts ? "WarningInkBrush" : "AccentBrush");
        previewLabel!.Text = $"{start:HH:mm}–{end:HH:mm}{(conflicts ? " · 时间冲突" : "")}";
    }

    private void ClearPreview(DayTrack? track = null)
    {
        if (previewTrack is null || (track is not null && !ReferenceEquals(previewTrack, track)))
            return;
        if (track is not null)
            StopScrolling();
        previewTrack.Children.Remove(previewBlock);
        previewTrack = null;
        previewBlock = null;
        previewLabel = null;
    }
}
