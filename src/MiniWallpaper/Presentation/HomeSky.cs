using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace MiniWallpaper.Presentation;

// Retain vector artwork between clock ticks. Only transforms move with the pointer.
public sealed partial class HomeSky : Grid
{
    private readonly Image[] layers = new Image[6];
    private int minute = -1;
    private bool moving;
    // A single stoppable source for all sustained effects. Removing an infinite
    // WPF animation from a visual alone can leave its clock ticking until GC.
    private readonly DispatcherTimer frames = new(DispatcherPriority.Background);
    private double xNow, yNow, xGoal, yGoal;
    private readonly System.Windows.Threading.DispatcherTimer resize = new(System.Windows.Threading.DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(125)
    };

    public HomeSky()
    {
        IsHitTestVisible = false;
        frames.Tick += (_,_) => StepMotion();
        for (int i = 0; i < layers.Length; i++)
        {
            var image = new Image { Stretch = Stretch.Fill, Margin = new(-9), RenderTransform = new TranslateTransform() };
            layers[i] = image;
            Children.Add(image);
        }
        Children.Add(weather);
        resize.Tick += (_,_) => { resize.Stop(); RenderScene(); };
        SizeChanged += (_, _) =>
        {
            Clip = new RectangleGeometry(new Rect(RenderSize), 15, 15);
            // Stretch the retained scene during a live drag and redraw just once at rest.
            resize.Stop();
            if (!Active) return;
            if (layers[0].Source == null) RenderScene();
            else resize.Start();
        };

    }

    internal void Update(int time)
    {
        if (minute != time) { minute = time; RenderScene(); }
        SetMotion();
    }

    internal bool Active { get; private set; }
    private bool obscured;
    internal void SetObscured(bool value)
    {
        if (obscured == value) return;
        obscured = value;
        // Retain particle shapes as the banner crosses the top edge. Deactivation
        // still releases them, along with all six scene layers.
        ScheduleFrames();
    }

    private bool glow;
    internal void Configure(bool active, bool breathe, bool particles = false)
    {
        Active = active;
        glow = breathe;
        if (animateWeather != (active && particles && InterfaceMotion.Enabled))
        {
            animateWeather = active && particles && InterfaceMotion.Enabled;
            ResetWeather();
        }
        SetMotion();
        if (!active)
        {
            resize.Stop();
            minute = -1;
            foreach (var image in layers)
            {
                image.Source = null;
                image.CacheMode = null;
            }
        }
    }

    private void SetMotion()
    {
        moving = Active && glow && InterfaceMotion.Enabled;
        if (!moving) layers[1].Opacity = 1;
        if (!Active || !InterfaceMotion.Enabled)
        {
            xNow = yNow = xGoal = yGoal = 0;
            PlaceLayers();
        }
        ScheduleFrames();
    }

    private bool Sliding => Math.Abs(xGoal-xNow)+Math.Abs(yGoal-yNow) > .003;

    private void ScheduleFrames()
    {
        if (!Active || obscured || !InterfaceMotion.Enabled || (!moving && weather.Children.Count == 0 && !Sliding))
        {
            frames.Stop();
            return;
        }
        var interval = TimeSpan.FromMilliseconds(Sliding ? 40 : weather.Children.Count > 0 ? 100 : 180);
        if (frames.Interval != interval) frames.Interval = interval;
        if (!frames.IsEnabled) frames.Start();
    }

    private void StepMotion()
    {
        double time = Environment.TickCount64 / 1000d;
        if (moving) layers[1].Opacity = .84 + .16*Math.Cos(time*Math.Tau/11);
        if (weather.Children.Count > 0) StepWeather(time);
        if (Sliding)
        {
            xNow += (xGoal-xNow)*.36;
            yNow += (yGoal-yNow)*.36;
            if (!Sliding) { xNow=xGoal; yNow=yGoal; }
            PlaceLayers();
        }
        ScheduleFrames();
    }

    internal void Move(double x, double y)
    {
        if (!Active || !InterfaceMotion.Enabled) return;
        xGoal = x; yGoal = y;
        ScheduleFrames();
    }

    private void PlaceLayers()
    {
        for (int i = 1; i <= 4; i++)
        {
            var transform = (TranslateTransform)layers[i].RenderTransform;
            double size = i switch { 1 => 4, 2 => 3, 3 => 5, _ => 8 };
            transform.X = size*xNow;
            transform.Y = size*yNow;
        }
    }

    private static readonly (double Time, uint Top, uint Mid, uint Horizon, uint Sun)[] Stops =
    [
        (0,0x090d26,0x253461,0x7477ad,0xcce4ff),(4.6,0x0e1232,0x37426d,0x8b749f,0xe8f3ff),
        (6.2,0x494981,0xb881aa,0xffbe91,0xffe4b9),(7.6,0x586ba0,0xe3a7af,0xffdeae,0xfff4d4),
        (10,0x329de9,0x8cd5ff,0xfff9df,0xfffef0),(14,0x2599ed,0x90dcff,0xfff9db,0xfffef0),
        (16.7,0x384782,0x9789bc,0xffcbac,0xfff2c1),(18.3,0x302d67,0xb96291,0xffaf69,0xfff1b5),
        (19.4,0x141a43,0x584882,0xf48881,0xffd8aa),(20.5,0x0c1237,0x304382,0x937fa3,0xfff6da),
        (22,0x090e2a,0x2a3d79,0x747dab,0xdef3ff),(24,0x090d26,0x253461,0x7477ad,0xcce4ff)
    ];
    private static Color Rgb(uint v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    private static Color Mix(Color a, Color b, double f) => Color.FromRgb(
        (byte)(a.R+(b.R-a.R)*f),(byte)(a.G+(b.G-a.G)*f),(byte)(a.B+(b.B-a.B)*f));
    private static Color Fade(Color c, double f) => Color.FromArgb((byte)(f*255),c.R,c.G,c.B);
    private static Brush Ink(Color c) => new SolidColorBrush(c);
    private static Brush Wash(params Color[] colors)
    {
        var grad = new LinearGradientBrush { StartPoint = new(0,0), EndPoint = new(0,1) };
        for (int i=0; i<colors.Length; i++) grad.GradientStops.Add(new(colors[i], (double)i/(colors.Length-1)));
        return grad;
    }

    private void RenderScene()
    {
        if (!Active || minute < 0 || ActualWidth < 2 || ActualHeight < 2) return;
        double w = ActualWidth+18, h = ActualHeight+18, t = minute/60d, lake = h*.747;
        // Scrolling, snow and parallax move the landscape without changing its
        // geometry. Cache only the three dense layers, at native resolution.
        var dpi = VisualTreeHelper.GetDpi(this);
        bool cacheLandscape = RenderCapability.Tier >= 0x20000 &&
            w * h * dpi.DpiScaleX * dpi.DpiScaleY <= 1_000_000;
        for (int i = 2; i <= 4; i++)
        {
            if (cacheLandscape) layers[i].CacheMode ??= new BitmapCache();
            else layers[i].CacheMode = null;
        }
        var bounds = new Rect(0,0,w,h);
        var r = new Random(423);
        double Next() => r.NextDouble();
        int k = Array.FindIndex(Stops, s => s.Time > t);
        var a = Stops[k-1]; var b = Stops[k];
        Color Blend(uint x, uint y) => Mix(Rgb(x),Rgb(y),(t-a.Time)/(b.Time-a.Time));
        Color top=Blend(a.Top,b.Top), mid=Blend(a.Mid,b.Mid), horizon=Blend(a.Horizon,b.Horizon),
            sun=Blend(a.Sun,b.Sun), dark=Rgb(0x0a1027);
        double day=Math.Clamp(Math.Min((t-6.65)/2.85,(18-t)/2.65),0,1);
        day=day*day*(3-2*day);
        double night=Math.Clamp(Math.Max((6.3-t)/1.5,(t-18.7)/1.6),0,1);
        double light=.29+.71*day;
        bool frost=season==SkySeason.Winter;
        if (season==SkySeason.Spring)
        {
            horizon=Mix(horizon,Rgb(0xffcbd7),light*.42);
            mid=Mix(mid,Rgb(0xb0dcff),day*.27);
        }
        if (season==SkySeason.Autumn)
        {
            mid=Mix(mid,Rgb(0xffc686),light*.48);
            horizon=Mix(horizon,Rgb(0xffd17d),light*.58);
        }
        if (frost)
        {
            mid=Mix(mid,Rgb(0xd4e6fd),light*.5);
            horizon=Mix(horizon,Rgb(0xe8f0ff),light*.68);
        }
        Color Lit(Color baseColor,uint bright) => Mix(baseColor,Rgb(bright),day);
        Color Land(Color baseColor,uint normal,uint spring,uint autumn,uint winter) => season switch
        {
            SkySeason.Spring=>Mix(baseColor,Rgb(spring),light),
            SkySeason.Autumn=>Mix(baseColor,Rgb(autumn),light),
            SkySeason.Winter=>Mix(baseColor,Rgb(winter),light),
            _=>Lit(baseColor,normal)
        };
        double cycle=(t+4.5)%24;
        bool moon=cycle<10.35;
        double u=moon?cycle/10.35:(cycle-10.35)/13.65;
        var center=new Point(w*(.254+u*.19),h*(.68-Math.Sin(u*Math.PI)*(moon?.51:.405)-day*.061));
        double radius=h*.069;
        void Draw(int index, Action<DrawingContext> paint)
        {
            var group=new DrawingGroup { ClipGeometry=new RectangleGeometry(bounds) };
            using(var dc=group.Open())
            {
                dc.DrawRectangle(Brushes.Transparent,null,bounds);
                paint(dc);
            }
            group.Freeze();
            var image = new DrawingImage(group);
            image.Freeze();
            layers[index].Source = image;
        }
        void Glow(DrawingContext dc, double size, Color c,double alpha) =>
            dc.DrawEllipse(new RadialGradientBrush(Fade(c,alpha),Fade(c,0)),null,center,size,size);

        Draw(0,dc =>
        {
            dc.DrawRectangle(Wash(top,mid,horizon),null,new Rect(0,0,w,lake+1));
            Glow(dc,h,sun,.18);
            var sky=new Random(29);
            if (night>0)
                for (int j=0;j<w*h/1600;j++)
                {
                    var point=new Point(sky.NextDouble()*w,sky.NextDouble()*h*.6);
                    double size=.26+Math.Pow(sky.NextDouble(),4);
                    dc.DrawEllipse(Ink(Fade(sun,night*(.16+sky.NextDouble()*.6))),null,point,size,size);
                }
            if (day==0) return;
            var cloud=Geometry.Parse("M0 35 Q9 31 21 31 Q27 22 35 25 Q38 13 49 15 C58 -6 80 -2 87 16 Q100 14 106 25 Q117 22 123 29 Q140 28 150 34 Q68 40 0 35 Z");
            void Cloud(double x,double y,double width,double height)
            {
                dc.PushTransform(new MatrixTransform(w*width/150,0,0,h*height/38,w*(x+(t-12)*.008),h*y));
                dc.DrawGeometry(Wash(Fade(Colors.White,.95*day),Fade(Rgb(0xd0efff),day*.72)),null,cloud);
                dc.Pop();
            }
            Cloud(-.09,.034,.29,.125);Cloud(.14,.248,.11,.062);Cloud(.36,.26,.16,.078);
            Cloud(.62,.19,.16,.12);Cloud(.73,.08,.28,.16);
        });
        Draw(1,dc =>
        {
            dc.PushOpacity(Math.Min(1,Math.Min(u,1-u)*12));
            Glow(dc,radius*7,sun,.32);Glow(dc,radius*2.6,Lit(sun,0xffefa0),.48+.34*day);
            Geometry orb=new EllipseGeometry(center,radius,radius);
            if(moon)orb=new CombinedGeometry(GeometryCombineMode.Exclude,orb,new EllipseGeometry(
                new Point(center.X+radius*.48,center.Y-radius*.33),radius*.9,radius*.9));
            dc.DrawGeometry(Ink(sun),null,orb);
            dc.Pop();
        });

        void Ridge(DrawingContext dc, double[] points,double rough,Brush fill)
        {
            var shape=new StreamGeometry();
            using(var g=shape.Open())
            {
                g.BeginFigure(new Point(0,h),true,true);
                g.LineTo(new Point(0,h*points[0]),false,false);
                void Segment(double x,double y,double end,double next,double amount)
                {
                    if(end-x<2){g.LineTo(new Point(end,next),false,false);return;}
                    double half=(x+end)/2, level=(y+next)/2+(Next()-.5)*amount;
                    Segment(x,y,half,level,amount*.58);Segment(half,level,end,next,amount*.58);
                }
                double step=w/(points.Length-1);
                for(int j=1;j<points.Length;j++) Segment((j-1)*step,h*points[j-1],j*step,h*points[j],rough*h);
                g.LineTo(new Point(w,h),false,false);
            }
            dc.DrawGeometry(fill,null,shape);
            if(frost&&rough>.065)
            {
                dc.PushClip(shape);
                dc.DrawRectangle(Wash(Fade(Colors.White,.95),Fade(Rgb(0xdcefff),.55),Fade(Colors.White,0)),null,
                    new Rect(0,h*.36,w,h*.24));
                dc.Pop();
            }
        }
        Draw(2,dc =>
        {
            Ridge(dc,[.46,.39,.58,.48,.65,.6,.67,.53,.58,.41,.53,.42,.38],.105,
                Wash(Lit(Mix(mid,dark,.28),0x69a9cf),Lit(horizon,0xc6e5e4)));
            Ridge(dc,[.56,.45,.62,.56,.63,.705,.64,.59,.47,.52,.5],.069,
                Wash(Land(Mix(mid,dark,.61),0x438eaa,0x649ca5,0xb77656,0x6e94b7),Land(Mix(horizon,dark,.4),0x9bd6d5,0xb4e0c0,0xf8cc8f,0xc8e3f9)));
            Ridge(dc,[.41,.57,.63,.68,.735,.72,.68,.55,.62,.49,.58],.036,
                Wash(Land(Mix(mid,dark,.79),0x297f86,0x65a079,0xac5040,0x527898),Land(Mix(mid,dark,.56),0x55aba3,0x9ccb86,0xe59946,0x91b2d0)));
            dc.DrawRectangle(Wash(Lit(Mix(mid,horizon,.53),0xb3eff4),Lit(Mix(top,mid,.46),0x56c5e9),Lit(dark,0x2389bc)),null,new Rect(0,lake,w,h-lake));
            var glints=new Random(15);
            // The reflection palette has only two colors and byte alpha. Share
            // equal brushes within this scene without caching old time/season data.
            var reflections = new Dictionary<Color, Brush>();
            for(int j=0;j<550;j++)
            {
                double f=glints.NextDouble(),x=j<450?glints.NextDouble()*w:center.X+(glints.NextDouble()-.5)*w*.055;
                var color = Fade(j%3==0?dark:sun,glints.NextDouble()*(1-f)*(j<450?.17:.8));
                if (!reflections.TryGetValue(color, out var reflection))
                    reflections[color] = reflection = Ink(color);
                dc.DrawRectangle(reflection,null,
                    new Rect(x,lake+f*(h-lake),glints.NextDouble()*w*(j<450?.021:.011),.8));
            }
            if(night<.7)for(int j=0;j<5;j++)
            {
                var p=new Point(center.X-68+j*9,center.Y-7+Math.Sin(j)*4);
                var pen=new Pen(Ink(Fade(dark,.61)),1);
                dc.DrawLine(pen,p+new Vector(-4,-2),p);dc.DrawLine(pen,p,p+new Vector(4,-2));
            }
        });
        for(int i=3;i<=4;i++)Draw(i,dc =>
        {
            var forest=Ink(i==3?Land(Mix(top,dark,.64),0x27836d,0x448557,0xa23e24,0x506f91):Land(dark,0x145b4d,0x22584f,0x572c2b,0x233e5e));
            double[] heights=i==3?[.47,.58,.714,.8,.864,1.02,.865,.748,.68,.58,.7]:[.64,.74,.86,.96,1.08,1.13,1.1,.966,.89,.85,.68];
            if (season is SkySeason.Winter or SkySeason.Spring or SkySeason.Autumn)
            {
                var rim=season switch {SkySeason.Winter=>Rgb(0xe4f4ff),SkySeason.Spring=>Rgb(0xffb6cb),_=>Rgb(0xe79635)};
                var baseTint=((SolidColorBrush)forest).Color;
                var cap=Mix(baseTint,rim,(i==3?.78:.48)*(.58+day*.42));
                var highlights=new Random(715+i);
                double[] crest=heights.Select(v=>v-(frost?.017:.015+highlights.NextDouble()*.052)).ToArray();
                Ridge(dc,crest,frost?.025:.088,Wash(cap,Mix(cap,baseTint,.78)));
            }
            Ridge(dc,heights,i==3?.028:.058,forest);
            var trees=new StreamGeometry{FillRule=FillRule.Nonzero};
            using(var g=trees.Open())
            for(int j=0;j<410;j++)
            {
                double x=Next(),d=Math.Abs(x-.505);
                if(d<(i==3?.11:.17))continue;
                double y=h*(i==3?1.01-.86*d:1.25-1.02*d);
                double height=h*(.015+Math.Pow(Next(),3)*d*(i==3?.31:.67));
                if (height<5) continue;
                for(int m=1;m<=5;m++)
                {
                    double half=height*m*.037, bottom=y-height+height*m/5;
                    g.BeginFigure(new Point(x*w,bottom-height*.42),true,true);
                    g.LineTo(new Point(x*w-half,bottom),false,false);
                    g.LineTo(new Point(x*w+half,bottom),false,false);
                }
            }
            if(frost)
            {
                dc.PushTransform(new TranslateTransform(0,-1.7));
                dc.DrawGeometry(Ink(Fade(Rgb(0xdaf0ff),.48+.40*day)),null,trees);
                dc.Pop();
            }
            dc.DrawGeometry(forest,null,trees);
        });
        ResetWeather();
        ScheduleFrames();
        Draw(5,dc =>
        {
            var veil=new LinearGradientBrush { StartPoint=new(0,0),EndPoint=new(1,0) };
            veil.GradientStops.Add(new(Fade(Rgb(0x0d122c),.74-day*.32),0));
            veil.GradientStops.Add(new(Fade(dark,.21),.22));
            veil.GradientStops.Add(new(Fade(dark,0),.38));
            veil.GradientStops.Add(new(Fade(Rgb(0x101426),.80),.54));
            veil.GradientStops.Add(new(Fade(Rgb(0x101322),.93),1));
            dc.DrawRectangle(veil,null,bounds);
        });
    }
}
