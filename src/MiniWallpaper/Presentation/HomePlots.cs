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
            double opacity=future?.16:days>1||selected!=today?active?1:.41:1;
            dc.PushOpacity((.12+scale*.88)*opacity);
            bool empty=!future&&!current&&mode!=0&&fraction==0;
            double radius=r*(hover==i?1.45:.6+.4*scale);
            dc.DrawEllipse(empty?null:current?Gold:future?Brushes.White:fill,empty?new Pen(Blue[3],1):null,center,radius,radius);
            if(current||active||hover==i)dc.DrawEllipse(null,new Pen(current?Gold:Blue[4],1),center,r+1.75,r+1.75);
            dc.Pop();
        }
        for(int m=1;m<=12;m++)Label(dc,m+"月",(m-.5)*ActualWidth/12,ActualHeight-15,Blue[4],.5);
    }
}

public sealed class HomeTracks : HomePlot
{
    // Pointer movement should only redraw the selection outline, never the
    // underlying 30 x 96 cells, labels and totals.
    private readonly DrawingVisual highlight = new();
    public HomeTracks() => AddVisualChild(highlight);
    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) =>
        index == 0 ? highlight : throw new ArgumentOutOfRangeException(nameof(index));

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
        if(report is null||Step<=0)return;
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        var text=Resource("SecondaryInkBrush");var idle=Resource("DividerBrush");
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
                if(current&&slot*15>now.TimeOfDay.TotalMinutes)dc.PushOpacity(.42);
                var color=average||segment==null?idle:UsageChart.ColorFor(segment.Category);
                dc.DrawRoundedRectangle(color,null,rect,2,2);
                if(average && mean[slot] > 0)
                {
                    dc.PushOpacity(Math.Min(1,mean[slot]/15));
                    dc.DrawRoundedRectangle(Resource("AccentBrush"),null,rect,2,2);
                    dc.Pop();
                }
                if(current&&slot*15>now.TimeOfDay.TotalMinutes)dc.Pop();
            }
            if(current&&rows==1)
            {
                double x=Left+Step*now.TimeOfDay.TotalMinutes/15;
                dc.DrawLine(new Pen(Resource("InkBrush"),1.5),new Point(x,-2),new Point(x,RowHeight+2));
                dc.DrawEllipse(Resource("InkBrush"),null,new Point(x,-2),3.5,3.5);
            }
        }
        for(int i=0;i<=4;i++)Label(dc,$"{6*i:00}:00",Left+Step*i*24,Height-16,text,i/4d);
    }
}
