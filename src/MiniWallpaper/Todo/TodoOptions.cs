namespace MiniWallpaper.Todo;

internal sealed record TodoOptions
{
    internal static readonly int[] ReminderOffsets = [-1, 5, 10, 15, 30];
    internal static readonly int[] SnoozeMinutes = [5, 10, 15, 30];
    internal static readonly int[] Durations = [30, 45, 60, 90];
    internal static readonly int[] Intervals = [15, 30, 60];

    public bool RemindersEnabled { get; init; } = true;
    public int DefaultReminder { get; init; } = 10;
    public bool QuietEnabled { get; init; }
    public int QuietStart { get; init; } = 22 * 60;
    public int QuietEnd { get; init; } = 8 * 60;
    public bool QuickAddEnabled { get; init; } = true;
    public uint QuickAddModifiers { get; init; } = 3;
    public uint QuickAddKey { get; init; } = 0x4E;
    public int DefaultDuration { get; init; } = 30;
    public int GridInterval { get; init; } = 15;
    public DayOfWeek FirstDay { get; init; } = DayOfWeek.Monday;
    public TodoSort Sort { get; init; }
    public bool ShowCompleted { get; init; }

    internal bool IsQuiet(DateTime local)
    {
        var minute = local.Hour * 60 + local.Minute;
        return QuietEnabled && (QuietStart < QuietEnd ? minute >= QuietStart && minute < QuietEnd
            : minute >= QuietStart || minute < QuietEnd);
    }

    internal TodoOptions Validated()
    {
        var quietValid = QuietStart is >= 0 and < 1440 && QuietEnd is >= 0 and < 1440 && QuietStart != QuietEnd;
        var keyValid = QuickAddModifiers is > 0 and < 16 && IsShortcutKey(QuickAddKey);
        return this with
        {
            DefaultReminder = ReminderOffsets.Contains(DefaultReminder) ? DefaultReminder : 10,
            QuietEnabled = QuietEnabled && quietValid,
            QuietStart = quietValid ? QuietStart : 22 * 60,
            QuietEnd = quietValid ? QuietEnd : 8 * 60,
            QuickAddModifiers = keyValid ? QuickAddModifiers : 3,
            QuickAddKey = keyValid ? QuickAddKey : 0x4E,
            Sort = Enum.IsDefined(Sort) ? Sort : TodoSort.Default,
            DefaultDuration = Durations.Contains(DefaultDuration) ? DefaultDuration : 30,
            GridInterval = Intervals.Contains(GridInterval) ? GridInterval : 15,
            FirstDay = Enum.IsDefined(FirstDay) ? FirstDay : DayOfWeek.Monday,
        };
    }

    internal static bool IsShortcutKey(uint key) => key is >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x7B;
}
