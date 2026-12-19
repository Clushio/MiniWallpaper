using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;

namespace MiniWallpaper;

public partial class MainWindow
{
    private FrameworkElement? editorFooter;
    private bool linkedEditor;

    private async Task<bool> ChangeListAsync(Guid? id, string message, Func<TodoUndo, Task> change)
    {
        var undo = new TodoUndo(todo.Items, id);
        if (!await SaveTodoChangeAsync(() => change(undo))) return false;
        undo.Record(todo.Items);
        TodoPage.Notify(message, async () =>
        {
            if (await SaveTodoChangeAsync(() => todo.UndoAsync(undo)))
                TodoPage.Notify("操作已撤销");
        });
        return true;
    }

    private void ConfigureLinkedEditor()
    {
        TodoPage.DetailsRequested += draft => ShowTodoEditor(null, quick: draft);
        TodoPage.QuickRequested += async draft =>
        {
            var id = Guid.NewGuid();
            if (!await SaveTodoChangeAsync(() => todo.SaveAsync(id, draft))) return false;
            TodoPage.RevealSaved(id, true);
            TodoPage.Notify("已添加");
            return true;
        };
        TodoPage.StepsRequested += async (item, steps) =>
        {
            var current = todo.Items.FirstOrDefault(t => t.Id == item.Id);
            if (current is null || !current.Draft.Steps.SequenceEqual(item.Draft.Steps)) return false;
            return await ChangeListAsync(item.Id, "子任务已更新", _ => todo.SaveAsync(item.Id, current.Draft with { Steps = steps }));
        };
        TodoPage.ActionRequested += async (item, action) =>
        {
            switch (action)
            {
                case "详情": ShowTodoEditor(item); break;
                case "推迟到明天":
                    if (await ChangeListAsync(item.Id, "已移到明天", _ => PostponeTodoAsync(item))) TodoPage.RevealSaved(item.Id, false);
                    break;
                case "复制":
                    var copy = item.Draft with { Title = item.Draft.Title[..Math.Min(155, item.Draft.Title.Length)] + " · 副本",
                        Steps = item.Draft.Steps.Select(step => step with { Done = false }).ToArray() };
                    var id = Guid.NewGuid();
                    if (await ChangeListAsync(id, "已复制待办", _ => todo.SaveAsync(id, copy))) TodoPage.RevealSaved(id, true);
                    break;
                case "移出归档": await ChangeListAsync(item.Id, "已移出归档", _ => todo.UnarchiveAsync(item.Id)); break;
                case "跳过本次": await ChangeListAsync(item.Id, "已跳过本次", undo => todo.SkipAsync(item.Id)); break;
                case "归档": await ChangeListAsync(item.Id, "已归档", undo => todo.ArchiveAsync(item.Id)); break;
                case "删除":
                    if (PopupWindow.Confirm(this, "删除待办", $"确定删除「{item.Draft.Title}」？", "删除", destructive: true))
                        await ChangeListAsync(item.Id, "已删除待办", undo => todo.DeleteAsync(item.Id, undo));
                    break;
            }
        };
        UsageDrawer.SizeChanged += (_, _) => { if (linkedEditor) ArrangeEditor(); };
    }

    private void SetEditorLayout(FrameworkElement footer, bool linked)
    {
        editorFooter = footer;
        linkedEditor = linked;
        ArrangeEditor();
    }

    private void ArrangeEditor()
    {
        var split = linkedEditor && UsageDrawer.ActualWidth >= 780;
        TodoPage.Margin = split ? new Thickness(0, 0, 406, 0) : new();
        UsageDrawer.SetEditorFooter(editorFooter, split);
    }

    private void CloseLinkedEditor()
    {
        if (editorFooter is null) return;
        editorFooter = null;
        linkedEditor = false;
        TodoPage.StopEditing();
        ArrangeEditor();
    }

    private Grid WithHint(TextBox field, string hint)
    {
        var host = new Grid();
        field.Padding = new(4, 4, 4, 4);
        field.BorderThickness = new(0);
        field.Background = Brushes.Transparent;
        var watermark = new TextBlock { Text = hint, Margin = new(6, 5, 0, 5), FontSize = field.FontSize,
            VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false,
            Foreground = (Brush)FindResource("SecondaryInkBrush") };
        void Update() => watermark.Visibility = field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Update();
        field.TextChanged += (_, _) => Update();
        host.Children.Add(field);
        host.Children.Add(watermark);
        return host;
    }

    private void AddEditorRow(Panel body, string label, FrameworkElement field)
    {
        var row = new DockPanel { Margin = new(0, 6, 0, 5) };
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Width = 96 });
        row.Children.Add(field);
        body.Children.Add(row);
    }
}
