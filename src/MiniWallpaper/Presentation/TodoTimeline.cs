using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using MiniWallpaper.Todo;

namespace MiniWallpaper.Presentation;

internal sealed partial class TodoTimeline : ScrollViewer
{
    private const double Gutter = 52;
    private const double MinuteHeight = 1.08;
    private const double TrackHeight = 1440 * MinuteHeight;
    private static readonly CultureInfo Chinese = CultureInfo.GetCultureInfo("zh-CN");

    private readonly ScrollViewer vertical = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        MaxHeight = 470, HorizontalContentAlignment = HorizontalAlignment.Stretch,
    };
    private readonly Grid headers = new();
    private readonly Grid tracks = new() { Height = TrackHeight };
    private readonly List<DayTrack> dayTracks = [];
    private (DateOnly First, int Days, DateOnly Selected, DateOnly Today, TodoOptions Options)? period;
    private PlannedItem[] rendered = [];
    private bool firstRender = true;

    private sealed record PlannedItem(Guid Id, TodoDraft Draft, bool Completed, bool Overdue);

    internal TodoTimeline()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        scrollTimer.Tick += ScrollStep;
        var root = new DockPanel();
        DockPanel.SetDock(headers, Dock.Top);
        root.Children.Add(headers);
        vertical.Content = tracks;
        root.Children.Add(vertical);
        Content = root;
    }

    internal event Action<DateOnly>? DateRequested;
    internal event Action<TodoItem>? ItemRequested;

    internal void Present(DateOnly first, int days, DateOnly selected, IReadOnlyList<TodoItem> items, TodoOptions options, DateTime local)
    {
        var today = DateOnly.FromDateTime(local);
        var shown = items.Where(item => item.SkippedAt is null && item.Draft.Date is { } date && date.DayNumber - first.DayNumber >= 0
            && date.DayNumber - first.DayNumber < days && (options.ShowCompleted || !item.Completed)).ToArray();
        var snapshot = shown.Select(item => new PlannedItem(item.Id, item.Draft, item.Completed, item.IsOverdue(local))).ToArray();
        var next = (first, days, selected, today, options);
        if (period == next && rendered.SequenceEqual(snapshot))
        {
            MoveClock(local);
            return;
        }
        period = next;
        ClearPreview();
        rendered = snapshot;
        headers.Children.Clear();
        tracks.Children.Clear();
        dayTracks.Clear();
        ConfigureColumns(headers, days);
        ConfigureColumns(tracks, days);
        if (Content is FrameworkElement root)
            root.MinWidth = days == 1 ? 275 : Gutter + days * 91 + SystemParameters.VerticalScrollBarWidth;
        headers.Margin = new(0, 0, SystemParameters.VerticalScrollBarWidth, 0);
        headers.Children.Add(new TextBlock
        {
            Text = "全天", VerticalAlignment = VerticalAlignment.Top, Margin = new(0, 58, 7, 0),
            TextAlignment = TextAlignment.Right, Foreground = Brush("SecondaryInkBrush"),
        });
        tracks.Children.Add(new TimeLabels(Brush("SecondaryInkBrush")));
        var dateItems = shown.ToLookup(item => item.Draft.Date);
        for (var index = 0; index < days; index++)
        {
            var date = first.AddDays(index);
            var tasks = dateItems[date].ToArray();
            var header = CreateHeader(date, date == today, date == selected, tasks);
            Grid.SetColumn(header, index + 1);
            headers.Children.Add(header);
            var track = new DayTrack(date, options.GridInterval, Brush("CanvasBrush"), Brush("DividerBrush"), Brush("AccentBrush"));
            Grid.SetColumn(track, index + 1);
            dayTracks.Add(track);
            tracks.Children.Add(track);
            EnableTrackDrop(track, shown, options);
            var lanes = TodoPlan.Layout(tasks);
            foreach (var lane in lanes)
                AddBlock(track, lane, shown);
        }
        MoveClock(local);
        if (firstRender)
        {
            firstRender = false;
            var firstTask = shown.Where(item => item.Draft.Start.HasValue).Select(item => TodoPlan.Minute(item.Draft.Start!.Value))
                .DefaultIfEmpty(9 * 60).Min();
            vertical.ScrollToVerticalOffset(Math.Max(0, firstTask - 45) * MinuteHeight);
        }
    }

    private static void ConfigureColumns(Grid grid, int days)
    {
        grid.ColumnDefinitions.Clear();
        grid.ColumnDefinitions.Add(new() { Width = new(Gutter) });
        for (var index = 0; index < days; index++)
            grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
    }

    private StackPanel CreateHeader(DateOnly date, bool today, bool selected, TodoItem[] tasks)
    {
        var column = new StackPanel { Margin = new(1, 0, 1, 2) };
        var pending = tasks.Count(item => !item.Completed);
        var label = $"{date:M/d} {date.ToDateTime(TimeOnly.MinValue).ToString("ddd", Chinese)}";
        var open = new Button
        {
            Content = today ? $"{label} · 今" : label, Style = (Style)FindResource("FlatButton"), Padding = new(3, 4, 3, 4),
            Background = Brush(today ? "SelectedBrush" : "RaisedBrush"), BorderBrush = selected ? Brush("AccentBrush") : Brushes.Transparent,
        };
        AutomationProperties.SetName(open, $"{label}{(today ? "，今天" : "")}，{pending} 项待办");
        open.Click += (_, _) => DateRequested?.Invoke(date);
        EnableAllDayDrop(open, date);
        column.Children.Add(open);
        column.Children.Add(new TextBlock
        {
            Text = pending == 0 ? " " : $"{pending} 项待办", FontSize = 11, Margin = new(0, 4, 0, 4),
            HorizontalAlignment = HorizontalAlignment.Center, Foreground = Brush("SecondaryInkBrush"),
        });
        var allDay = new StackPanel { Background = Brush("CanvasBrush"), MinHeight = 26 };
        foreach (var item in tasks.Where(item => item.Draft.Start is null))
        {
            var button = new Button
            {
                Content = new TextBlock { Text = item.Draft.Title, TextTrimming = TextTrimming.CharacterEllipsis },
                Style = (Style)FindResource("UsageRowButton"), Foreground = ItemColor(item), Padding = new(4, 2, 4, 2),
                Opacity = item.Completed ? .55 : 1,
            };
            AutomationProperties.SetName(button, item.Draft.Title);
            TodoDrag.Source(button, () => item, () => ItemRequested?.Invoke(item), () => GestureEnded?.Invoke());
            allDay.Children.Add(button);
        }
        EnableAllDayDrop(allDay, date);
        column.Children.Add(new ScrollViewer
        {
            Content = allDay, MaxHeight = 93, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        return column;
    }

    private Brush Brush(string name) => (Brush)FindResource(name);

    private Brush ItemColor(TodoItem item) => Brush(item.IsOverdue(DateTime.Now) ? "WarningInkBrush" : item.Draft.Priority switch
    {
        TodoPriority.High => "DangerInkBrush", TodoPriority.Medium => "AccentBrush", _ => "SecondaryInkBrush",
    });

    private void AddBlock(DayTrack track, TodoLane lane, IReadOnlyList<TodoItem> shown)
    {
        var item = lane.Item;
        var start = TodoPlan.Minute(item.Draft.Start!.Value);
        var end = TodoPlan.Minute(item.Draft.End!.Value);
        var text = new StackPanel { Margin = new(5, 1, 4, 1) };
        text.Children.Add(new TextBlock { Text = item.Draft.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            FontSize = 12, LineHeight = 14, LineStackingStrategy = LineStackingStrategy.BlockLineHeight });
        text.Children.Add(new TextBlock { Text = TodoView.TimeLabel(item.Draft), Foreground = Brush("SecondaryInkBrush"), FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis, LineHeight = 13, LineStackingStrategy = LineStackingStrategy.BlockLineHeight });
        if (period?.Days == 1 && end - start >= 65 && !string.IsNullOrWhiteSpace(item.Draft.Description))
            text.Children.Add(new TextBlock { Text = item.Draft.Description, Foreground = Brush("SecondaryInkBrush"), FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
        var button = new Button { Style = (Style)FindResource("UsageRowButton"), Content = text, Padding = new(0), VerticalContentAlignment = VerticalAlignment.Top };
        var conflict = !item.Completed && TodoPlan.Conflicts(shown, item.Id, TodoSlot.For(item.Draft, track.Date)).Length > 0;
        var overlay = new Grid();
        overlay.Children.Add(button);
        var block = new Border
        {
            Background = Brush("SelectedBrush"), BorderBrush = conflict ? Brush("WarningInkBrush") : ItemColor(item),
            BorderThickness = new(2, conflict ? 1 : 0, conflict ? 1 : 0, conflict ? 1 : 0), CornerRadius = new(5),
            Height = Math.Max(8, (end - start) * MinuteHeight - 2), Child = overlay,
            ClipToBounds = true, Opacity = item.Completed ? .52 : 1,
        };
        var label = $"{item.Draft.Title}　{TodoView.TimeLabel(item.Draft)}" + (conflict ? "　时间冲突" : "");
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
        TodoDrag.Source(button, () => item, () => ItemRequested?.Invoke(item), () => GestureEnded?.Invoke(), MinuteHeight);
        AddResizeHandles(overlay, track, item, shown);
        SetTop(block, start * MinuteHeight + 1);
        track.AddBlock(block, lane.Index, lane.Columns);
    }

    internal void MoveClock(DateTime local)
    {
        var today = DateOnly.FromDateTime(local);
        foreach (var track in dayTracks)
            track.MoveClock(track.Date == today ? local.TimeOfDay.TotalMinutes * MinuteHeight : null);
    }

    private static void SetTop(UIElement element, double top) => Canvas.SetTop(element, top);

    private sealed class DayTrack : Canvas
    {
        private readonly Brush rule;
        private readonly int interval;
        private readonly Border clock;
        private readonly List<(FrameworkElement Block, int Lane, int Columns)> blocks = [];
        internal DateOnly Date { get; }

        internal DayTrack(DateOnly date, int minutes, Brush background, Brush line, Brush accent)
        {
            Date = date;
            interval = minutes;
            rule = line;
            Background = background;
            ClipToBounds = true;
            clock = new Border { Height = 1, Background = accent, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
            SetZIndex(clock, 3);
            Children.Add(clock);
            SizeChanged += (_, _) => ArrangeBlocks();
        }

        internal void AddBlock(FrameworkElement block, int lane, int columns)
        {
            blocks.Add((block, lane, columns));
            Children.Add(block);
        }

        private void ArrangeBlocks()
        {
            clock.Width = ActualWidth;
            foreach (var (block, lane, columns) in blocks)
            {
                var width = ActualWidth / columns;
                SetLeft(block, lane * width + 2);
                block.Width = Math.Max(1, width - 4);
            }
        }

        internal void MoveClock(double? top)
        {
            clock.Visibility = top.HasValue ? Visibility.Visible : Visibility.Collapsed;
            if (top is double y)
                SetTop(clock, y);
        }

        protected override void OnRender(DrawingContext drawing)
        {
            base.OnRender(drawing);
            drawing.DrawRectangle(rule, null, new Rect(0, 0, 1, ActualHeight));
            for (var minute = 0; minute < 1440; minute += interval)
            {
                drawing.PushOpacity(minute % 60 == 0 ? 1 : .36);
                drawing.DrawRectangle(rule, null, new Rect(0, minute * MinuteHeight, ActualWidth, 1));
                drawing.Pop();
            }
        }
    }

    private sealed class TimeLabels(Brush ink) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawing)
        {
            for (var hour = 0; hour < 24; hour++)
            {
                var text = new FormattedText($"{hour:00}:00", CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 11, ink, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                drawing.DrawText(text, new Point(Math.Max(0, ActualWidth - text.Width - 8), hour * 60 * MinuteHeight));
            }
        }
    }
}
