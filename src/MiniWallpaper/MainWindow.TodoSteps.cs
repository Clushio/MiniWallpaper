using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using MiniWallpaper.Todo;

namespace MiniWallpaper;

public partial class MainWindow
{
    private Func<TodoStep[]> AddTodoSteps(Panel body, TodoDraft draft, Action changed)
    {
        var header = new DockPanel { Margin = new(0, 9, 0, 4) };
        var rows = new StackPanel();
        var summary = DrawerNote("");
        var append = DrawerButton("＋ 添加子任务", () => Add(new("", false), true));
        append.Margin = new();
        append.ToolTip = "保存时忽略空白项。全部勾选后，主任务也会完成。";
        DockPanel.SetDock(append, Dock.Right);
        header.Children.Add(append);
        header.Children.Add(summary);
        body.Children.Add(header);
        body.Children.Add(rows);
        foreach (var step in draft.Steps)
            Add(step, false);
        Update();
        return Read;

        TodoStep[] Read() => rows.Children.Cast<DockPanel>()
            .Select(row => ((Func<TodoStep>)row.Tag)()).Where(step => step.Title.Length > 0).ToArray();

        void Update()
        {
            var steps = Read();
            summary.Text = steps.Length == 0 ? "" : $"子任务   {steps.Count(step => step.Done)}/{steps.Length}";
            changed();
        }

        void Add(TodoStep step, bool focus)
        {
            var row = new DockPanel { Margin = new(0, 4, 0, 0) };
            var done = new CheckBox { IsChecked = step.Done, Style = (Style)FindResource("DarkCheck"),
                VerticalAlignment = VerticalAlignment.Center };
            var text = TodoTextField("子任务标题", step.Title, 240);
            row.Tag = new Func<TodoStep>(() => new(text.Text.Trim(), done.IsChecked == true));
            AutomationProperties.SetName(done, "完成子任务");
            done.Click += (_, _) => Update();
            text.TextChanged += (_, _) => Update();
            text.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) return;
                e.Handled = true;
                if (!string.IsNullOrWhiteSpace(text.Text))
                    Add(new("", false), true);
            };
            row.Children.Add(done);
            ControlButton("×", "删除子任务", () => { rows.Children.Remove(row); Update(); });
            ControlButton("↓", "下移子任务", () => Move(1));
            ControlButton("↑", "上移子任务", () => Move(-1));
            row.Children.Add(text);
            rows.Children.Add(row);
            if (focus)
            {
                text.Focus();
                text.BringIntoView();
            }

            void ControlButton(string glyph, string name, Action click)
            {
                var button = new Button { Content = glyph, ToolTip = name, Style = (Style)FindResource("IconButton"), Width = 26 };
                AutomationProperties.SetName(button, name);
                DockPanel.SetDock(button, Dock.Right);
                button.Click += (_, _) => click();
                row.Children.Add(button);
            }

            void Move(int offset)
            {
                var next = rows.Children.IndexOf(row) + offset;
                if (next < 0 || next >= rows.Children.Count) return;
                rows.Children.Remove(row);
                rows.Children.Insert(next, row);
                row.BringIntoView();
                Update();
            }
        }
    }
}
