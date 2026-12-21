using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal sealed record TodoDragState(TodoItem Item, double OffsetMinutes);

internal static class TodoDrag
{
    private const string Format = "MiniWallpaper.Todo.Task";
    private sealed class Gesture { internal bool Dragged { get; set; } }
    private static readonly ConditionalWeakTable<Button, Gesture> sources = new();
    private static TodoDragState? current;
    private static Action? clearOnEnd;
    internal static TodoDragState? Current => current;
    internal static bool InProgress => current is not null;

    internal static bool CanOpen(Button button) => !sources.TryGetValue(button, out var gesture) || !gesture.Dragged;

    internal static void Source(Button button, Func<TodoItem?> read, Action? open, Action finished, double minuteHeight = 0, Func<bool>? allowHistory = null)
    {
        if (sources.TryGetValue(button, out _))
            return;
        var gesture = new Gesture();
        sources.Add(button, gesture);
        Point? pressed = null;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            gesture.Dragged = false;
            pressed = read() is { } task && (!task.Completed || allowHistory?.Invoke() == true) ? e.GetPosition(button) : null;
        };
        button.PreviewKeyDown += (_, _) => gesture.Dragged = false;
        if (open is not null)
            button.Click += (_, _) => { if (!gesture.Dragged) open(); };
        button.PreviewMouseMove += (_, e) =>
        {
            if (current is not null || pressed is not { } anchor || e.LeftButton != MouseButtonState.Pressed
                || read() is not { } item || (item.Completed && allowHistory?.Invoke() != true))
                return;
            var cursor = e.GetPosition(button);
            if (Math.Abs(cursor.X - anchor.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(cursor.Y - anchor.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            e.Handled = true;
            pressed = null;
            gesture.Dragged = true;
            current = new(item, minuteHeight > 0 ? Math.Max(0, anchor.Y) / minuteHeight : 0);
            try
            {
                DragDrop.DoDragDrop(button, new DataObject(Format, item.Id.ToString("N")), DragDropEffects.Move);
            }
            finally
            {
                clearOnEnd?.Invoke();
                clearOnEnd = null;
                current = null;
                finished();
            }
        };
    }

    internal static void Target(FrameworkElement target, Func<TodoDragState, Point, TodoSlot?> destination,
        Action<TodoDragState, TodoSlot> preview, Action clear, Action<Guid, TodoSlot> save)
    {
        target.AllowDrop = true;
        target.DragEnter += Preview;
        target.DragOver += Preview;
        target.DragLeave += (_, e) =>
        {
            var p = e.GetPosition(target);
            if (p.X < 0 || p.Y < 0 || p.X >= target.ActualWidth || p.Y >= target.ActualHeight)
                Clear();
        };
        target.Drop += (_, e) =>
        {
            var result = Read(e);
            Clear();
            e.Effects = result is null ? DragDropEffects.None : DragDropEffects.Move;
            e.Handled = true;
            if (result is { } proposed)
                save(proposed.State.Item.Id, proposed.Slot);
        };

        void Clear()
        {
            clear();
            if (clearOnEnd == clear)
                clearOnEnd = null;
        }

        (TodoDragState State, TodoSlot Slot)? Read(DragEventArgs e)
        {
            if (current is not { Item.Completed: false } state || !e.Data.GetDataPresent(Format, autoConvert: false))
                return null;
            var slot = destination(state, e.GetPosition(target));
            return slot is not null && slot.Date >= TodoDraft.FirstSupportedDate && slot.Date <= TodoDraft.LastSupportedDate
                ? (state, slot) : null;
        }

        void Preview(object sender, DragEventArgs e)
        {
            if (Read(e) is { } result)
            {
                if (clearOnEnd != clear)
                    clearOnEnd?.Invoke();
                clearOnEnd = clear;
                preview(result.State, result.Slot);
                e.Effects = DragDropEffects.Move;
            }
            else
            {
                Clear();
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }
    }
}
