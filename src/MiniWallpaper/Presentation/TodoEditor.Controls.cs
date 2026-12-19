using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal partial class TodoEditor
{
    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private Brush Ink(string key) => (Brush)FindResource(key);

    // Use the same 24-unit line drawings at all Windows display scales.
    private FrameworkElement Icon(string name, string color = "SecondaryInkBrush", int size = 17)
    {
        var path = name switch
        {
            "date" => "M6 5h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V7a2 2 0 0 1 2-2ZM8 3v4m8-4v4M4 10h16M8 14h2",
            "clock" => "M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0M12 7v5l3 2",
            "bell" => "M6 9a6 6 0 0 1 12 0c0 5 3 5 3 8H3c0-3 3-3 3-8M10 20a2.4 2.4 0 0 0 4 0",
            "repeat" => "M16 2l4 4-4 4M4 11V9a3 3 0 0 1 3-3h13M8 22l-4-4 4-4m12-1v2a3 3 0 0 1-3 3H4",
            "flag" => "M5 21V4c4-4 9 4 15 0v10c-6 4-11-4-15 0",
            "label" => "M4 3h8l9 9a2 2 0 0 1 0 2l-7 7a2 2 0 0 1-2 0l-9-9V4a1 1 0 0 1 1-1ZM8 7a1 1 0 1 1 0 2 1 1 0 1 1 0-2",
            "right" => "M9 6l6 6-6 6",
            "down" => "M6 9l6 6 6-6",
            "up" => "M6 15l6-6 6 6",
            "back" => "M20 12H4m6-6-6 6 6 6",
            "arrow" => "M4 12h16m-6-6 6 6-6 6",
            "close" => "M6 6l12 12M6 18 18 6",
            "more" => "M5 12h.6M12 12h.6M19 12h.6",
            "trash" => "M3 6h18M9 6V3h6v3M6 6l1 15h10l1-15M10 10v7M14 10v7",
            "plus" => "M5 12h14M12 5v14",
            "check" => "M5 12l4 4L19 6",
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        };
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new Path { Data = Geometry.Parse(path), Stroke = Ink(color),
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round, StrokeThickness = name == "more" ? 3 : 1.75 });
        return new Viewbox { Width = size, Height = size, Child = canvas, VerticalAlignment = VerticalAlignment.Center };
    }

    private static StackPanel Horizontal() => new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

    private StackPanel Caption(string icon, string name, string color = "InkBrush", double gap = 10)
    {
        var caption = Horizontal();
        caption.Children.Add(Icon(icon, color == "InkBrush" ? "SecondaryInkBrush" : color));
        caption.Children.Add(new TextBlock { Text = name, Margin = new(gap, 0, 0, 0), FontSize = 14,
            Foreground = Ink(color), VerticalAlignment = VerticalAlignment.Center });
        return caption;
    }

    private Button ButtonFor(string name, Action? action)
    {
        var button = new Button { Style = (Style)FindResource("Quiet"), Content = name };
        AutomationProperties.SetName(button, name);
        if (action is not null) button.Click += (_, _) => action();
        return button;
    }

    private Button Tool(string icon, string name, Action? action)
    {
        var button = ButtonFor(name, action);
        button.Content = Icon(icon, size: 16);
        button.ToolTip = name;
        button.Padding = new(0);
        button.Width = 30;
        return button;
    }

    private Button Chip(string name, Action? action, bool selected = false)
    {
        var button = ButtonFor(name, action);
        button.Margin = new(3, 2, 0, 2);
        button.Padding = new(10, 4, 10, 4);
        SelectChip(button, selected);
        return button;
    }

    private void SelectChip(Button button, bool selected)
    {
        button.Background = Ink(selected ? "SelectedBrush" : "RaisedBrush");
        button.Foreground = Ink(selected ? "AccentBrush" : "InkBrush");
        button.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private DockPanel Property(string icon, string name, FrameworkElement control)
    {
        var row = new DockPanel { MinHeight = 46 };
        var caption = Caption(icon, name);
        caption.Margin = new(0, 0, 8, 0);
        row.Children.Add(caption);
        control.HorizontalAlignment = HorizontalAlignment.Right;
        control.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(control);
        return row;
    }

    private Button Summary(string icon, string name, string help, TextBlock value, Action action, bool enabled = true)
    {
        var arrow = Icon("right", size: 15);
        arrow.Margin = new(5, 0, 0, 0);
        DockPanel.SetDock(arrow, Dock.Right);
        var right = new DockPanel();
        if (enabled) right.Children.Add(arrow);
        value.FontSize = 13;
        value.TextWrapping = TextWrapping.Wrap;
        value.TextAlignment = TextAlignment.Right;
        value.VerticalAlignment = VerticalAlignment.Center;
        right.Children.Add(value);
        var button = ButtonFor(help, action);
        button.Content = Property(icon, name, right);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(5, 0, 5, 0);
        button.Margin = new(-5, 0, -5, 0);
        button.IsEnabled = enabled;
        return button;
    }

    private Button Choice(string name, Action action, bool selected = false, string? detail = null, bool danger = false)
    {
        var button = ButtonFor(name, action);
        button.MinHeight = 45;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Padding = new(12, 5, 12, 5);
        button.FontSize = 14;
        button.Foreground = Ink(danger ? "DangerInkBrush" : selected ? "AccentBrush" : "InkBrush");
        if (selected) button.Background = Ink("SelectedBrush");
        var row = new DockPanel();
        if (selected)
        {
            var check = Icon("check", "AccentBrush");
            check.Margin = new(7, 0, 0, 0);
            DockPanel.SetDock(check, Dock.Right);
            row.Children.Add(check);
        }
        if (!string.IsNullOrEmpty(detail))
        {
            var hint = new TextBlock { Text = detail, Foreground = Ink("SecondaryInkBrush"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(hint, Dock.Right);
            row.Children.Add(hint);
        }
        row.Children.Add(new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
            Foreground = button.Foreground });
        button.Content = row;
        return button;
    }

    private Border Message(string text) => new()
    {
        Margin = new(0, 12, 0, 12), Padding = new(13), Background = Ink("RaisedBrush"), CornerRadius = new(9),
        Child = new TextBlock { Text = text, Foreground = Ink("SecondaryInkBrush"), LineHeight = 21,
            TextWrapping = TextWrapping.Wrap, FontSize = 13 },
    };

    private Border Segments(string[] names, int selected, Action<int> changed, bool priorities = false)
    {
        var values = new UniformGrid { Rows = 1 };
        for (var index = 0; index < names.Length; index++)
        {
            var i = index;
            var tab = new RadioButton { Style = (Style)FindResource("Segment"), IsChecked = i == selected,
                Tag = priorities ? ((TodoPriority)i).ToString() : "", Content = names[i], MinHeight = priorities ? 27 : 32 };
            AutomationProperties.SetName(tab, names[i] + (priorities ? "优先级" : ""));
            tab.Checked += (_, _) => changed(i);
            values.Children.Add(tab);
        }
        return new Border { Child = values, Padding = new(3), Background = Ink("RaisedBrush"), CornerRadius = new(9) };
    }
}
