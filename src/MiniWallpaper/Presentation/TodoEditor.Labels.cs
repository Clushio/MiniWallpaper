using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Shapes;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

internal partial class TodoEditor
{
    private readonly TextBlock labelValue = new();

    private void BuildDetails()
    {
        var levels = Segments(["低", "中", "高"], (int)priority, i => { priority = (TodoPriority)i; Refresh(); }, priorities: true);
        levels.Width = 149;
        Details.Children.Add(Property("flag", "优先级", levels));
        Details.Children.Add(Summary("label", "分类和标签", "设置分类和标签", labelValue, LabelsPage));
    }

    private void UpdateLabels()
    {
        var current = todo.Labels.FirstOrDefault(label => label.Id == category);
        labelValue.Inlines.Clear();
        if (current?.Color is { } color)
            labelValue.Inlines.Add(new Run("●  ") { Foreground = UsageChart.CategoryInk(color), FontSize = 10 });
        labelValue.Inlines.Add(current?.Name ?? "未分类");
        foreach (var tag in todo.Labels.Where(t => tags.Contains(t.Id)))
            labelValue.Inlines.Add("  #" + tag.Name);
        labelValue.Foreground = Ink(current is not null || tags.Count > 0 ? "AccentBrush" : "SecondaryInkBrush");
    }

    private void LabelsPage()
    {
        var picked = category;
        var selected = new HashSet<string>(tags);
        var managing = false;
        Render();

        void Render()
        {
            Page("分类和标签", "确定", () =>
            {
                category = picked;
                tags = selected;
                MainPage();
            }, returnTo: managing ? () => { managing = false; Render(); } : MainPage,
                secondary: managing ? "返回选择" : "管理分类和标签", secondaryClick: () => { managing = !managing; Render(); });
            Group(false);
            Options.Children.Add(new Border { Style = (Style)FindResource("Rule") });
            Group(true);
        }

        void Group(bool tag)
        {
            var name = tag ? "标签" : "分类";
            var header = new DockPanel { Margin = new(0, 6, 0, 10) };
            var create = ButtonFor("新建" + name, () => Edit(tag, null));
            create.Content = Caption("plus", "新建" + name, "AccentBrush", 5);
            DockPanel.SetDock(create, Dock.Right);
            header.Children.Add(create);
            header.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            header.Children.Add(new TextBlock { Text = tag ? "可多选" : "单选", Foreground = Ink("SecondaryInkBrush"),
                FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new(10, 0, 0, 0) });
            Options.Children.Add(header);
            var chips = new WrapPanel { Margin = new(-3, 0, 0, 14) };
            if (!managing && !tag)
                chips.Children.Add(Chip("未分类", () => { picked = null; Render(); }, picked is null));
            foreach (var label in todo.Labels.Where(label => label.IsTag == tag))
            {
                if (managing)
                {
                    var line = new DockPanel { Margin = new(0, 4, 0, 4) };
                    var remove = ButtonFor("删除", () => Remove(label));
                    var edit = ButtonFor("编辑", () => Edit(tag, label));
                    foreach (var button in new[] { remove, edit })
                    {
                        AutomationProperties.SetName(button, button.Content + label.Name);
                        DockPanel.SetDock(button, Dock.Right);
                        line.Children.Add(button);
                    }
                    line.Children.Add(new TextBlock { Text = label.Name, VerticalAlignment = VerticalAlignment.Center,
                        TextWrapping = TextWrapping.Wrap, Foreground = label.Color is { } color ? UsageChart.CategoryInk(color) : Ink("InkBrush") });
                    Options.Children.Add(line);
                    continue;
                }
                var on = tag ? selected.Contains(label.Id) : picked == label.Id;
                var buttonName = (tag ? "#" : "") + label.Name;
                var chip = Chip(buttonName, () =>
                {
                    if (!tag) picked = label.Id;
                    else if (!selected.Add(label.Id)) selected.Remove(label.Id);
                    Render();
                }, on);
                var text = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 290, Foreground = chip.Foreground };
                if (label.Color is { } index)
                    text.Inlines.Add(new Run("●  ") { Foreground = UsageChart.CategoryInk(index) });
                text.Inlines.Add(buttonName + (on ? "  ✓" : ""));
                chip.Content = text;
                if (!tag) chips.Children.Add(chip);
                else
                {
                    var pair = Horizontal();
                    var delete = Tool("trash", "删除标签「" + label.Name + "」", () => Remove(label));
                    delete.Width = 26;
                    delete.Background = chip.Background;
                    chip.Margin = new(0);
                    pair.Children.Add(chip);
                    pair.Children.Add(delete);
                    chips.Children.Add(new Border { Background = chip.Background, CornerRadius = new(7),
                        Margin = new(4, 3, 3, 3), Child = pair });
                }
            }
            Options.Children.Add(chips);
        }

        void Edit(bool tag, TodoLabel? existing)
        {
            var name = tag ? "标签" : "分类";
            var field = Field(name + "名称", existing?.Name ?? "", 45);
            var taken = todo.Labels.Where(label => label.IsTag == tag && label.Id != existing?.Id).ToArray();
            var color = existing?.Color ?? Enumerable.Range(0, UsageChart.PaletteSize).MinBy(i => taken.Count(t => t.Color == i));
            Page((existing is null ? "新建" : "编辑") + name, "确定", SaveLabel, Render);
            Options.Children.Add(Labeled(name + "名称", field));
            if (!tag)
            {
                Options.Children.Add(new TextBlock { Text = "分类颜色", Margin = new(0, 18, 0, 12) });
                var palette = new UniformGrid { Rows = 1 };
                string[] colors = ["蓝色", "绿色", "红色", "橙色", "紫色", "青色", "粉色", "黄绿色"];
                for (var i = 0; i < UsageChart.PaletteSize; i++)
                {
                    var index = i;
                    var swatch = ButtonFor(colors[i], () => { color = index; UpdateColor(); });
                    swatch.Content = new Ellipse { Width = 21, Height = 21, Fill = UsageChart.ColorAt(i) };
                    swatch.ToolTip = colors[i];
                    palette.Children.Add(swatch);
                }
                Options.Children.Add(palette);
                UpdateColor();
                void UpdateColor()
                {
                    for (var i = 0; i < palette.Children.Count; i++)
                        ((Button)palette.Children[i]).Background = Ink(i == color ? "SelectedBrush" : "SurfaceBrush");
                }
            }
            field.TextChanged += (_, _) => Validate();
            field.KeyDown += (_, e) =>
            {
                if (e.Key != System.Windows.Input.Key.Enter) return;
                e.Handled = true;
                if (Primary.IsEnabled) SaveLabel();
            };
            Validate();
            FocusLater(field);
            field.SelectAll();

            void Validate()
            {
                var text = field.Text.Trim();
                var duplicate = (!tag && text == "未分类") || taken.Any(t => t.Name.Equals(text, StringComparison.OrdinalIgnoreCase));
                Error(duplicate ? $"这个{name}名称已存在。" : "");
                Primary.IsEnabled = !duplicate && text.Length > 0;
            }

            async void SaveLabel()
            {
                var updated = new TodoLabel(existing?.Id ?? Guid.NewGuid().ToString("N"), field.Text.Trim(), tag ? null : color);
                if (!await Write(() => todo.SaveLabelAsync(updated))) return;
                if (existing is null)
                {
                    if (tag) selected.Add(updated.Id);
                    else picked = updated.Id;
                }
                Render();
            }
        }

        void Remove(TodoLabel label)
        {
            Page(label.IsTag ? "删除标签" : "删除分类", "确认删除", async () =>
            {
                if (!await Write(() => todo.DeleteLabelAsync(label))) return;
                if (picked == label.Id) picked = null;
                if (category == label.Id) category = null;
                selected.Remove(label.Id);
                tags.Remove(label.Id);
                Render();
            }, Render, confirmDelete: true);
            Options.Children.Add(Message($"从所有待办中删除{(label.IsTag ? "标签" : "分类")}「{label.Name}」？待办内容会保留。"));
        }
    }
}
