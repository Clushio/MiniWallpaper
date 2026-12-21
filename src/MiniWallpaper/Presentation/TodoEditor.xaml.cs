using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

internal partial class TodoEditor : UserControl
{
    private readonly TodoService todo;
    private readonly TodoOptions settings;
    private readonly TodoItem? item;
    private readonly TodoDraft original;
    private readonly Guid id;
    private TodoPriority priority;
    private DateOnly? date;
    private int? reminder;
    private TodoRepeat? rule;
    private bool replaceSeries;
    private string? category;
    private HashSet<string> tags;
    private Action? accept;
    private Action? extra;
    private Action? back;
    private Action? discard;
    private bool destructive;
    private bool ready;
    private Control? returnFocus;
    private bool InWriter => back is null;
    private bool Busy => !IsEnabled;

    internal event Action<TodoDraft, TodoRepeat?>? Changed;
    internal event Action? Cancelled;
    internal event Action? Saved;

    internal TodoEditor(TodoService todo, TodoOptions settings, Guid id, TodoItem? item, TodoDraft draft)
    {
        this.todo = todo;
        this.settings = settings;
        this.item = item;
        this.id = id;
        original = draft;
        date = draft.Date;
        reminder = draft.ReminderOffset;
        rule = item?.Series?.Rule;
        priority = draft.Priority;
        category = draft.CategoryId;
        tags = [.. draft.TagIds];

        InitializeComponent();
        CloseAction.Content = Icon("close");
        More.Content = Icon("more");
        BackAction.Content = Icon("back");
        AddStep.Content = Caption("plus", "添加子任务", "AccentBrush", 6);
        Headline.Text = draft.Title;
        Note.Text = draft.Description;
        Headline.TextChanged += (_, _) => Refresh();
        foreach (var step in draft.Steps) InsertStep(step, false);
        BuildSchedule();
        BuildDetails();
        ready = true;
        MainPage();
        Loaded += (_, _) => FocusLater(Headline);
    }

    private void FocusLater(Control field)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (field.IsVisible && field.IsEnabled) field.Focus();
        });
    }

    private void Page(string title, string? primary, Action? apply, Action? returnTo = null,
        string? secondary = null, Action? secondaryClick = null, bool confirmDelete = false)
    {
        if (InWriter && Keyboard.FocusedElement is Control current && Writer.IsKeyboardFocusWithin)
            returnFocus = current;
        discard = null;
        destructive = confirmDelete;
        accept = apply;
        back = returnTo ?? MainPage;
        extra = secondaryClick;
        Error("");
        Heading.Text = title;
        Writer.Visibility = Shortcut.Visibility = More.Visibility = Visibility.Collapsed;
        Options.Children.Clear();
        Options.Visibility = BackAction.Visibility = Visibility.Visible;
        Primary.Content = primary;
        Primary.IsEnabled = true;
        Primary.Visibility = Show(primary is not null);
        Cancel.Content = primary is null ? "返回" : "取消";
        Extra.Content = secondary;
        Extra.Visibility = Show(secondary is not null);
        Scroller.ScrollToTop();
        FocusLater(BackAction);
    }

    private void MainPage()
    {
        discard = null;
        back = extra = null;
        destructive = false;
        accept = () => Save(null);
        Options.Children.Clear();
        Options.Visibility = BackAction.Visibility = Extra.Visibility = Visibility.Collapsed;
        More.Visibility = Show(item is not null);
        Writer.Visibility = Shortcut.Visibility = Primary.Visibility = Visibility.Visible;
        Heading.Text = item is null ? "新建待办" : "编辑待办";
        Cancel.Content = "取消";
        Primary.Content = item is null ? "创建待办" : "保存修改";
        Refresh();
        if (returnFocus is { } field)
        {
            FocusLater(field);
            returnFocus = null;
        }
        else Scroller.ScrollToTop();
    }

    private TodoDraft Read() => new(Headline.Text, Note.Text, date, Parse(start), Parse(end), priority)
    {
        Steps = ReadSteps(), CategoryId = category, TagIds = [.. tags], ReminderOffset = reminder,
    };

    private bool Dirty()
    {
        var now = Read();
        return TimeError() is not null || replaceSeries || rule != item?.Series?.Rule
            || !tags.SetEquals(original.TagIds) || !now.Steps.SequenceEqual(original.Steps)
            || (now with { Steps = original.Steps, TagIds = original.TagIds }) != original;
    }

    private void Refresh()
    {
        if (!ready) return;
        Error("");
        var draft = Read();
        if (InWriter) Primary.IsEnabled = !string.IsNullOrWhiteSpace(draft.Title);
        UpdateSteps(draft.Steps);
        UpdateSchedule();
        UpdateLabels();
        Changed?.Invoke(draft, rule);
    }

    internal void PublishDraft() => Changed?.Invoke(Read(), rule);

    internal void RequestClose()
    {
        if (Busy) return;
        if (back is not null) { back(); return; }
        IfCleanOrDiscard(() => Cancelled?.Invoke());
    }

    internal void Escape()
    {
        if (InWriter && !Busy && Keyboard.FocusedElement is TextBox { Parent: DockPanel { Tag: StepRow } step } field
            && Steps.Children.Contains(step) && string.IsNullOrWhiteSpace(field.Text))
        {
            Steps.Children.Remove(step);
            Refresh();
            AddStep.Focus();
            return;
        }
        RequestClose();
    }

    private void IfCleanOrDiscard(Action proceed)
    {
        if (!Dirty()) { proceed(); return; }
        Page("未保存的待办", "继续编辑", MainPage);
        Options.Children.Add(Message("放弃这次修改？返回编辑可以继续填写。"));
        Cancel.Content = "放弃更改";
        // Only the explicit discard button commits the destructive choice.
        discard = proceed;
    }

    private void CloseClicked(object sender, RoutedEventArgs e)
    {
        if (sender == Cancel && discard is not null) discard();
        else RequestClose();
    }

    private void ExtraClicked(object sender, RoutedEventArgs e) => extra?.Invoke();

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (Primary.IsEnabled) accept?.Invoke();
    }

    private void HandleKeys(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Busy) return;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            e.Handled = true;
            if (Primary.IsVisible && Primary.IsEnabled && !destructive) accept?.Invoke();
        }
        else if (InWriter && e.OriginalSource == Headline)
        {
            e.Handled = true;
            if (Primary.IsEnabled) Save(null);
        }
        else if (InWriter && (e.OriginalSource == start || e.OriginalSource == end))
        {
            e.Handled = true;
            FinishClock();
        }
    }

    private void Error(string message)
    {
        Feedback.Text = message;
        Feedback.Visibility = Show(message.Length > 0);
    }

    private void Save(bool? completed)
    {
        var updated = Read();
        if (TimeError() is { } problem)
        {
            ExpandClock();
            Error(problem);
            return;
        }
        if (updated.ValidationError() is { } error) { Error(error); return; }
        if (replaceSeries && rule is not null && (updated.Date is not { } anchor || !rule.Valid(anchor)))
        {
            Error("重复任务需要日期，结束日期不能早于首次安排。");
            return;
        }
        Commit(() => todo.SaveEditorAsync(id, updated, replaceSeries, rule, completed));
    }

    private async void Commit(Func<Task> operation)
    {
        if (await Write(operation)) Saved?.Invoke();
    }

    private async Task<bool> Write(Func<Task> operation)
    {
        if (Busy) return false;
        IsEnabled = false;
        try
        {
            await operation();
            return true;
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            Error("无法写入本地待办，请重试。");
            return false;
        }
        finally { IsEnabled = true; }
    }

    private void MoreClicked(object sender, RoutedEventArgs e)
    {
        if (item is null) return;
        Page("更多操作", null, null);
        var status = item.SkippedAt is { } skipped ? $"已跳过 · {skipped.ToLocalTime():yyyy/M/d HH:mm}"
            : item.CompletedAt is { } done ? $"已完成 · {done.ToLocalTime():yyyy/M/d HH:mm}"
            : item.IsOverdue(DateTime.Now) ? "已逾期" : "待完成";
        Options.Children.Add(Message(status + "　" + item.Draft.Title));
        Options.Children.Add(Choice(item.Completed ? "恢复为待完成" : "标为已完成", () => { MainPage(); Save(!item.Completed); }));
        if (item.Completed && !item.InArchive(DateTimeOffset.Now))
            ActionRow("归档", () => todo.ArchiveAsync(id));
        if (!item.Completed && item.Draft.Date is not null)
            ActionRow("推迟到明天", () => todo.RescheduleAsync(id, Today.AddDays(1), item.Draft.Start, item.Draft.End));
        if (!item.Completed && item.Series is { Advanced: false })
            ActionRow("跳过本次", () => todo.SkipAsync(id));
        var delete = Choice("删除待办", () =>
        {
            Page("删除待办", "确认删除", () => Commit(() => todo.DeleteAsync(id)), () => MoreClicked(this, e), confirmDelete: true);
            Options.Children.Add(Message($"确定删除「{item.Draft.Title}」？"));
        }, danger: true);
        Options.Children.Add(delete);

        void ActionRow(string name, Func<Task> operation) =>
            Options.Children.Add(Choice(name, () => IfCleanOrDiscard(() => Commit(operation))));
    }
}
