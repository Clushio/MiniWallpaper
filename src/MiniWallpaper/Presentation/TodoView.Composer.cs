using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

public partial class TodoView
{
    private readonly DispatcherTimer noticeTimer = new() { Interval = TimeSpan.FromSeconds(6) };
    private Action? undo;

    internal void Notify(string message, Action? reverse = null)
    {
        ClearNotice();
        NoticeText.Text = message;
        undo = reverse;
        UndoButton.Visibility = reverse is null ? Visibility.Collapsed : Visibility.Visible;
        Notice.Visibility = Visibility.Visible;
        noticeTimer.Start();
    }

    internal void ClearNotice()
    {
        noticeTimer.Stop();
        Notice.Visibility = Visibility.Collapsed;
        undo = null;
    }

    private void UndoLast(object sender, RoutedEventArgs e)
    {
        var action = undo;
        ClearNotice();
        action?.Invoke();
    }

    private readonly HashSet<Guid> expanded = [];
    private DateOnly? quickDay;
    private bool explicitDate;
    private Guid? spotlight;
    private TodoItem? preview;
    private bool editing;
    private DateOnly? previousDay;
    private Guid? continueSteps;
    internal event Func<TodoDraft, Task<bool>>? QuickRequested;
    internal event Func<TodoItem, TodoStep[], Task<bool>>? StepsRequested;
    internal event Action<TodoDraft>? DetailsRequested;
    internal event Action<TodoItem, string>? ActionRequested;
    internal event Action<bool>? CompletedVisibilityRequested;
    internal Action<TodoSlot>? ChangeSlot { get; set; }

    private void ToggleCompleted(object sender, RoutedEventArgs e) =>
        CompletedVisibilityRequested?.Invoke(ShowCompleted.IsChecked == true);

    private void ToggleSearch(object sender, RoutedEventArgs e)
    {
        if (SearchPanel.IsVisible)
        {
            TaskSearch.Clear();
            SearchPanel.Visibility = Visibility.Collapsed;
            return;
        }
        SearchPanel.Visibility = Visibility.Visible;
        TaskSearch.Focus();
    }

    private void QuickChanged(object sender, TextChangedEventArgs e)
    {
        QuickHint.Visibility = QuickTitle.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        QuickAdd.IsEnabled = !string.IsNullOrWhiteSpace(QuickTitle.Text);
    }

    private void QuickKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) OpenQuick(sender, e);
        else if (QuickAdd.IsEnabled) SubmitQuick(sender, e);
    }

    private TodoDraft QuickDraft() => new(QuickTitle.Text.Trim(), "", explicitDate ? quickDay : filter == Filter.Today ? today : null,
        null, null, TodoPriority.Medium)
    {
        Steps = QuickSteps.Children.Cast<DockPanel>().Select(row => ((Func<TodoStep>)row.Tag)())
            .Where(step => step.Title.Length > 0).ToArray(),
    };

    private async void SubmitQuick(object sender, RoutedEventArgs e)
    {
        if (!QuickCard.IsEnabled || QuickRequested is null) return;
        var draft = QuickDraft();
        if (draft.ValidationError() is not null) return;
        QuickCard.IsEnabled = NewTask.IsEnabled = false;
        try
        {
            if (await QuickRequested(draft)) ClearQuick();
        }
        finally
        {
            QuickCard.IsEnabled = NewTask.IsEnabled = true;
            QuickTitle.Focus();
        }
    }

    internal void ClearQuick()
    {
        QuickTitle.Clear();
        QuickSteps.Children.Clear();
        SetQuickDate(null);
        explicitDate = false;
        QuickDateLabel.Text = "日期";
    }

    private void OpenQuick(object sender, RoutedEventArgs e) => DetailsRequested?.Invoke(QuickDraft());

    private void SetQuickDate(DateOnly? day)
    {
        explicitDate = true;
        quickDay = day;
        QuickDateLabel.Text = day is null ? "未安排 ▾" : day == today ? "今天" : day == today.AddDays(1) ? "明天" : $"{day:M/d}";
        ClearQuickDate.Visibility = day is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UnplanQuick(object sender, RoutedEventArgs e) => SetQuickDate(null);

    private void PickQuickDate(object sender, RoutedEventArgs e)
    {
        var picker = new Calendar
        {
            FirstDayOfWeek = calendarOptions.FirstDay, Style = (Style)FindResource("TodoPopupCalendar"),
            DisplayDateStart = TodoDraft.FirstSupportedDate.ToDateTime(default),
            DisplayDateEnd = TodoDraft.LastSupportedDate.ToDateTime(default),
            DisplayDate = (quickDay ?? today).ToDateTime(default),
        };
        var popup = new Popup { PlacementTarget = QuickDate, Placement = PlacementMode.Bottom, StaysOpen = false };
        var body = new StackPanel { Background = (Brush)FindResource("SurfaceBrush") };
        var presets = new UniformGrid { Columns = 3 };
        foreach (var (name, date) in new[] { ("今天", (DateOnly?)today), ("明天", today.AddDays(1)), ("未安排", null) })
            presets.Children.Add(Small(name, () => Choose(date)));
        body.Children.Add(presets);
        body.Children.Add(picker);
        picker.SelectedDatesChanged += (_, _) => { if (picker.SelectedDate is { } d) Choose(DateOnly.FromDateTime(d)); };
        popup.Child = body;
        popup.IsOpen = true;
        void Choose(DateOnly? date)
        {
            popup.IsOpen = false;
            SetQuickDate(date);
            QuickTitle.Focus();
        }
    }

    private Button Small(string label, Action click)
    {
        var button = new Button { Style = (Style)FindResource("TodoSmall"), Content = label };
        button.Click += (_, _) => click();
        return button;
    }

    private TextBox StepField(string value)
    {
        var text = new TextBox { Text = value, Style = (Style)FindResource("ListField"), MaxLength = 240,
            MinHeight = 29, Tag = "添加子任务…" };
        AutomationProperties.SetName(text, "子任务标题");
        return text;
    }

    private void QuickStepsChanged(object sender, SizeChangedEventArgs e)
    {
        var active = QuickSteps.Children.Count > 0;
        QuickChild.Background = active ? (Brush)FindResource("SelectedBrush") : Brushes.Transparent;
        QuickChild.Foreground = (Brush)FindResource(active ? "AccentBrush" : "SecondaryInkBrush");
    }

    private void AddQuickStep(object sender, RoutedEventArgs e)
    {
        var row = new DockPanel { Margin = new(0, 3, 0, 0) };
        var text = StepField("");
        var done = new CheckBox { Style = (Style)FindResource("DarkCheck"), VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(done, "完成子任务");
        row.Tag = new Func<TodoStep>(() => new(text.Text.Trim(), done.IsChecked == true));
        var plus = new TextBlock { Text = "＋", FontSize = 16, Foreground = (Brush)FindResource("SecondaryInkBrush"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new(11, 0, 3, 0) };
        row.Children.Add(plus);
        row.Children.Add(done);
        var remove = Small("×", () => QuickSteps.Children.Remove(row));
        var next = Small("→", () => { QuickSteps.Children.Remove(row); QuickTitle.Focus(); });
        next.FontSize = 16;
        next.ToolTip = "返回待办标题";
        DockPanel.SetDock(next, Dock.Right);
        row.Children.Add(next);
        void Update()
        {
            var empty = string.IsNullOrWhiteSpace(text.Text);
            plus.Visibility = next.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            done.Visibility = remove.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        }
        text.TextChanged += (_, _) => Update();
        Update();
        AutomationProperties.SetName(remove, "删除子任务");
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        row.Children.Add(text);
        text.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Enter) return;
            args.Handled = true;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) OpenQuick(sender, args);
            else if (!string.IsNullOrWhiteSpace(text.Text)) AddQuickStep(sender, args);
            else { QuickSteps.Children.Remove(row); QuickTitle.Focus(); }
        };
        QuickSteps.Children.Add(row);
        text.Focus();
        text.BringIntoView();
    }

    private void AddInline(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TaskRow row } button) return;
        if (!row.Expanded) { ToggleSteps(sender, e); return; }
        var parent = (StackPanel)((DockPanel)button.Parent).Parent;
        var lines = (StackPanel)parent.Children[1];
        if (lines.Children.Count > 0 && lines.Children[lines.Children.Count - 1] is DockPanel add
            && add.Children[add.Children.Count - 1] is TextBox input)
        {
            input.Focus();
            input.BringIntoView();
        }
    }

    private void ToggleSteps(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TaskRow row }) return;
        if (!expanded.Remove(row.Item.Id))
        {
            expanded.Add(row.Item.Id);
            continueSteps = row.Item.Id;
        }
        RenderTasks();
    }

    private void LoadInlineSteps(object sender, RoutedEventArgs e)
    {
        if (sender is not StackPanel panel) return;
        panel.Children.Clear();
        if (panel.DataContext is not TaskRow { Expanded: true } row) return;
        var item = row.Item;
        var steps = item.Draft.Steps;
        for (var index = 0; index < steps.Length; index++)
        {
            var i = index;
            var step = steps[i];
            var line = new DockPanel { Margin = new(0, 1, 0, 1) };
            var done = new CheckBox { Style = (Style)FindResource("DarkCheck"), IsChecked = step.Done,
                VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(done, "完成 " + step.Title);
            done.Click += async (_, _) =>
            {
                var changed = steps.ToArray();
                changed[i] = step with { Done = !step.Done };
                if (!await Write(changed)) done.IsChecked = step.Done;
            };
            line.Children.Add(done);
            var remove = Small("×", async () => await Write(steps.Where((_, n) => n != i).ToArray()));
            AutomationProperties.SetName(remove, "删除 " + step.Title);
            DockPanel.SetDock(remove, Dock.Right);
            line.Children.Add(remove);
            var text = StepField(step.Title);
            text.BorderThickness = new(0);
            if (step.Done) text.TextDecorations = TextDecorations.Strikethrough;
            text.KeyDown += (_, key) =>
            {
                if (key.Key == Key.Escape) text.Text = step.Title;
                if (key.Key is Key.Escape or Key.Enter) { key.Handled = true; QuickTitle.Focus(); }
            };
            text.LostKeyboardFocus += async (_, _) =>
            {
                var title = text.Text.Trim();
                if (title.Length == 0) text.Text = step.Title;
                else if (title != step.Title && panel.IsLoaded)
                {
                    var changed = steps.ToArray();
                    changed[i] = step with { Title = title };
                    if (!await Write(changed)) text.Text = step.Title;
                }
            };
            line.Children.Add(text);
            panel.Children.Add(line);
        }
        var add = new DockPanel { Margin = new(0, 4, 0, 3) };
        var field = StepField("");
        add.Children.Add(new TextBlock { Text = "＋", Foreground = (Brush)FindResource("SecondaryInkBrush"),
            VerticalAlignment = VerticalAlignment.Center, FontSize = 16 });
        var button = Small("→", Append);
        button.ToolTip = "添加子任务";
        button.FontSize = 16;
        AutomationProperties.SetName(button, "＋ 添加");
        DockPanel.SetDock(button, Dock.Right);
        add.Children.Add(button);
        add.Children.Add(field);
        panel.Children.Add(add);
        field.KeyDown += (_, key) =>
        {
            if (key.Key == Key.Enter) { key.Handled = true; Append(); }
        };
        if (continueSteps == item.Id)
        {
            continueSteps = null;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (field.IsVisible) field.Focus(); });
        }
        async void Append()
        {
            if (field.Text.Trim() is not { Length: > 0 } title) { field.Focus(); return; }
            continueSteps = item.Id;
            if (!await Write([.. steps, new(title, false)])) continueSteps = null;
        }
        async Task<bool> Write(TodoStep[] changed)
        {
            if (StepsRequested is null || !panel.IsEnabled || editing) return false;
            panel.IsEnabled = false;
            try { return await StepsRequested(item, changed); }
            finally { panel.IsEnabled = true; }
        }
    }

    private void RowMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: TaskRow row } button) return;
        var menu = new ContextMenu { Style = (Style)FindResource("TaskMenu"), PlacementTarget = button,
            Placement = PlacementMode.Bottom, HorizontalOffset = button.ActualWidth - 164, VerticalOffset = 3 };
        button.ContextMenu = menu;
        menu.Closed += (_, _) => button.ContextMenu = null;
        var task = row.Item;
        void Add(string label)
        {
            var action = new MenuItem { Header = label, Style = (Style)FindResource("TaskCommand") };
            action.Click += (_, _) => ActionRequested?.Invoke(task, label);
            menu.Items.Add(action);
        }
        Add("详情");
        if (!task.Completed) Add("推迟到明天");
        if (task is { Completed: false, Series.Advanced: false }) Add("跳过本次");
        if (task.Completed && !task.InArchive(DateTimeOffset.Now)) Add("归档");
        if (task.ArchivedAt.HasValue && task.CompletedAt > DateTimeOffset.Now.AddDays(-30)) Add("移出归档");
        Add("复制");
        Add("删除");
        menu.IsOpen = true;
    }
}
