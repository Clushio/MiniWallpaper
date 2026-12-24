using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private sealed record LinkChoice(string Key, string Label);

    private void OpenAppLinks(object sender, RoutedEventArgs e)
    {
        var request = ++drawerRequest;
        UsageDrawer.Open("应用归并", LinkPanel(request, (UsageCatalog.SelectedItem as UsageRow)?.App.Key));
    }

    private StackPanel LinkPanel(int request, string? selected = null, string? message = null)
    {
        var panel = new StackPanel();
        panel.Children.Add(DrawerNote("子应用的用时计入主应用，历史统计和导出同步更新。保留原始记录，随时可以解除归并。"));
        if (message != null)
        {
            var status = DrawerNote(message);
            status.Foreground = (Brush)FindResource("AccentBrush");
            AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
            panel.Children.Add(status);
        }

        var suggestions = usage.Suggestions.ToArray();
        if (suggestions.Length > 0)
        {
            AddSection(panel, "归并建议");
            foreach (var (child, main) in suggestions)
            {
                panel.Children.Add(DrawerNote($"{Label(child)}  →  {Label(main)}"));
                var actions = new StackPanel { Orientation = Orientation.Horizontal };
                actions.Children.Add(ActionButton("确认归并", () => Merge(child.Key, main.Key)));
                actions.Children.Add(ActionButton("忽略", () => Separate(child.Key, true)));
                panel.Children.Add(actions);
            }
        }

        AddSection(panel, "手动归并");
        var choices = usage.Apps.Where(a => !a.Excluded).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new LinkChoice(a.Key, Label(a))).ToArray();
        if (choices.Length < 2)
            panel.Children.Add(DrawerNote("有两个或更多参与统计的应用后，可以在这里归并。"));
        else
        {
            var child = Picker("子应用", "LinkSource");
            var main = Picker("主应用", "LinkTarget");
            var save = ActionButton("归入主应用", () =>
            {
                if (child.SelectedItem is LinkChoice from && main.SelectedItem is LinkChoice to)
                    Merge(from.Key, to.Key);
            });
            save.Style = (Style)FindResource("AccentButton");
            save.Margin = new(0, 12, 0, 0);
            save.IsEnabled = main.IsEnabled = false;
            child.SelectionChanged += (_, _) =>
            {
                main.ItemsSource = choices.Where(a => a.Key != child.SelectedValue as string).ToArray();
                main.SelectedIndex = -1;
                main.IsEnabled = child.SelectedIndex >= 0;
                save.IsEnabled = false;
            };
            main.SelectionChanged += (_, _) => save.IsEnabled = main.SelectedIndex >= 0;
            child.ItemsSource = choices;
            if (selected != null) child.SelectedValue = selected;
            panel.Children.Add(save);
            panel.Children.Add(DrawerNote("归并后沿用主应用的分类和空闲时限。已有的子应用会一起移入。"));
        }

        var groups = usage.Families.OrderBy(f => f.Main.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        AddSection(panel, $"已归并 · {groups.Length}");
        if (groups.Length == 0)
            panel.Children.Add(DrawerNote("暂无归并记录。识别到辅助程序后会在这里显示。"));
        foreach (var (app, members) in groups)
        {
            var details = new StackPanel { Visibility = Visibility.Collapsed };
            var title = new Button { Style = (Style)FindResource("FlatButton") };
            title.Margin = new(0, 4, 0, 0);
            title.HorizontalAlignment = HorizontalAlignment.Stretch;
            title.HorizontalContentAlignment = HorizontalAlignment.Left;
            void Toggle(bool open)
            {
                details.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                title.Content = new TextBlock
                {
                    Text = $"{(open ? "⌄" : "›")}   {app.Name}   ·   {members.Length}",
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                AutomationProperties.SetName(title, $"{(open ? "收起" : "展开")}{app.Name}，{members.Length} 个应用");
            }
            title.Click += (_, _) => Toggle(!details.IsVisible);
            Toggle(app.Key == selected);
            panel.Children.Add(title);
            panel.Children.Add(details);
            if (app.Excluded) details.Children.Add(DrawerNote("已排除统计，请恢复统计后再管理归并。"));
            foreach (var member in members)
            {
                var row = new DockPanel { Margin = new(8, 5, 0, 5) };
                var undo = ActionButton("解除", () => Separate(member.Key, false));
                undo.Tag = member.Key;
                undo.IsEnabled = !app.Excluded;
                AutomationProperties.SetName(undo, $"解除 {member.Name} 的归并");
                DockPanel.SetDock(undo, Dock.Right);
                row.Children.Add(undo);
                var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var label = Label(member);
                info.Children.Add(new TextBlock { Text = label, ToolTip = label, TextTrimming = TextTrimming.CharacterEllipsis });
                info.Children.Add(DrawerNote(usage.LinkLabel(member.Key)));
                row.Children.Add(info);
                details.Children.Add(row);
            }
        }
        return panel;

        static string Label(UsageApp app)
        {
            var id = app.Key.StartsWith("exe:", StringComparison.Ordinal) ? app.Key[4..] + ".exe" : app.Key;
            return $"{app.Name}  ·  {id}";
        }

        ComboBox Picker(string caption, string name)
        {
            panel.Children.Add(DrawerNote(caption));
            var picker = new ComboBox
            {
                Name = name, Style = (Style)FindResource("UsageCombo"),
                DisplayMemberPath = nameof(LinkChoice.Label), SelectedValuePath = nameof(LinkChoice.Key),
                IsTextSearchEnabled = true, IsSynchronizedWithCurrentItem = false
            };
            AutomationProperties.SetName(picker, caption);
            panel.Children.Add(picker);
            return picker;
        }

        Button ActionButton(string text, Action action)
        {
            var button = DrawerButton(text, action);
            button.Margin = new(0, 2, 6, 2);
            return button;
        }

        void Merge(string key, string target) => Apply(new(key, target, LinkKind.Manual), "已归并，可在下方展开主应用查看。");
        void Separate(string key, bool ignore) => Apply(new(key, key, LinkKind.Separate),
            ignore ? "已忽略建议，保留独立统计。" : "已解除归并，恢复独立统计。");

        async void Apply(AppLink link, string result)
        {
            if (usage.Busy || request != drawerRequest) return;
            panel.IsEnabled = false;
            await usage.SetLinkAsync(link);
            if (closed || request != drawerRequest || !UsageDrawer.IsOpen) return;
            var message = usage.HasLink(link) ? result : "归并状态已变化，请重新选择。";
            UsageDrawer.SetContent("应用归并", LinkPanel(request, null, usage.Error ?? message), false);
        }
    }
}
