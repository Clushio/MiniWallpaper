using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private sealed class TodoSelection(TodoDraft draft)
    {
        internal string? Category = draft.CategoryId;
        internal HashSet<string> Tags = [.. draft.TagIds];
    }

    private TodoSelection AddTodoLabels(Panel body, TodoDraft draft)
    {
        var selection = new TodoSelection(draft);
        var button = new Button { Style = (Style)FindResource("FlatButton"), HorizontalContentAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(button, "设置分类和标签");
        AddTodoField(body, "分类和标签", button);
        UpdateLabel();
        button.Click += (_, _) =>
        {
            ChooseLabels(selection);
            if (!todo.Labels.Any(label => label.Id == selection.Category))
                selection.Category = null;
            selection.Tags.RemoveWhere(id => !todo.Labels.Any(label => label.Id == id));
            UpdateLabel();
        };
        return selection;

        void UpdateLabel()
        {
            var category = todo.Labels.FirstOrDefault(label => label.Id == selection.Category);
            var text = category?.Name ?? "未分类";
            foreach (var label in todo.Labels.Where(label => selection.Tags.Contains(label.Id)))
                text += "   #" + label.Name;
            button.Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = category?.Color is int color ? UsageChart.CategoryInk(color) : (Brush)FindResource("SecondaryInkBrush") };
            button.ToolTip = text;
        }
    }

    private void ChooseLabels(TodoSelection selection)
    {
        var popup = new PopupWindow("待办分类和标签", this, 430);
        var body = new StackPanel();
        popup.Body.Content = new ScrollViewer { MaxHeight = 450, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body };
        popup.SetActions("确定");
        var category = selection.Category;
        var tags = new HashSet<string>(selection.Tags);
        var feedback = TodoFeedback();
        Render();
        if (popup.ShowDialog() == true)
        {
            selection.Category = category;
            selection.Tags = tags;
        }

        void Render()
        {
            body.Children.Clear();
            Group(false);
            Group(true);
            body.Children.Add(feedback);
        }

        void Group(bool tag)
        {
            var group = tag ? "标签" : "分类";
            var heading = new DockPanel { Margin = new(0, 8, 0, 6) };
            var create = DrawerButton("新建" + group, () => Edit(null, tag));
            create.Margin = new();
            DockPanel.SetDock(create, Dock.Right);
            heading.Children.Add(create);
            heading.Children.Add(new TextBlock { Text = tag ? "标签 · 可多选" : "分类", VerticalAlignment = VerticalAlignment.Center,
                Style = (Style)FindResource("DashboardSectionTitle") });
            body.Children.Add(heading);
            if (!tag)
            {
                var clear = new RadioButton { Content = "未分类", GroupName = "TaskCategory", IsChecked = category is null,
                    Style = (Style)FindResource("UsageTab") };
                clear.Checked += (_, _) => category = null;
                body.Children.Add(clear);
            }
            foreach (var label in todo.Labels.Where(value => value.IsTag == tag))
            {
                var row = new DockPanel { Margin = new(0, 3, 0, 0) };
                foreach (var action in new[] { "删除", "编辑" })
                {
                    var button = DrawerButton(action, () => { if (action == "编辑") Edit(label, tag); else Remove(label); });
                    button.Margin = new(4, 0, 0, 0);
                    AutomationProperties.SetName(button, action + label.Name);
                    DockPanel.SetDock(button, Dock.Right);
                    row.Children.Add(button);
                }
                var title = new TextBlock { Text = label.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                if (label.Color is int color)
                {
                    title.Foreground = UsageChart.CategoryInk(color);
                    var choose = new RadioButton { GroupName = "TaskCategory", Content = title, IsChecked = category == label.Id,
                        Style = (Style)FindResource("UsageTab") };
                    choose.Checked += (_, _) => category = label.Id;
                    row.Children.Add(choose);
                }
                else
                {
                    var choose = new CheckBox { Content = title, IsChecked = tags.Contains(label.Id), VerticalAlignment = VerticalAlignment.Center,
                        Style = (Style)FindResource("DarkCheck") };
                    choose.Checked += (_, _) => tags.Add(label.Id);
                    choose.Unchecked += (_, _) => tags.Remove(label.Id);
                    row.Children.Add(choose);
                }
                body.Children.Add(row);
            }
        }

        async void Edit(TodoLabel? label, bool tag)
        {
            var result = PromptLabel(popup, label?.Name, label?.Color, tag, todo.Labels.Where(value =>
                value.IsTag == tag && value.Id != label?.Id).Select(value => (value.Name, value.Color ?? 0)));
            if (result is null)
                return;
            var updated = new TodoLabel(label?.Id ?? Guid.NewGuid().ToString("N"), result.Value.Name, tag ? null : result.Value.Color);
            await Apply(() => todo.SaveLabelAsync(updated), () =>
            {
                if (label is not null) return;
                if (tag) tags.Add(updated.Id);
                else category = updated.Id;
            });
        }

        async void Remove(TodoLabel label)
        {
            if (!PopupWindow.Confirm(popup, label.IsTag ? "删除标签" : "删除分类",
                $"立即移除「{label.Name}」及其关联，保留全部待办。", "删除", destructive: true))
                return;
            await Apply(() => todo.DeleteLabelAsync(label), () =>
            {
                tags.Remove(label.Id);
                if (category == label.Id) category = null;
            });
        }

        async Task Apply(Func<Task> action, Action success)
        {
            popup.IsEnabled = false;
            if (await SaveTodoChangeAsync(action, feedback))
            {
                success();
                Render();
            }
            popup.IsEnabled = true;
        }
    }
}
