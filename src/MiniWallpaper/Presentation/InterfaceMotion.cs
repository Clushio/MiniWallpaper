using System.Windows;
using System.Windows.Media.Animation;

namespace MiniWallpaper.Presentation;

internal enum InterfaceMotionMode { FollowWindows, On, Off }

internal static class InterfaceMotion
{
    private static readonly CubicEase EaseOut = new() { EasingMode = EasingMode.EaseOut };
    private static readonly QuadraticEase DataEaseOut = new() { EasingMode = EasingMode.EaseOut };
    internal static InterfaceMotionMode Mode { get; set; }
    internal static bool Enabled => Mode switch
    {
        InterfaceMotionMode.On => true,
        InterfaceMotionMode.Off => false,
        _ => SystemParameters.ClientAreaAnimation,
    };

    static InterfaceMotion()
    {
        EaseOut.Freeze();
        DataEaseOut.Freeze();
    }

    internal static DoubleAnimation Reveal(double from, int milliseconds) =>
        new(from, 1, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = DataEaseOut, FillBehavior = FillBehavior.Stop,
        };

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
