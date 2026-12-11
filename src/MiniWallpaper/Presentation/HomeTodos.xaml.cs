using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class HomeTodos : UserControl
{
    private sealed record TaskLine(TodoItem Item)
    {
        public string Title => Item.Draft.Title;
        public string Time => Item.Draft.Start is null ? "" : TodoView.TimeLabel(Item.Draft);
    }

    public HomeTodos() => InitializeComponent();

    internal event Action? CreateRequested;
    internal event Action? AllRequested;
    internal event Action<TodoItem>? EditRequested;

    internal void Present(IReadOnlyList<TodoItem> today, int unscheduled, int overdue, string? error)
    {
        var finished = today.Count(item => item.Completed);
        Summary.Text = error ?? (today.Count == 0 ? "今天还没有安排待办。" : $"{today.Count} 项待办，已完成 {finished} 项");
        Completion.Visibility = today.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Completion.Ratio = today.Count == 0 ? 0 : finished / (double)today.Count;
        AutomationProperties.SetHelpText(Completion, Summary.Text);
        var visible = today.Where(item => !item.Completed).Take(3).Select(item => new TaskLine(item)).ToArray();
        if (!Upcoming.Items.Cast<TaskLine>().SequenceEqual(visible))
            Upcoming.ItemsSource = visible;
        Unscheduled.Text = $"另有 {unscheduled} 项未安排";
        Unscheduled.Visibility = unscheduled == 0 ? Visibility.Collapsed : Visibility.Visible;
        Overdue.Text = $"{overdue} 项逾期";
        Overdue.Visibility = overdue == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void CreateTodo(object sender, RoutedEventArgs e) => CreateRequested?.Invoke();
    private void OpenAll(object sender, RoutedEventArgs e) => AllRequested?.Invoke();

    private void OpenTodo(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TaskLine row })
            EditRequested?.Invoke(row.Item);
    }
}
