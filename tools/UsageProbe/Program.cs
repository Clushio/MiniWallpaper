using MiniWallpaper.Usage;
using MiniWallpaper.UsageProbe;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--self-test"])
            {
                UsageChecks.Run();
                StorageChecks.RunAsync().GetAwaiter().GetResult();
                return 0;
            }

            var timeline = new UsageTimeline();
            if (args is ["--check-windows"])
            {
                using var probe = new WindowsUsageProbe(timeline);
                Check(probe.InputClockAvailable, "Windows input-idle clock");
                Check(probe.VerifyProcessLookup(), "Win32 window-to-process identity");
                Check(probe.VerifyNotifications(), "session lock and power message handling");
                return 0;
            }

            if (args is ["--sample", var count] && int.TryParse(count, out var seconds) && seconds is >= 1 and <= 300)
            {
                Console.WriteLine("Sampling foreground applications in memory. Only app names and totals are printed.");
                using var probe = new WindowsUsageProbe(timeline);
                probe.Record(TimeSpan.FromSeconds(seconds));
                foreach (var app in timeline.Spans.GroupBy(span => span.Application)
                    .OrderByDescending(app => app.Sum(span => span.Duration.TotalSeconds)))
                {
                    Console.WriteLine($"{app.Key,-24} {app.Sum(span => span.Duration.TotalSeconds):F1}s");
                }
                Console.WriteLine($"Active total: {timeline.Spans.Sum(span => span.Duration.TotalSeconds):F1}s");
                return 0;
            }

            Console.WriteLine("UsageProbe --self-test | --check-windows | --sample <seconds, 1–300>");
            return args.Length == 0 ? 0 : 2;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    internal static void Check(bool condition, string scenario)
    {
        if (!condition)
            throw new InvalidOperationException($"FAIL {scenario}");
        Console.WriteLine($"PASS {scenario}");
    }
}
