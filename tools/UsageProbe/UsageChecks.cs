using MiniWallpaper.Usage;
namespace MiniWallpaper.UsageProbe;

internal static class UsageChecks
{
    private static readonly DateTimeOffset TestStart = new(2026, 1, 20, 15, 59, 56, TimeSpan.Zero);

    internal static void Run()
    {
        var switchApps = new UsageTimeline();
        Observe(switchApps, 0, "editor");
        Observe(switchApps, 1, "editor");
        Observe(switchApps, 2, "game");
        Observe(switchApps, 3, "game");
        Observe(switchApps, 4, null);
        Observe(switchApps, 5, "browser");
        switchApps.Interrupt(At(6));
        Program.Check(switchApps.Spans.Select(span => (span.Application, span.Duration.TotalSeconds))
            .SequenceEqual(new[] { ("editor", 2d), ("game", 2d), ("browser", 1d) }),
            "foreground switches, coalescing, full-screen game and desktop exclusion");

        var idle = new UsageTimeline();
        Observe(idle, 0, "reader", 179.5);
        Observe(idle, 1, "reader", 180.5);
        Observe(idle, 2, "reader", 181.5);
        Observe(idle, 3, "reader");
        idle.Interrupt(At(4));
        Program.Check(idle.Spans.Select(span => span.Duration.TotalSeconds).SequenceEqual(new[] { 0.5, 1 }),
            "idle threshold is clipped between samples and input restarts recording");

        var interrupted = new UsageTimeline();
        Observe(interrupted, 0, "browser");
        interrupted.Interrupt(At(0.5));
        Observe(interrupted, 1, null);
        Observe(interrupted, 300, "browser");
        interrupted.Interrupt(At(301));
        Program.Check(interrupted.Spans.Select(span => span.Duration.TotalSeconds).SequenceEqual(new[] { 0.5, 1 }),
            "lock or manual pause ends the segment and leaves the gap uncounted");

        var sleep = new UsageTimeline();
        Observe(sleep, 0, "reader");
        Observe(sleep, 1, "reader");
        Observe(sleep, 600, "reader");
        sleep.Interrupt(At(601));
        Program.Check(sleep.Spans.Select(span => span.Duration.TotalSeconds).SequenceEqual(new[] { 1d, 1d }),
            "unobserved sleep or stalled sampling does not add time");

        var wallClock = new UsageTimeline();
        Observe(wallClock, 0, "reader");
        Observe(wallClock, 1, "reader");
        Observe(wallClock, 2, "reader", wallShift: 3600);
        Observe(wallClock, 3, "reader", wallShift: 3600);
        Observe(wallClock, 4, "reader", wallShift: -3600);
        wallClock.Interrupt(At(5, -3600));
        Program.Check(wallClock.Spans.Select(span => span.Duration.TotalSeconds).SequenceEqual(new[] { 1d, 1d, 1d }),
            "forward and backward wall-clock changes leave no artificial duration");

        var unknown = new UsageTimeline();
        unknown.Observe(At(0), "reader", null);
        Observe(unknown, 1, null);
        unknown.Interrupt(At(2));
        Program.Check(unknown.Spans.Count == 0, "unknown idle or foreground is excluded");

        var shanghai = TimeZoneInfo.CreateCustomTimeZone("UTC+08", TimeSpan.FromHours(8), "UTC+08", "UTC+08");
        var byHour = UsageTimeline.SplitByLocalHour(new UsageSpan("reader", TestStart, TestStart.AddSeconds(10)), shanghai).ToArray();
        Program.Check(byHour.SequenceEqual(new[]
        {
            new HourUsage(new DateOnly(2026, 1, 20), 23, TimeSpan.FromSeconds(4)),
            new HourUsage(new DateOnly(2026, 1, 21), 0, TimeSpan.FromSeconds(6)),
        }), "local midnight splits the app duration between two days");

        var beforeTwo = new DateTimeOffset(2026, 1, 21, 5, 50, 0, TimeSpan.Zero);
        var ordinaryHour = UsageTimeline.SplitByLocalHour(
            new UsageSpan("reader", beforeTwo, beforeTwo.AddMinutes(30)), shanghai).ToArray();
        Program.Check(ordinaryHour.SequenceEqual(new[]
        {
            new HourUsage(new DateOnly(2026, 1, 21), 13, TimeSpan.FromMinutes(10)),
            new HourUsage(new DateOnly(2026, 1, 21), 14, TimeSpan.FromMinutes(20)),
        }), "13:50–14:20 is credited as 10 minutes plus 20 minutes");
    }

    private static UsageClock At(double time, double wallShift = 0) =>
        new(TestStart.AddSeconds(time + wallShift), TimeSpan.FromSeconds(time));

    private static void Observe(UsageTimeline timeline, double time, string? app, double idle = 0, double wallShift = 0) =>
        timeline.Observe(At(time, wallShift), app, TimeSpan.FromSeconds(idle));
}
