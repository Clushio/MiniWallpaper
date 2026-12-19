using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal sealed class TodoScheduleEditor : StackPanel
{
    private readonly DatePicker date;
    private readonly TextBox start;
    private readonly TextBox end;
    private string? suggestedEnd;
    private readonly Grid columns;
    private readonly Button timeButton;

    internal TodoScheduleEditor(TodoDraft draft, TodoOptions options)
    {
        date = new()
        {
            Language = XmlLanguage.GetLanguage("zh-CN"), FirstDayOfWeek = options.FirstDay,
            DisplayDateStart = TodoDraft.FirstSupportedDate.ToDateTime(TimeOnly.MinValue),
            DisplayDateEnd = TodoDraft.LastSupportedDate.ToDateTime(TimeOnly.MinValue),
            SelectedDate = draft.Date?.ToDateTime(TimeOnly.MinValue),
            DisplayDate = (draft.Date ?? DateOnly.FromDateTime(DateTime.Today)).ToDateTime(TimeOnly.MinValue),
            Style = (Style)FindResource("TodoDateField"),
        };
        AutomationProperties.SetName(date, "安排日期");
        var dateLine = new DockPanel { Margin = new(0, 6, 0, 6) };
        var clear = Shortcut("×", () => { date.SelectedDate = null; ClearTime(); });
        AutomationProperties.SetName(clear, "设为未安排");
        DockPanel.SetDock(clear, Dock.Right);
        dateLine.Children.Add(clear);
        dateLine.Children.Add(Label("日期"));
        dateLine.Children.Add(Shortcut("今天", () => date.SelectedDate = DateTime.Today));
        dateLine.Children.Add(Shortcut("明天", () => date.SelectedDate = DateTime.Today.AddDays(1)));
        dateLine.Children.Add(date);
        Children.Add(dateLine);
        columns = new Grid { Visibility = Visibility.Collapsed };
        var timeLine = new DockPanel();
        var reset = Shortcut("×", ClearTime);
        AutomationProperties.SetName(reset, "清除时间");
        DockPanel.SetDock(reset, Dock.Right);
        timeLine.Children.Add(reset);
        timeLine.Children.Add(Label("时间"));
        timeButton = Shortcut("添加时段", () =>
        {
            columns.Visibility = columns.IsVisible ? Visibility.Collapsed : Visibility.Visible;
            if (columns.IsVisible) columns.BringIntoView();
        });
        timeButton.HorizontalAlignment = HorizontalAlignment.Right;
        timeLine.Children.Add(timeButton);
        Children.Add(timeLine);
        columns.ColumnDefinitions.Add(new());
        columns.ColumnDefinitions.Add(new() { Width = new GridLength(8) });
        columns.ColumnDefinitions.Add(new());
        var startField = ClockField("开始时间", draft.Start, out start);
        var endField = ClockField("结束时间", draft.End, out end);
        Grid.SetColumn(endField, 2);
        columns.Children.Add(startField);
        columns.Children.Add(endField);
        Children.Add(columns);
        Changed += UpdateTimeLabel;
        UpdateTimeLabel();
        date.SelectedDateChanged += (_, _) => Changed?.Invoke();
        start.TextChanged += (_, _) =>
        {
            if (TryTime(start.Text, out var time) && time is { } selected)
            {
                if (date.SelectedDate is null)
                    date.SelectedDate = DateTime.Today;
                if (string.IsNullOrWhiteSpace(end.Text) || end.Text == suggestedEnd)
                {
                    var minute = Math.Min(1439, selected.Hour * 60 + selected.Minute + options.DefaultDuration);
                    suggestedEnd = $"{minute / 60:00}:{minute % 60:00}";
                    end.Text = suggestedEnd;
                }
            }
            Changed?.Invoke();
        };
        end.TextChanged += (_, _) => Changed?.Invoke();
    }

    private Button Shortcut(string text, Action action)
    {
        var button = new Button { Style = (Style)FindResource("FlatButton"), Content = text, Padding = new(8, 3, 8, 3),
            Margin = new(4, 0, 4, 0), MinHeight = 30 };
        button.Click += (_, _) => action();
        return button;
    }

    private void UpdateTimeLabel() => timeButton.Content = string.IsNullOrEmpty(start.Text) && string.IsNullOrEmpty(end.Text)
        ? "添加时段  ›" : $"{start.Text} – {end.Text}  ▾";

    private void ClearTime()
    {
        start.Clear();
        end.Clear();
        columns.Visibility = Visibility.Collapsed;
    }

    internal void Apply(TodoSlot slot)
    {
        date.SelectedDate = slot.Date.ToDateTime(default);
        if (slot.Start is null) return;
        start.Text = $"{slot.Start:HH:mm}";
        end.Text = $"{slot.End:HH:mm}";
    }

    internal event Action? Changed;
    internal DateOnly? Date => date.SelectedDate is { } day ? DateOnly.FromDateTime(day) : null;

    internal bool ReadTimes(out TimeOnly? beginning, out TimeOnly? ending) =>
        TryTime(start.Text, out beginning) & TryTime(end.Text, out ending);

    internal static bool TryTime(string text, out TimeOnly? time)
    {
        time = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!TimeOnly.TryParseExact(text.Trim(), ["HH:mm", "H:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
            return false;
        time = value;
        return true;
    }

    private StackPanel ClockField(string label, TimeOnly? time, out TextBox input)
    {
        var panel = new StackPanel();
        panel.Children.Add(Label(label));
        var line = new DockPanel();
        var box = new TextBox
        {
            Style = (Style)FindResource("FlatField"), Text = time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "", MaxLength = 5,
        };
        input = box;
        AutomationProperties.SetName(box, label);
        AutomationProperties.SetHelpText(box, "选择时间，或输入 24 小时制 HH:mm。");
        var button = new Button { Content = "▾", Style = (Style)FindResource("IconButton") };
        AutomationProperties.SetName(button, $"选择{label}");
        DockPanel.SetDock(button, Dock.Right);
        line.Children.Add(button);
        line.Children.Add(box);
        panel.Children.Add(line);

        var list = new ListBox
        {
            ItemsSource = Enumerable.Range(0, 96).Select(index => $"{index / 4:00}:{index % 4 * 15:00}"),
            MaxHeight = 220, MinWidth = 120, Background = (Brush)FindResource("SurfaceBrush"),
            Foreground = (Brush)FindResource("InkBrush"), BorderBrush = (Brush)FindResource("DividerBrush"),
        };
        AutomationProperties.SetName(list, $"{label}可选项");
        var popup = new Popup { Placement = PlacementMode.Bottom, PlacementTarget = line, StaysOpen = false, Child = list };
        void Open()
        {
            _ = TryTime(box.Text, out var current);
            var value = current ?? TimeOnly.FromDateTime(DateTime.Now);
            var nearby = $"{value.Hour:00}:{value.Minute / 15 * 15:00}";
            popup.IsOpen = true;
            list.SelectedItem = nearby;
            list.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
            {
                if (popup.IsOpen)
                {
                    list.ScrollIntoView(nearby);
                    (list.ItemContainerGenerator.ContainerFromItem(nearby) as ListBoxItem)?.Focus();
                }
            });
        }
        button.Click += (_, _) => { if (popup.IsOpen) popup.IsOpen = false; else Open(); };
        box.PreviewKeyDown += (_, e) =>
        {
            if ((e.Key == Key.Down || e.SystemKey == Key.Down) && Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))
            {
                Open();
                e.Handled = true;
            }
        };
        void Choose(string selected)
        {
            box.Text = selected;
            popup.IsOpen = false;
            box.Focus();
        }
        list.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject origin && ItemsControl.ContainerFromElement(list, origin) is ListBoxItem { Content: string choice })
            {
                Choose(choice);
                e.Handled = true;
            }
        };
        list.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && list.SelectedItem is string choice)
            {
                Choose(choice);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                popup.IsOpen = false;
                box.Focus();
                e.Handled = true;
            }
        };
        panel.Unloaded += (_, _) => popup.IsOpen = false;
        return panel;
    }

    private TextBlock Label(string text) => new()
    {
        Text = text, Style = (Style)FindResource("SettingsHint"), Margin = new(0, 7, 0, 4),
    };
}
