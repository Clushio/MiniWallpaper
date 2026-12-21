using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using MiniWallpaper.Presentation;

namespace MiniWallpaper.Usage;

public sealed class UsageChart : FrameworkElement
{
    private const double Left = 40;
    private const double Right = 3;
    private static readonly Pen GridPen = new(ChartBrush("ChartGridBrush"), 1);
    private static readonly Brush TextBrush = ChartBrush("SecondaryInkBrush");
    private static readonly Brush SelectionBrush = ChartBrush("ChartSelectionBrush");
    private static readonly Brush SelectionPoint = ChartBrush("InkBrush");
    // The order matches the color indices saved for app and task categories.
    private static readonly (Brush Fill, Brush Ink)[] Palette =
    [
        Swatch("Blue"), Swatch("Green"), Swatch("Red"), Swatch("Orange"),
        Swatch("Purple"), Swatch("Cyan"), Swatch("Pink"), Swatch("Lime"),
    ];
    private static readonly (Brush Fill, Brush Ink) Unclassified = Swatch("Other");
    internal static Brush Highlight => Palette[0].Fill;
    private static readonly Typeface Labels = new("Segoe UI, Microsoft YaHei UI");
    private static readonly double[] ScaleSteps = [15d, 30, 60, 120, 180, 240, 360, 480, 720, 960, 1440];
    private static readonly DependencyProperty RevealProperty = DependencyProperty.Register(
        "Reveal", typeof(double), typeof(UsageChart), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    private IReadOnlyList<UsageColumn> columns = [];
    private bool week;
    private bool trend;
    private bool totalsOnly;
    private Brush lineBrush = Highlight;
    private int selection = -1;
    internal event Action<int>? PointInvoked;
    internal static int PaletteSize => Palette.Length;
    internal double Reveal { get => (double)GetValue(RevealProperty); set => SetValue(RevealProperty, value); }
    internal void AnimateReveal()
    {
        if (InterfaceMotion.Enabled)
            BeginAnimation(RevealProperty, InterfaceMotion.Ease(0, 1, 330));
    }

    internal void SetReport(UsageReport report, bool totals = false) => SetSeries(report.Columns, report.Range.Days > 1, false, totals);
    internal void SetDailySeries(IReadOnlyList<UsageColumn> values, bool line = false, bool totals = false, Brush? stroke = null) =>
        SetSeries(values, true, line, totals, stroke);

    internal void SetTrend(UsageReport report, string? categoryId) =>
        SetSeries(categoryId is null ? report.Columns : report.Columns.Select(column => column with
        {
            Groups = column.Groups.Where(group => (group.Category?.Id ?? "") == categoryId).ToArray(),
        }).ToArray(), true, true, stroke: categoryId is null ? null
            : ColorFor(report.Categories.FirstOrDefault(group => (group.Category?.Id ?? "") == categoryId)?.Category));

    private void SetSeries(IReadOnlyList<UsageColumn> values, bool weekly, bool drawTrend, bool totals = false, Brush? stroke = null)
    {
        columns = values;
        week = weekly;
        trend = drawTrend;
        totalsOnly = totals;
        lineBrush = stroke ?? Highlight;
        if (selection >= columns.Count)
            selection = -1;
        UpdateSelectionText();
        InvalidateVisual();
    }

    internal static Brush ColorFor(UsageCategory? category) =>
        category is null ? Unclassified.Fill : ColorAt(category.ColorIndex);

    private static (Brush Fill, Brush Ink) Swatch(string color) =>
        (ChartBrush($"Chart{color}Brush"), ChartBrush($"Chart{color}InkBrush"));

    private static (Brush Fill, Brush Ink) SwatchAt(int index) => Palette[(uint)index % (uint)Palette.Length];
    internal static Brush ColorAt(int index) => SwatchAt(index).Fill;
    internal static Brush CategoryInk(int? index) => index is int i ? SwatchAt(i).Ink : Unclassified.Ink;

    protected override void OnRender(DrawingContext drawing)
    {
        base.OnRender(drawing);
        if (columns.Count == 0 || ActualWidth < 140 || ActualHeight < 65)
            return;

        const double top = 9;
        var bottom = ActualHeight - 23;
        var width = ActualWidth - Left - Right;
        var unit = width / columns.Count;
        var max = columns.Max(column => column.Ticks) / (double)TimeSpan.TicksPerMinute;
        var limit = ScaleSteps.FirstOrDefault(value => value >= max, max);
        var scale = (bottom - top) / (limit * TimeSpan.TicksPerMinute);
        drawing.DrawRectangle(Brushes.Transparent, null, new(0, 0, ActualWidth, ActualHeight));

        for (var step = 0; step < 3; step++)
        {
            var y = bottom - (bottom - top) * step / 2;
            drawing.DrawLine(GridPen, new(Left, y), new(ActualWidth - Right, y));
            var minutes = limit * step / 2;
            DrawLabel(this, drawing, minutes >= 60 ? $"{minutes / 60:0.#}h" : $"{minutes:0.#}m", Left - 7, y - 7, alignRight: true);
        }

        Point[] points = trend ? new Point[columns.Count] : [];
        var progress = Reveal;
        for (var i = 0; i < columns.Count; i++)
        {
            var center = Left + (i + .5) * unit;
            var barWidth = Math.Min(unit * (week ? .52 : .61), 58);
            var column = columns[i];
            if (i == selection)
                drawing.DrawRoundedRectangle(SelectionBrush, null, new(Left + i * unit, top, unit, bottom - top), 5, 5);

            if (trend)
                points[i] = new(center, bottom - column.Ticks * scale);
            else if (column.Ticks > 0 && progress > 0)
            {
                var phase = .16 * i / Math.Max(1, columns.Count - 1);
                var growth = Math.Clamp((progress - phase) / (1 - phase), 0, 1);
                if (growth > 0 && totalsOnly)
                    drawing.DrawRoundedRectangle(Highlight, null, new(center - barWidth / 2, bottom - column.Ticks * scale * growth, barWidth, column.Ticks * scale * growth), 3, 3);
                else if (growth > 0)
                    DrawBar(drawing, column, center, bottom, barWidth, scale * growth);
            }

            if (week ? i % Math.Max(1, (int)Math.Ceiling(45 / unit)) == 0 : i % 4 == 0)
                DrawLabel(this, drawing, column.Label, center, bottom + 6);
        }

        if (trend)
        {
            drawing.PushClip(new RectangleGeometry(new Rect(Left, 0, width * progress, ActualHeight)));
            var stroke = new Pen(lineBrush, 2) { LineJoin = PenLineJoin.Round };
            for (var i = 1; i < points.Length; i++)
                drawing.DrawLine(stroke, points[i - 1], points[i]);
            for (var i = 0; i < points.Length; i++)
                drawing.DrawEllipse(i == selection ? SelectionPoint : lineBrush, null, points[i], i == selection ? 4 : 2.7, i == selection ? 4 : 2.7);
            drawing.Pop();
        }
    }

    private static void DrawBar(DrawingContext drawing, UsageColumn column, double center, double bottom, double width, double scale)
    {
        var height = column.Ticks * scale;
        var rect = new Rect(center - width / 2, bottom - height, width, height);
        drawing.PushClip(new RectangleGeometry(rect, 3, 3));
        var y = bottom;
        foreach (var group in column.Groups)
        {
            var part = group.Duration.Ticks * scale;
            y -= part;
            drawing.DrawRectangle(ColorFor(group.Category), null, new(rect.Left, y, width, part));
        }
        drawing.Pop();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Select(GetPoint(e.GetPosition(this)));
        Cursor = selection >= 0 && PointInvoked is not null ? Cursors.Hand : Cursors.Arrow;
    }

    private int GetPoint(Point point) => columns.Count == 0 || point.X < Left || point.X >= ActualWidth - Right
        ? -1 : (int)((point.X - Left) * columns.Count / (ActualWidth - Left - Right));

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (PointInvoked is not null && GetPoint(e.GetPosition(this)) is var index && index >= 0)
        {
            Select(index);
            PointInvoked.Invoke(index);
            e.Handled = true;
        }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (!IsKeyboardFocused)
            Select(-1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key is Key.Enter or Key.Space && selection >= 0 && PointInvoked is not null)
        {
            PointInvoked.Invoke(selection);
            e.Handled = true;
            return;
        }
        if (columns.Count == 0 || e.Key is not (Key.Left or Key.Right))
            return;
        Select(Math.Clamp(selection + (e.Key == Key.Right ? 1 : -1), 0, columns.Count - 1));
        e.Handled = true;
    }

    private void Select(int index)
    {
        if (index == selection)
            return;
        selection = index;
        UpdateSelectionText();
        InvalidateVisual();
    }

    private void UpdateSelectionText()
    {
        var label = selection < 0 ? "" : Detail(columns[selection]);
        ToolTip = selection < 0 ? null : label;
        AutomationProperties.SetHelpText(this, label);
    }

    private static string Detail(UsageColumn column) =>
        $"{column.Detail}　{FormatDuration(TimeSpan.FromTicks(column.Ticks))}" + string.Concat(column.Groups.Select(group =>
            $"\n{group.Category?.Name ?? "未分类"}　{FormatDuration(group.Duration)}"));

    internal static void DrawLabel(Visual owner, DrawingContext drawing, string text, double x, double y, bool alignRight = false)
    {
        var label = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            Labels, 11, TextBrush, VisualTreeHelper.GetDpi(owner).PixelsPerDip);
        drawing.DrawText(label, new(x - label.Width * (alignRight ? 1 : .5), y));
    }

    internal static string FormatDuration(TimeSpan time)
    {
        if (time == TimeSpan.Zero)
            return "0 分钟";
        if (time.TotalMinutes < 1)
            return $"{Math.Max(1, (int)time.TotalSeconds)} 秒";
        return time.TotalHours >= 1
            ? $"{(int)time.TotalHours} 小时 {time.Minutes} 分钟"
            : $"{(int)time.TotalMinutes} 分钟";
    }

    internal static string FormatCompactDuration(TimeSpan duration) => duration.TotalHours >= 1
        ? $"{(int)duration.TotalHours} 时 {duration.Minutes:00} 分"
        : FormatDuration(duration);

    internal static Brush ChartBrush(string key) => (Brush)Application.Current.FindResource(key);
}
