using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    private void EnableTrackDrop(DayTrack track, IReadOnlyList<TodoItem> items, TodoOptions options)
    {
        TodoDrag.Target(track, (state, point) => TodoPlan.Place(state.Item, track.Date, point.Y / MinuteHeight - state.OffsetMinutes,
                options.DefaultDuration),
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
                Height = 4, Width = 18, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = upper ? VerticalAlignment.Top : VerticalAlignment.Bottom,
                Cursor = Cursors.SizeNS, Background = Brushes.Transparent, Focusable = true,
                ToolTip = upper ? "调整开始时间" : "调整结束时间",
            };
            var template = new ControlTemplate(typeof(Thumb));
            var panel = new FrameworkElementFactory(typeof(Border));
            panel.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            template.VisualTree = panel;
            thumb.Template = template;
            block.Children.Add(thumb);
            var origin = TodoPlan.Minute((upper ? item.Draft.Start : item.Draft.End)!.Value);
            var delta = 0d;
            TodoSlot? candidate = null;
            thumb.DragStarted += (_, _) =>
            {
                resizing = true;
                delta = 0;
                candidate = null;
                thumb.Focus();
            };
            thumb.DragDelta += (_, movement) =>
            {
                delta += movement.VerticalChange;
                candidate = TodoPlan.Resize(item, upper, origin + delta / MinuteHeight);
                if (candidate is { } slot)
                    PreviewTime(track, item, slot, items);
            };
            thumb.DragCompleted += (_, result) =>
            {
                resizing = false;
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
        previewTrack.Children.Remove(previewBlock);
        previewTrack = null;
        previewBlock = null;
        previewLabel = null;
    }
}
