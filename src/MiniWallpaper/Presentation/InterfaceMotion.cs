using System.Windows;
using System.Windows.Media.Animation;

namespace MiniWallpaper.Presentation;

internal static class InterfaceMotion
{
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    internal static bool Reduced { get; set; }
    internal static bool Enabled => !Reduced && SystemParameters.ClientAreaAnimation;

    static InterfaceMotion() => EaseOut.Freeze();

    internal static AnimationTimeline Ease(double from, double to, int milliseconds, int delay = 0)
    {
        if (delay == 0)
            return new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(milliseconds))
            {
                EasingFunction = EaseOut, FillBehavior = FillBehavior.Stop,
            };
        return new DoubleAnimationUsingKeyFrames
        {
            FillBehavior = FillBehavior.Stop,
            KeyFrames =
            {
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)),
                new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay))),
                new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(delay + milliseconds)), EaseOut),
            },
        };
    }
}
