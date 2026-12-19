using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal partial class TodoEditor
{
    private sealed record StepRow(TextBox Text, CheckBox Check, Button Up, Button Down);

    private TodoStep[] ReadSteps() => Steps.Children.Cast<DockPanel>().Select(line => (StepRow)line.Tag)
        .Select(row => new TodoStep(row.Text.Text.Trim(), row.Check.IsChecked == true))
        .Where(step => step.Title.Length > 0).ToArray();

    private void UpdateSteps(TodoStep[] steps)
    {
        var count = steps.Count(step => step.Done);
        Progress.Visibility = Show(steps.Length > 0);
        ProgressText.Text = $"{count}/{steps.Length}";
        ProgressFill.Width = steps.Length > 0 ? count * 42d / steps.Length : 0;
        for (var index = 0; index < Steps.Children.Count; index++)
        {
            var row = (StepRow)((DockPanel)Steps.Children[index]).Tag;
            row.Up.IsEnabled = index != 0;
            row.Down.IsEnabled = index != Steps.Children.Count - 1;
            row.Text.TextDecorations = row.Check.IsChecked == true ? TextDecorations.Strikethrough : null;
            row.Text.Foreground = Ink(row.Check.IsChecked == true ? "SecondaryInkBrush" : "InkBrush");
        }
    }

    private void AppendStep(object sender, RoutedEventArgs e) => InsertStep(new("", false), true);

    private void InsertStep(TodoStep step, bool focus)
    {
        var line = new DockPanel { Margin = new(0, 3, 0, 3) };
        var check = new CheckBox { IsChecked = step.Done, VerticalAlignment = VerticalAlignment.Center };
        check.SetResourceReference(StyleProperty, "DarkCheck");
        AutomationProperties.SetName(check, "完成子任务");
        check.Click += (_, _) => Refresh();
        line.Children.Add(check);
        var text = new TextBox { Style = (Style)FindResource("Writing"), FontSize = 13.5, MinHeight = 29,
            Text = step.Title, Tag = "子任务名称", MaxLength = 240, Margin = new(3, 0, 4, 0) };
        AutomationProperties.SetName(text, "子任务标题");
        var up = Tool("up", "上移子任务", () => Move(-1));
        var down = Tool("down", "下移子任务", () => Move(1));
        var remove = Tool("close", "删除子任务", () => { Steps.Children.Remove(line); Refresh(); });
        line.Tag = new StepRow(text, check, up, down);
        foreach (var action in new[] { remove, down, up })
        {
            action.Width = 23;
            action.MinHeight = 26;
            DockPanel.SetDock(action, Dock.Right);
            line.Children.Add(action);
        }
        line.Children.Add(text);
        Steps.Children.Add(line);
        text.TextChanged += (_, _) => Refresh();
        text.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (!string.IsNullOrWhiteSpace(text.Text)) InsertStep(new("", false), true);
            else { Steps.Children.Remove(line); Refresh(); AddStep.Focus(); }
        };
        if (focus) { Refresh(); FocusLater(text); }

        void Move(int delta)
        {
            var index = Steps.Children.IndexOf(line) + delta;
            if (index < 0 || index >= Steps.Children.Count) return;
            Steps.Children.Remove(line);
            Steps.Children.Insert(index, line);
            FocusLater(text);
            Refresh();
        }
    }
}
