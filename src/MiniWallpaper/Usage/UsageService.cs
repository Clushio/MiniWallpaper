using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;

namespace MiniWallpaper.Usage;

internal sealed partial class UsageService
{
    private static readonly TimeSpan SaveInterval = TimeSpan.FromSeconds(30);
    private readonly UsageStore store;
    private readonly WindowsUsageSource source = new();
    private readonly UsageTimeline timeline = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly DispatcherTimer sampler = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, UsageApp> apps = new(StringComparer.Ordinal);
    private readonly Dictionary<string, UsageApp[]> appAliases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> reportKeys = new(StringComparer.Ordinal);
    private readonly List<UsageSpan> pending = [];
    private readonly List<UsageCategory> categories = [];
    private Task? activeWrite;
    private Task? activeChange;
    private TimeSpan nextSave;
    private bool initialized;
    private bool locked;
    private bool suspended;
    private bool waitingForInput;
    private uint? inputBeforeResume;
    private bool shuttingDown;
    private bool outsideSchedule;

    internal UsageService(UsageStore store)
    {
        this.store = store;
        sampler.Tick += SampleTick;
    }

    internal event Action? Changed;
    internal event Action<string, string>? AppUsed;
    internal UsagePreferences Preferences { get; private set; } = new();
    internal IReadOnlyCollection<UsageApp> Apps => apps.Values;
    internal IReadOnlyList<UsageCategory> Categories => categories;
    internal bool Busy { get; private set; }
    internal string? Error { get; private set; }
    internal string DataPath => store.PathOnDisk;
    internal bool IsSampling => sampler.IsEnabled;
    internal bool IsRecording => sampler.IsEnabled && !waitingForInput && !outsideSchedule;
    internal bool PrivacyMode { get; private set; }
    internal string State => Error is not null ? "记录出错" : Preferences.Recording switch
    {
        _ when PrivacyMode => "隐私模式",
        RecordingPreference.Off => "尚未记录",
        RecordingPreference.Paused => "已暂停",
        _ when locked => "锁屏暂停",
        _ when suspended => "睡眠暂停",
        _ when outsideSchedule => "等待记录时段",
        _ when waitingForInput => "等待活动",
        _ => "记录中",
    };

    internal async Task InitializeAsync()
    {
        await ChangeAsync(LoadCatalogAsync);
    }

    private async Task LoadCatalogAsync()
    {
        if (initialized)
            return;
        var catalog = await store.LoadAsync();
        Preferences = catalog.Preferences;
        categories.AddRange(catalog.Categories);
        foreach (var app in catalog.Apps) originals[app.Key] = app;
        foreach (var link in catalog.Links) links[link.Source] = link;
        RebuildFamilies();
        locked = WindowsUsageSource.IsSessionLocked();
        initialized = true;
    }

    internal Task ToggleAsync() => ChangeAsync(async () =>
    {
        var retrying = Error is not null;
        await LoadCatalogAsync();
        var enable = retrying || Preferences.Recording != RecordingPreference.Enabled;
        if (!enable)
        {
            sampler.Stop();
            Interrupt();
            await FlushAsync();
        }
        var updated = Preferences with { Recording = enable ? RecordingPreference.Enabled : RecordingPreference.Paused };
        await store.SavePreferencesAsync(updated);
        Preferences = updated;
        Error = null;
        UpdateSampler();
    });

    internal Task SetIdleAsync(int minutes) => ChangeAsync(async () =>
    {
        var updated = Preferences with { IdleMinutes = minutes };
        await store.SavePreferencesAsync(updated);
        Preferences = updated;
    });

    internal Task SetPrivacyModeAsync(bool active) => ChangeAsync(async () =>
    {
        if (PrivacyMode == active)
            return;
        PrivacyMode = active;
        if (active)
        {
            sampler.Stop();
            Interrupt();
            await FlushAsync();
        }
    });

    internal Task SetRecordingControlsAsync(bool hotkey, UsageRecordingWindow? schedule) => ChangeAsync(async () =>
    {
        if (schedule != Preferences.Schedule)
        {
            sampler.Stop();
            Interrupt();
            await FlushAsync();
        }
        var updated = Preferences with { HotkeyEnabled = hotkey, Schedule = schedule };
        await store.SavePreferencesAsync(updated);
        Preferences = updated;
    });

    internal Task SetAppExclusionAsync(UsageApp app, bool excluded) => ChangeAsync(async () =>
    {
        sampler.Stop();
        Interrupt();
        app = apps.GetValueOrDefault(ResolveKey(app)) ?? app;
        await store.SaveAppExclusionAsync(StoredFamily(app), excluded);
        UpdateOriginals(app, item => item with { Excluded = excluded });
        RebuildFamilies();
    });

    internal Task SaveCategoryAsync(UsageCategory category) => ChangeAsync(async () =>
    {
        await store.SaveCategoryAsync(category);
        var index = categories.FindIndex(existing => existing.Id == category.Id);
        if (index >= 0)
            categories[index] = category;
        else
            categories.Add(category);
    });

    internal Task DeleteCategoryAsync(string id) => ChangeAsync(async () =>
    {
        await store.DeleteCategoryAsync(id);
        categories.RemoveAll(category => category.Id == id);
        foreach (var original in originals.Values.Where(a => a.CategoryId == id).ToArray())
            originals[original.Key] = original with { CategoryId = null };
        RebuildFamilies();
    });

    internal Task AssignCategoryAsync(UsageApp[] selected, string? categoryId) => ChangeAsync(async () =>
    {
        await store.AssignCategoryAsync(selected.SelectMany(StoredFamily).ToArray(), categoryId);
        foreach (var app in selected)
            UpdateOriginals(app, item => item with { CategoryId = categoryId });
        RebuildFamilies();
    });

    internal Task SetAppIdleAsync(UsageApp app, int? idleMinutes) => ChangeAsync(async () =>
    {
        await store.SaveAppIdleAsync(StoredFamily(app), idleMinutes);
        UpdateOriginals(app, item => item with { IdleMinutes = idleMinutes });
        RebuildFamilies();
    });

    private UsageApp[] StoredFamily(UsageApp app) => appAliases.TryGetValue(app.Key, out var aliases) ? [app, .. aliases] : [app];

    internal Task ClearAsync() => ChangeAsync(async () =>
    {
        sampler.Stop();
        Interrupt();
        if (activeWrite is { IsCompleted: false })
            await activeWrite;
        await store.ClearAsync();
        pending.Clear();
        UpdateSampler();
    });

    internal void SetLocked(bool value)
    {
        if (locked == value)
            return;
        locked = value;
        OnSessionChanged();
    }

    internal void SetSuspended(bool value)
    {
        if (suspended == value)
            return;
        suspended = value;
        OnSessionChanged();
    }

    private async void OnSessionChanged()
    {
        if (locked || suspended)
        {
            sampler.Stop();
            Interrupt();
            waitingForInput = true;
            if (!shuttingDown)
                await CheckpointAsync();
        }
        else
        {
            inputBeforeResume = WindowsUsageSource.ReadInput()?.Tick;
            waitingForInput = true;
            UpdateSampler();
        }
        Changed?.Invoke();
    }

    internal Task<UsageReport> ReadReportAsync(int days, DateTimeOffset now, TimeZoneInfo zone) =>
        ReadReportAsync(UsageRange.Current(days, now, zone));

    internal async Task<UsageReport> ReadReportAsync(UsageRange range) => (await ReadReportsAsync(range))[0];

    internal async Task<UsageReport[]> ReadReportsAsync(params UsageRange[] ranges)
    {
        var live = pending.Concat(timeline.Spans).ToArray();
        var known = new Dictionary<string, UsageApp>(apps, StringComparer.Ordinal);
        var identities = new Dictionary<string, string>(reportKeys, StringComparer.Ordinal);
        var groups = categories.ToArray();
        var stored = await store.ReadSpansAsync(ranges).ConfigureAwait(false);
        return await Task.Run(() => ranges.Select(range => UsageReport.Build(range, stored, live, known, groups, identities)).ToArray())
            .ConfigureAwait(false);
    }

    internal async Task<IReadOnlyList<UsageDayRow>> ReadExportAsync(ExportRange? selected, TimeZoneInfo zone)
    {
        if (selected is not null)
            return (await ReadReportAsync(selected.Usage(zone))).Days;
        var live = pending.Concat(timeline.Spans).ToArray();
        var known = new Dictionary<string, UsageApp>(apps, StringComparer.Ordinal);
        var aliases = new Dictionary<string, string>(reportKeys, StringComparer.Ordinal);
        var groups = categories.ToArray();
        var everything = new UsageRange(DateOnly.MinValue, 1, zone, DateTimeOffset.MaxValue, DateTimeOffset.MinValue);
        var stored = await store.ReadSpansAsync(everything).ConfigureAwait(false);
        return await Task.Run(() => DataExport.AllUsage(stored, live, known, groups, aliases, zone)).ConfigureAwait(false);
    }

    internal async Task<DateTimeOffset?> ReadLastActiveAsync(UsageApp app)
    {
        if (app.Excluded)
            return null;
        var live = pending.Concat(timeline.Spans).Where(span => reportKeys.GetValueOrDefault(span.Application, span.Application) == app.Key)
            .Select(span => (DateTimeOffset?)span.EndUtc).Max();
        var saved = await store.ReadLastActiveAsync(StoredFamily(app).Select(item => item.Key).ToArray()).ConfigureAwait(false);
        return live is null || saved > live ? saved : live;
    }

    internal async Task ShutdownAsync()
    {
        shuttingDown = true;
        sampler.Stop();
        Interrupt();
        if (activeChange is { IsCompleted: false })
            await activeChange;
        await CheckpointAsync();
    }

    private void UpdateSampler()
    {
        if (!initialized || Busy || shuttingDown || locked || suspended || PrivacyMode || Error is not null
            || Preferences.Recording != RecordingPreference.Enabled)
            return;
        if (!sampler.IsEnabled)
        {
            nextSave = clock.Elapsed + SaveInterval;
            Sample();
            sampler.Start();
        }
    }

    private async void SampleTick(object? sender, EventArgs e)
    {
        Sample();
        if (clock.Elapsed < nextSave)
            return;
        nextSave = clock.Elapsed + SaveInterval;
        await CheckpointAsync();
    }

    private UsageClock Now() => new(DateTimeOffset.UtcNow, clock.Elapsed);

    private void Sample()
    {
        var instant = Now();
        var outside = Preferences.Schedule is { } schedule && !schedule.Contains(instant.Utc.LocalDateTime);
        if (outside != outsideSchedule)
        {
            outsideSchedule = outside;
            Changed?.Invoke();
        }
        if (outside)
        {
            timeline.Discontinue();
            return;
        }
        if (WindowsUsageSource.ReadInput() is not { } input)
        {
            timeline.Interrupt(instant);
            return;
        }

        if (waitingForInput && input.Tick == inputBeforeResume)
            return;
        if (waitingForInput)
        {
            waitingForInput = false;
            Changed?.Invoke();
        }

        var original = source.ReadForeground();
        string? sampleKey = null;
        var idleLimit = TimeSpan.FromMinutes(Preferences.IdleMinutes);
        if (original is not null)
        {
            string key = ResolveKey(original);
            var app = apps.GetValueOrDefault(key);
            idleLimit = TimeSpan.FromMinutes(app?.IdleMinutes ?? Preferences.IdleMinutes);
            if (app?.Excluded != true && input.Idle < idleLimit)
            {
                sampleKey = original.Key;
                if (!originals.ContainsKey(original.Key))
                {
                    originals.Add(original.Key, original);
                    if (key == original.Key && !apps.ContainsKey(key))
                    {
                        // A new independent app does not invalidate the rest of the catalog.
                        apps[key] = UsageAppIdentity.Normalize(original);
                        reportKeys[key] = key;
                    }
                    else
                    {
                        RebuildFamilies();
                        key = ResolveKey(original);
                    }
                }
                if (source.ActualImagePath is { } actual)
                {
                    if (key == original.Key)
                    {
                        AppUsed?.Invoke(key, actual);
                        QueueRecognition(original.Key, actual, source.ForegroundProcess);
                    }
                    else if (UsageAppIdentity.KeyFor(original.Key) == key && source.ForegroundImagePath is { } path)
                    {
                        AppUsed?.Invoke(key, path);
                        // Weixin and versioned MobaXterm executables are also valid main
                        // programs when matching a previously unknown helper.
                        if (path == actual) QueueRecognition(key, actual, source.ForegroundProcess);
                    }
                }
            }
        }
        timeline.Observe(instant, sampleKey, input.Idle, idleLimit);
    }

    private void Interrupt() => timeline.Interrupt(Now());

    internal Task FlushForBackupAsync() => FlushAsync();

    private async Task FlushAsync()
    {
        pending.AddRange(timeline.Drain());
        while (pending.Count > 0)
        {
            if (activeWrite is not { IsCompleted: false })
                activeWrite = WriteBatchAsync();
            await activeWrite;
        }
    }

    private async Task WriteBatchAsync()
    {
        var batch = pending.ToArray();
        var includedApps = batch.Select(span => span.Application).Distinct().Select(key => originals[key]).ToArray();
        await store.SaveUsageAsync(batch, includedApps);
        pending.RemoveRange(0, batch.Length);
    }

    private async Task CheckpointAsync()
    {
        try { await FlushAsync(); }
        catch (Exception error) when (IsStorageError(error)) { PauseForError(error); }
    }

    private Task ChangeAsync(Func<Task> change)
    {
        if (Busy || shuttingDown)
            return Task.CompletedTask;
        return activeChange = ApplyChangeAsync(change);
    }

    private async Task ApplyChangeAsync(Func<Task> change)
    {
        Busy = true;
        Changed?.Invoke();
        try { await change(); }
        catch (Exception error) when (IsStorageError(error)) { PauseForError(error); }
        finally
        {
            Busy = false;
            UpdateSampler();
            Changed?.Invoke();
        }
    }

    private void PauseForError(Exception error)
    {
        sampler.Stop();
        Interrupt();
        Error = error is InvalidDataException ? error.Message : "无法保存使用记录，请检查本地磁盘或文件权限。";
        Changed?.Invoke();
    }

    internal static bool IsStorageError(Exception error) =>
        error is SqliteException or IOException or UnauthorizedAccessException or InvalidDataException;
}
