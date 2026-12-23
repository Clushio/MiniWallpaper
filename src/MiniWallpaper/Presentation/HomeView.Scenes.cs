using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using MiniWallpaper.Usage;

namespace MiniWallpaper.Presentation;

public partial class HomeView
{
    internal event Action<DateOnly,int?>? Detail;
    private bool expanded, parallax, visibleHome;
    private WallpaperSettings preferences = new();
    private UsageReport? current;
    private DateOnly today;
    private long lastMove;
    internal DateOnly? HistoricalDay { get; private set; }

    private void HomeSized(object sender, SizeChangedEventArgs e)
    {
        if (ChartsSection is null) return;
        var w=e.NewSize.Width;
        var h=e.NewSize.Height;
        bool full=w>=1610;
        int columns=full?4:w>=790?2:1;
        double[] ratios=full?[1.16,1,1.02,.92]:[1.32,1,0,0];
        FrameworkElement[] cards=[TrendCard,CategoryCard,ApplicationsSection,TodayTasks];
        for(int i=0;i<4;i++)
        {
            ChartsSection.ColumnDefinitions[i].Width=i<columns?new GridLength(ratios[i],GridUnitType.Star):new GridLength(0);
            Grid.SetColumn(cards[i],i%columns);
            Grid.SetRow(cards[i],i/columns);
            cards[i].Margin=new Thickness(i%columns==0?0:6,i<columns?0:11,i%columns==columns-1?0:6,0);
        }
        HomeContent.Margin=new Thickness(w<900?16:full?34:24,12,w<900?16:full?34:24,22);
        Hero.Height=Math.Clamp(h*.216,168,235);
        CurrentTime.FontSize=Math.Clamp(w*.053,48,78);
        Total.FontSize=w<900?22:full?34:27;
        OverviewTitle.Visibility=w<830?Visibility.Collapsed:Visibility.Visible;
        WeeklyTotal.Visibility=w<945?Visibility.Collapsed:Visibility.Visible;
        Trend.Height=full?182:Math.Clamp(h*.18,126,170);
        Ring.Width=Ring.Height=full?Math.Clamp(w*.083,130,180):Math.Clamp(h*.17,124,160);
        UpdateSticky();
    }

    private void HomeScrolled(object sender,ScrollChangedEventArgs e)
    {
        if (e.OriginalSource != HomeScroll) return;
        if (e.VerticalChange != 0)
        {
            Year.Scrolling();
            Tracks.Scrolling();
        }
        UpdateSticky();
    }

    private void CategoryWheel(object sender, MouseWheelEventArgs e)
    {
        // A nested ScrollViewer consumes the wheel even when it cannot move.
        // Forward only the ticks that would cross the legend's boundary.
        var legend = (ScrollViewer)sender;
        if (e.Delta == 0 || (e.Delta > 0 ? legend.VerticalOffset > 0 : legend.VerticalOffset < legend.ScrollableHeight))
            return;
        e.Handled = true;
        HomeScroll.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = Mouse.MouseWheelEvent
        });
    }

    private void UpdateSticky()
    {
        // The layout offset excludes the sticky transform itself.
        double offset = HomeScroll.DisplayedOffset - VisualTreeHelper.GetOffset(Toolbar).Y - HomeContent.Margin.Top;
        Stick.Y = Math.Max(0, offset);
        Sky.SetObscured(offset >= 0);
    }
    internal void ConfigureScene(WallpaperSettings settings,bool active,bool focused)
    {
        visibleHome=active;
        parallax=settings.HomeParallax&&InterfaceMotion.Enabled;
        preferences=settings;
        Year.SetActive(active);
        Year.Animate=settings.HomeReveal;
        if (!settings.HomeReveal || !InterfaceMotion.Enabled) Year.Stop();
        if (!parallax && Sky.Active) Sky.Move(0,0);
        Sky.Configure(active, focused && settings.HomeGlow, focused && settings.HomeParticles);
        Tracks.SetActive(active);
        if(!active){HomeScroll.StopWheel();Year.Stop();FinishMotion();return;}
        UpdateClock(DateTime.Now);
    }
    internal void UpdateClock(DateTime now)
    {
        if (!visibleHome) return;
        CurrentDate.Text=now.ToString("yyyy 年 M 月 d 日　ddd",System.Globalization.CultureInfo.GetCultureInfo("zh-CN"));
        CurrentTime.Text=now.ToString("HH:mm");
        var (time,season,label) = HomeSky.Resolve(now,preferences);
        Phase.Text=label+(preferences.HomeTime==SkyTime.Automatic?"　·　本地时间":"　·　固定光影");
        Sky.Show(time,season);
        Tracks.InvalidateVisual();
        if (current is not null && today == DateOnly.FromDateTime(now) && (HistoricalDay??today).Year==today.Year)
        {
            int length = DateTime.IsLeapYear(today.Year)?366:365;
            YearCaption.Text=$"今年 · {100d*(today.DayOfYear-1+now.TimeOfDay.TotalDays)/length:F1}%   第 {today.DayOfYear} / {length} 天";
        }
    }

    private void FollowPointer(object sender,MouseEventArgs e)
    {
        if(HomeScroll.Moving||!visibleHome||!parallax||Environment.TickCount64-lastMove<40)return;
        lastMove=Environment.TickCount64;
        var p=e.GetPosition(Hero);
        Sky.Move(p.X*2/Hero.ActualWidth-1,p.Y*2/Hero.ActualHeight-1);
    }
    private void ResetPointer(object sender,MouseEventArgs e)
    {
        if(parallax)Sky.Move(0,0);
    }
    private void ModeChanged(object sender,SelectionChangedEventArgs e)=>Year?.Mode(Mode.SelectedIndex);
    private void ReplayYear(object sender,RoutedEventArgs e)=>Year.Replay();

    internal void PickDay(DateOnly date)
    {
        if(date>DateOnly.FromDateTime(DateTime.Now))return;
        HistoricalDay=date==DateOnly.FromDateTime(DateTime.Now)?null:date;
        foreach(RadioButton button in Tabs.Children)
            button.IsChecked=HistoricalDay==null&&button.Tag?.ToString()=="1";
        ChangeRange(1);
    }

    private void ChangeRange(int days)
    {
        expanded=false;
        shownDays=days;
        StepDate.Visibility=HistoricalDay==null?Visibility.Collapsed:Visibility.Visible;
        Composition.ClearSelection();
        HomeScroll.StopWheel();
        HomeScroll.ScrollToTop();
        RangeChanged?.Invoke();
    }

    internal void ShowYear(DateOnly now,DateOnly end,HomeYear.Day[] days)
    {
        today=now;
        bool past=end.Year<now.Year;
        double progress=past?100:100d*(now.DayOfYear-1+DateTime.Now.TimeOfDay.TotalDays)/days.Length;
        YearCaption.Text=past?$"{end.Year} 年 · 100%　全年 {days.Length} 天":$"今年 · {progress:F1}%   第 {now.DayOfYear} / {days.Length} 天";
        Year.Set(now,end,Days,days);
    }

    internal void ShowTracks(UsageReport report)
    {
        current=report;
        bool average=report.Range.Days==30&&!expanded;
        TrackAction.Visibility=Days==7?Visibility.Collapsed:Visibility.Visible;
        TrackAction.Content=Days==1?"当天详情  ›":expanded?"收起明细  ⌃":"展开 30 天  ⌄";
        TrackTitle.Text=Days==1?(report.Range.FirstDay==today?"今日":$"{report.Range.FirstDay:M/d} ")+"使用轨迹":average?"平均活跃时段":"每日使用轨迹";
        Tracks.Set(report,expanded);
        Legend.Children.Clear();
        if(average)
        {
            AddKey((Brush)FindResource("DividerBrush"),"少");
            for (int i=1;i<=4;i++)
                Legend.Children.Add(new Border
                {
                    Width=13,Height=8,Margin=new Thickness(0,0,2,0),CornerRadius=new CornerRadius(2),
                    Background=(Brush)FindResource("AccentBrush"),Opacity=i/4d
                });
            Legend.Children.Add(new TextBlock {Text="多",Margin=new Thickness(4,0,0,0),Style=(Style)FindResource("SettingsHint")});
            return;
        }
        void AddKey(Brush color,string label)
        {
            Legend.Children.Add(new System.Windows.Shapes.Ellipse {Width=8,Height=8,Fill=color,Margin=new Thickness(0,0,6,0)});
            Legend.Children.Add(new TextBlock {Text=label,VerticalAlignment=VerticalAlignment.Center,FontSize=12,
                Foreground=(Brush)FindResource("SecondaryInkBrush"),Margin=new Thickness(0,0,14,0),MaxWidth=85,TextTrimming=TextTrimming.CharacterEllipsis});
        }
        foreach(var c in report.Categories.Take(5))AddKey(UsageChart.ColorFor(c.Category),c.Category?.Name??"未分类");
        AddKey((Brush)FindResource("DividerBrush"),"空闲");
    }
    private void TrackActionClicked(object sender,RoutedEventArgs e)
    {
        if(current is null)return;
        if(Days==1)Detail?.Invoke(current.Range.FirstDay,null);
        else {expanded=!expanded;ShowTracks(current);}
    }
}
