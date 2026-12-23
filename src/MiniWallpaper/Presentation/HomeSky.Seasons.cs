using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace MiniWallpaper.Presentation;

public sealed partial class HomeSky
{
    private SkySeason season;
    private bool animateWeather;
    private readonly Canvas weather = new() { ClipToBounds=true };

    internal static (int Time,SkySeason Season,string Label) Resolve(DateTime now, WallpaperSettings settings)
    {
        var selected=settings.HomeSeason==SkySeason.Automatic ? now.Month switch
        {
            >=3 and <=5 => SkySeason.Spring,
            >=6 and <=8 => SkySeason.Summer,
            >=9 and <=11 => SkySeason.Autumn,
            _ => SkySeason.Winter
        } : settings.HomeSeason;
        var time=settings.HomeTime switch
        {
            SkyTime.Dawn=>393, SkyTime.Day=>762, SkyTime.Dusk=>1090, SkyTime.Night=>1332,
            _=>now.Hour*60+now.Minute
        };
        var name=selected switch
        {
            SkySeason.Spring=>"春日 · ", SkySeason.Summer=>"盛夏 · ",
            SkySeason.Autumn=>"金秋 · ", SkySeason.Winter=>"冬日 · ", _=>""
        };
        return (time,selected,name+(time switch { <300 or >=1176=>"深夜", <540=>"清晨", <990=>"白昼", _=>"黄昏" }));
    }

    internal void Show(int time,SkySeason next)
    {
        if(season!=next){season=next;minute=-1;}
        Update(time);
    }

    private sealed record Particle(TranslateTransform Transform, double Initial, double Speed, double Base, double Drift);
    private readonly List<Particle> particles = [];

    private void ResetWeather()
    {
        particles.Clear();
        weather.Children.Clear();
        if(!animateWeather||minute<0||ActualHeight<1||season is SkySeason.Classic or SkySeason.Automatic)return;
        var rng=new Random(247);
        bool snow=season==SkySeason.Winter, summer=season==SkySeason.Summer;
        var glyph=season switch
        {
            SkySeason.Spring=>Geometry.Parse("M0,2 Q2,-1 5,1 Q5,5 0,2Z"),
            SkySeason.Autumn=>Geometry.Parse("M0,0 Q6,0 7,4 Q2,6 0,0Z"),
            _=>(Geometry)new EllipseGeometry(new Point(2,2),1.75,1.75)
        };
        glyph.Freeze();
        var pigment=Ink(season switch
        {
            SkySeason.Spring=>Rgb(0xffb4ce), SkySeason.Autumn=>Rgb(0xffad4a),
            SkySeason.Summer=>Rgb(0xfff9af), _=>Colors.White
        });
        pigment.Freeze();
        int count=ActualWidth<600?7:snow?19:12;
        for(int j=0;j<count;j++)
        {
            double x=(.012+rng.NextDouble()*.45)*ActualWidth;
            double size=(snow?3:summer?4:8)*(.5+rng.NextDouble()*.65);
            var shift=new TranslateTransform();
            var shape=new Path { Data=glyph, Fill=pigment, Stretch=Stretch.Fill, Width=size, Height=size*(snow||summer?1:.7),
                RenderTransform=shift,Opacity=.3+rng.NextDouble()*.56 };
            Canvas.SetLeft(shape,x);
            weather.Children.Add(shape);
            particles.Add(new Particle(shift, rng.NextDouble(), 1/(9+rng.NextDouble()*11),
                summer ? ActualHeight*(.65+rng.NextDouble()*.29) : 0, 6+rng.NextDouble()*13));
        }
        StepWeather(Environment.TickCount64/1000d);
    }

    private void StepWeather(double time)
    {
        foreach (var p in particles)
        {
            double phase = (time*p.Speed+p.Initial)%1;
            p.Transform.X = Math.Sin(phase*Math.Tau*2)*p.Drift;
            p.Transform.Y = season==SkySeason.Summer
                ? p.Base+Math.Sin(phase*Math.Tau*3)*6
                : phase*(ActualHeight+24)-12;
        }
    }
}
