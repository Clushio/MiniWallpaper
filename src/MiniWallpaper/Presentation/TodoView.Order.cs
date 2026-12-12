using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class TodoView
{
    private TodoSort sort;
    internal event Action<TodoSort>? SortRequested;
    internal event Action<Guid, Guid, bool>? ReorderRequested;

    internal void ConfigureSort(TodoSort mode)
    {
        sort = mode;
        if (mode == TodoSort.State)
            query = query with { IncludeHistory = true };
        TaskSort.ItemsSource = new[] { "默认排序", "手动排序", "截止时间", "优先级", "创建时间", "完成状态" };
        TaskSort.SelectedIndex = (int)mode;
        TaskSort.SelectionChanged += (_, _) =>
        {
            if (TaskSort.SelectedIndex < 0) return;
            sort = (TodoSort)TaskSort.SelectedIndex;
            if (sort == TodoSort.State)
                ApplyFilter(query with { IncludeHistory = true }, 1);
            else
                RenderTasks();
            SortRequested?.Invoke(sort);
        };
    }

    private void SetReorderTarget(Button button)
    {
        if (button.ReadLocalValue(AllowDropProperty) != DependencyProperty.UnsetValue)
            return;
        button.AllowDrop = true;
        var line = (Border)button.Parent;
        button.DragOver += (_, e) => Position(e, false);
        button.Drop += (_, e) => Position(e, true);
        button.DragLeave += (_, _) => Clear();
        button.PreviewKeyDown += (_, e) =>
        {
            if (sort != TodoSort.Manual || Keyboard.Modifiers != ModifierKeys.Alt || e.Key != Key.System ||
                e.SystemKey is not (Key.Up or Key.Down) || button.DataContext is not TaskRow row)
                return;
            var after = e.SystemKey == Key.Down;
            var next = TaskRows.Items.IndexOf(row) + (after ? 1 : -1);
            if (next >= 0 && next < TaskRows.Items.Count && TaskRows.Items[next] is TaskRow target)
                ReorderRequested?.Invoke(row.Item.Id, target.Item.Id, after);
            e.Handled = true;
        };

        void Clear() => line.BorderBrush = Brushes.Transparent;

        void Position(DragEventArgs e, bool drop)
        {
            if (sort != TodoSort.Manual || TodoDrag.Current is not { } state ||
                button.DataContext is not TaskRow row || state.Item.Id == row.Item.Id)
                return;
            var p = e.GetPosition(button);
            var after = p.Y >= button.ActualHeight / 2;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
            if (drop)
            {
                Clear();
                ReorderRequested?.Invoke(state.Item.Id, row.Item.Id, after);
                return;
            }
            var y = e.GetPosition(TaskList).Y;
            if (y < 25) TaskList.LineUp();
            else if (y > TaskList.ActualHeight - 25) TaskList.LineDown();
            line.BorderThickness = after ? new(0, 0, 0, 2) : new(0, 2, 0, 0);
            line.BorderBrush = (Brush)FindResource("AccentBrush");
            DragHint.Text = after ? "放到此任务之后" : "放到此任务之前";
        }
    }
}
