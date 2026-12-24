using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

public abstract class HomePlot : FrameworkElement
{
    private long resumeHover;
    internal void Scrolling()
    {
        resumeHover = Environment.TickCount64 + 120;
        if (!tip.IsOpen) return;
        tip.IsOpen = false;
        Hover(null);
    }

    protected readonly ToolTip tip = new() { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse, IsHitTestVisible = false };
    protected HomePlot()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        IsVisibleChanged += (_,_) => tip.IsOpen = false;
        MouseLeave += (_,_) => { tip.IsOpen=false; Hover(null); };
        MouseMove += (_,e) =>
        {
            // Scrolling under a stationary pointer can synthesize mouse moves.
            if (Environment.TickCount64 < resumeHover) return;
            var s=Hover(e.GetPosition(this));
            tip.Content=s;
            tip.IsOpen=s is not null;
        };
        MouseLeftButtonUp += (_,e) => { tip.IsOpen=false; Focus(); Invoke(e.GetPosition(this)); };
    }
    protected abstract string? Hover(Point? position);
    protected abstract void Invoke(Point p);
    protected Brush Resource(string key) => (Brush)FindResource(key);

    // A single shape can carry its own opacity. Avoid compositing an intermediate
    // surface per dot/cell on every scroll. Clone preserves the theme binding.
    protected static Brush Translucent(Brush source, double opacity)
    {
        var brush = source.Clone();
        brush.Opacity *= opacity;
        if (brush.CanFreeze) brush.Freeze();
        return brush;
    }
    protected void Label(DrawingContext dc,string s, double x,double y,Brush color,double align=0)
    {
        var text=new FormattedText(s,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
            new Typeface("Segoe UI, Microsoft YaHei UI"),11,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text,new Point(x-align*text.Width,y));
    }
}

public sealed class HomeYear : HomePlot
{
    internal sealed record Day(TimeSpan Total, UsageCategory? Leading, int Done, int Tasks);
    private static readonly Brush[] Blue = new[]{"#435376","#5a74a9","#799fee","#97c0ff","#c2e2ff"}
        .Select(s => {var b=new SolidColorBrush((Color)ColorConverter.ConvertFromString(s));b.Freeze();return (Brush)b;}).ToArray();
    private static readonly Brush Gold=new SolidColorBrush(Color.FromRgb(255,213,151));
    private static readonly Brush Future = Translucent(Brushes.White, .16);
    private readonly Dictionary<Brush, Brush> outsideRange = new();

    private Brush Dim(Brush source)
    {
        if (!outsideRange.TryGetValue(source, out var dimmed))
            outsideRange[source] = dimmed = Translucent(source, .41);
        return dimmed;
    }
    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register("Progress",typeof(double),typeof(HomeYear),
        new FrameworkPropertyMetadata(1d,FrameworkPropertyMetadataOptions.AffectsRender));
    private DateOnly today,first,selected;
    private Day[] values=[];
    private int days,offset,columns,mode;
    private int hover=-1;
    internal event Action<DateOnly>? Pick;
    internal event Action<int>? History;
    internal bool RequiresHistory => mode is 1 or 2;
    internal void RedrawHistory()
    {
        InvalidateVisual();
        if(tip.IsOpen && hover>=0 && hover<values.Length)tip.Content=Describe(hover);
    }
    internal void Set(DateOnly now,DateOnly end,int count,Day[] items)
    {
        bool reset=values.Length==0||first.Year!=end.Year;
        bool change=reset||end!=selected||count!=days;
        today=now;first=new(end.Year,1,1);selected=end;days=count;values=items;
        offset=((int)first.DayOfWeek+6)%7;
        columns=(offset+values.Length+6)/7;
        InvalidateVisual();
        if(change)Replay(reset);
    }
    private bool all;
    private bool activeView;

    internal void SetActive(bool active)
    {
        activeView = active;
        UpdateCache();
    }

    private void UpdateCache()
    {
        // Reuse the stationary dots when the banner moves. Don't rasterize each
        // frame of the reveal, keep large surfaces, or hold a cache off-page.
        var dpi = VisualTreeHelper.GetDpi(this);
        if (activeView && RenderCapability.Tier >= 0x20000 && (double)GetValue(ProgressProperty) >= 1 &&
            ActualWidth > 0 && ActualHeight > 0 &&
            ActualWidth * ActualHeight * dpi.DpiScaleX * dpi.DpiScaleY <= 240_000)
            CacheMode ??= new BitmapCache { SnapsToDevicePixels = true };
        else if (CacheMode != null)
            CacheMode = null;
    }

    internal bool Animate { get; set; } = true;
    internal void Stop() => BeginAnimation(ProgressProperty,null);
    internal void Replay(bool full=true)
    {
        all=full;
        var pulse = new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(full?1100:510)) { FillBehavior=FillBehavior.Stop };

        BeginAnimation(ProgressProperty, Animate && InterfaceMotion.Enabled ? pulse : null);
    }
    internal void Mode(int index){mode=index;InvalidateVisual();if(RequiresHistory)History?.Invoke(0);}
    private int Index(Point p)
    {
        int row=(int)(p.Y/Math.Max(1,(ActualHeight-19)/7));
        int i=(int)(p.X/Math.Max(1,ActualWidth)*columns)*7+row-offset;
        return row<7&&i>=0&&i<values.Length?i:-1;
    }
    protected override string? Hover(Point? position)
    {
        int i=position is Point p?Index(p):-1;
        if(i!=hover){hover=i;InvalidateVisual();}
        if(i<0)return null;
        if(first.AddDays(i)<=today) History?.Invoke(first.AddDays(i).Month);
        return Describe(i);
    }
    private string Describe(int i)
    {
        var date=first.AddDays(i);var d=values[i];
        if(date>today)return $"{date:M 月 d 日} · 未来";
        var category=d.Total>TimeSpan.Zero?d.Leading?.Name??"未分类":"—";
        return $"{date:M 月 d 日 ddd}\n活跃时长　{UsageChart.FormatDuration(d.Total)}\n主要分类　{category}\n完成待办　{d.Done} / {d.Tasks}";
    }
    protected override void Invoke(Point p)
    {
        int i=Index(p);
        if(i>=0&&first.AddDays(i)<=today)Pick?.Invoke(first.AddDays(i));
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (values.Length==0) return;
        int delta=e.Key switch {Key.Down=>1,Key.Up=>-1,Key.Left=>-7,Key.Right=>7,_=>0};
        if(delta==0)return;
        var next=selected.AddDays(delta);
        if(next.Year==first.Year&&next<=today)Pick?.Invoke(next);
        e.Handled=true;
    }
    protected override void OnRender(DrawingContext dc)
    {
        UpdateCache();
        if(columns==0||ActualHeight<=19)return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        double dx=ActualWidth/columns,dy=(ActualHeight-19)/7,r=Math.Min(dx,dy)*.31;
        double f=(double)GetValue(ProgressProperty);
        int end=selected.DayOfYear-1;
        for(int i=0;i<values.Length;i++)
        {
            var date=first.AddDays(i); var data=values[i];
            bool current=date==today,active=i<=end&&i>end-days,future=date>today;
            var center=new Point(((offset+i)/7+.5)*dx,((offset+i)%7+.5)*dy);
            double fraction=mode==3?(double)data.Done/Math.Max(1,data.Tasks):data.Total.TotalHours/10;
            Brush fill=mode switch { 1 or 3=>Blue[Math.Clamp((int)Math.Ceiling(fraction*5)-1,0,4)],
                2=>UsageChart.ColorFor(data.Leading),_=>Blue[4] };
            double phase=all?(double)i/values.Length:(double)(i-end+days-1)/days;
            double scale=(!all&&!active)||future?1:Math.Clamp((f-.8*phase)*5,0,1);
            bool dim = !future && !active && (days > 1 || selected != today);
            bool outlined = current || active || hover == i;
            bool fading = scale < 1 || (outlined && (dim || future));
            if (fading) dc.PushOpacity((.12 + scale * .88) * (future ? .16 : dim ? .41 : 1));
            bool empty=!future&&!current&&mode!=0&&fraction==0;
            double radius=r*(hover==i?1.45:.6+.4*scale);
            Brush color = empty ? Blue[3] : current ? Gold : future ? Brushes.White : fill;
            if (!fading) color = future ? Future : dim ? Dim(color) : color;
            dc.DrawEllipse(empty ? null : color, empty ? new Pen(color, 1) : null, center, radius, radius);
            if(outlined)dc.DrawEllipse(null,new Pen(current?Gold:Blue[4],1),center,r+1.75,r+1.75);
            if (fading) dc.Pop();
        }
        for(int m=1;m<=12;m++)Label(dc,m+"月",(m-.5)*ActualWidth/12,ActualHeight-15,Blue[4],.5);
    }
}

public sealed class HomeTracks : HomePlot
{
    // Pointer movement should only redraw the selection outline, never the
    // underlying 30 x 96 cells, labels and totals.
    private readonly DrawingVisual cells = new();
    private readonly DrawingVisual highlight = new();
    private bool active;

    public HomeTracks()
    {
        AddVisualChild(cells);
        AddVisualChild(highlight);
    }
    protected override int VisualChildrenCount => 2;
    protected override Visual GetVisualChild(int index) => index switch
    {
        0 => cells,
        1 => highlight,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    internal void SetActive(bool value)
    {
        active = value;
        UpdateCache();
    }

    private void UpdateCache()
    {
        // Keep labels as native text and the hover outline independent. Only the
        // multi-row grid is expensive enough to warrant a temporary GPU surface.
        var dpi = VisualTreeHelper.GetDpi(this);
        if (active && rows > 1 && RenderCapability.Tier >= 0x20000 &&
            ActualWidth * ActualHeight * dpi.DpiScaleX * dpi.DpiScaleY <= 1_500_000)
            cells.CacheMode ??= new BitmapCache();
        else
            cells.CacheMode = null;
    }

    private Rect Cell(int index) => new(Left + index % 96 * Step, index / 96 * RowHeight + 1,
        Math.Max(1, Step - Math.Clamp(Step * .17, 1, 3)), RowHeight - (rows > 1 ? 4 : 2));

    private void Highlight(int index)
    {
        hit = index;
        using var dc = highlight.RenderOpen();
        if (index < 0 || index >= rows * 96 || report is null || Step <= 0) return;
        var now = DateTime.Now;
        bool future = !average && report.Range.FirstDay.AddDays(index / 96) == DateOnly.FromDateTime(now)
            && index % 96 * 15 > now.TimeOfDay.TotalMinutes;
        if (future) dc.PushOpacity(.42);
        dc.DrawRoundedRectangle(null, new Pen(Resource("InkBrush"), 1), Cell(index), 2, 2);
        if (future) dc.Pop();
    }
    private UsageReport? report;
    private bool average;
    private int rows;
    private int hit=-1;
    private double Left => rows>1?49:0;
    private double Step => (ActualWidth-Left-(rows>1?62:0))/96;
    private double RowHeight => rows>1?17:28;
    internal event Action<DateOnly,int?>? Selected;
    internal event Action? Expand;
    private readonly double[] mean=new double[96];
    private string[] totals=[];
    internal void Set(UsageReport data,bool expanded)
    {
        if (report?.Range.FirstDay != data.Range.FirstDay || report.Range.Days != data.Range.Days
            || average != (data.Range.Days == 30 && !expanded))
        {
            tip.IsOpen = false;
            Highlight(-1);
        }
        report=data;
        average=data.Range.Days==30&&!expanded;
        rows=average?1:data.Range.Days;
        Height=rows*RowHeight+22;
        totals=new string[rows];
        Array.Clear(mean);
        for(int row=0;row<data.Range.Days;row++)
        {
            long total=0;
            for(int slot=0;slot<96;slot++)
            {
                var elapsed=data.Tracks[row*96+slot]?.Duration??TimeSpan.Zero;
                total+=elapsed.Ticks;
                mean[slot]+=elapsed.TotalMinutes/data.Range.Days;
            }
            if(!average)totals[row]=$"{total/TimeSpan.TicksPerHour}h {TimeSpan.FromTicks(total).Minutes:00}m";
        }
        InvalidateVisual();
    }
    private int At(Point p)
    {
        if(Step<=0||p.Y<0||p.Y>=rows*RowHeight)return -1;
        return (int)(p.Y/RowHeight)*96+Math.Clamp((int)((p.X-Left)/Step),0,95);
    }
    protected override string? Hover(Point? p)
    {
        int slot=p is Point point?At(point):-1;
        if(hit!=slot) Highlight(slot);
        if(slot<0||report is null)return null;
        var k=slot%96;
        var time=$"{k/4:00}:{k%4*15:00} – {(k+1)/4:00}:{(k+1)%4*15:00}";
        if(average)return $"{time}\n日均活跃 {mean[k]:0.#} 分钟";
        var v=report.Tracks[slot];
        var date=report.Range.FirstDay.AddDays(slot/96);
        string line=v is null?(date==DateOnly.FromDateTime(DateTime.Now)&&k*15>DateTime.Now.TimeOfDay.TotalMinutes?"尚未到达":"空闲"):
            $"{v.Category?.Name??"未分类"} · {UsageChart.FormatDuration(v.Duration)}";
        return $"{date:M/d}　{time}\n{line}";
    }
    protected override void Invoke(Point p)
    {
        int i=At(p);
        if(i<0||report is null)return;
        if(average){Expand?.Invoke();return;}
        Selected?.Invoke(report.Range.FirstDay.AddDays(i/96),rows==1?i/4:null);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if(e.Key==Key.Enter&&report!=null)
        {
            Invoke(new Point(Left+Step*(Math.Max(0,hit)%96+.5),RowHeight*(Math.Max(0,hit)/96+.5)));
            e.Handled=true;
        }
        if(e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            Highlight(Math.Clamp(Math.Max(0,hit)+(e.Key switch {Key.Left=>-1,Key.Right=>1,Key.Up=>-96,_=>96}),0,Math.Max(0,rows*96-1)));
            e.Handled=true;
        }
    }
    protected override void OnRender(DrawingContext dc)
    {
        if (hit >= 0) Highlight(hit);
        UpdateCache();
        using var grid = cells.RenderOpen();
        if(report is null||Step<=0)return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var text=Resource("SecondaryInkBrush");var idle=Resource("DividerBrush");
        Brush? futureIdle = null;
        var accent = Resource("AccentBrush");
        var now=DateTime.Now;
        for(int i=0;i<rows;i++)
        {
            var date=report.Range.FirstDay.AddDays(i);
            bool current=!average&&date==DateOnly.FromDateTime(now);
            if(rows>1)
            {
                Label(dc,date.ToString("M/d"),0,i*RowHeight,text);
                Label(dc,totals[i],ActualWidth,i*RowHeight,text,1);
            }
            for(int slot=0;slot<96;slot++)
            {
                int index=i*96+slot;
                var segment=report.Tracks[index];
                var rect=Cell(index);
                var color=average||segment==null?idle:UsageChart.ColorFor(segment.Category);
                if (current && slot * 15 > now.TimeOfDay.TotalMinutes)
                    color = color == idle ? (futureIdle ??= Translucent(idle, .42)) : Translucent(color, .42);
                grid.DrawRoundedRectangle(color,null,rect,2,2);
                if(average && mean[slot] > 0)
                {
                    grid.DrawRoundedRectangle(Translucent(accent, Math.Min(1,mean[slot]/15)),null,rect,2,2);
                }
            }
            if(current&&rows==1)
            {
                double x=Left+Step*now.TimeOfDay.TotalMinutes/15;
                grid.DrawLine(new Pen(Resource("InkBrush"),1.5),new Point(x,-2),new Point(x,RowHeight+2));
                grid.DrawEllipse(Resource("InkBrush"),null,new Point(x,-2),3.5,3.5);
            }
        }
        for(int i=0;i<=4;i++)Label(dc,$"{6*i:00}:00",Left+Step*i*24,Height-16,text,i/4d);
    }
}
