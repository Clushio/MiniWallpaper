using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const int HotkeyMessage = 0x0312;
    private const int UsageHotkeyId = 0x4D57;
    private const uint UsageHotkeyModifiers = 0x4003; // Ctrl, Alt, no repeat.
    private const uint UsageHotkeyKey = 0x50; // P.
    private const string UsageHotkeyLabel = "Ctrl + Alt + P";
    private bool usageHotkeyRegistered;
    private UsageRecordingWindow? displayedSchedule;
    private PrivacyApp[] displayedPrivacyApps = [];

    private sealed record PrivacyApp(string Key, string Name, bool Excluded)
    {
        public string Label => Excluded ? $"{Name}（已排除）" : Name;
    }

    private void UpdatePrivacyControls()
    {
        var preferences = usage.Preferences;
        TemporaryPrivacy.IsChecked = usage.PrivacyMode;
        UsageHotkey.IsChecked = preferences.HotkeyEnabled;
        TemporaryPrivacy.IsEnabled = UsageHotkey.IsEnabled = SaveScheduleButton.IsEnabled =
            BrowseExcludedApplicationButton.IsEnabled = !usage.Busy;
        ClearScheduleButton.IsEnabled = !usage.Busy && preferences.Schedule is not null;
        if (displayedSchedule != preferences.Schedule)
        {
            displayedSchedule = preferences.Schedule;
            if (displayedSchedule is { } schedule)
            {
                ScheduleStart.Text = FormatLocalTime(schedule.Start);
                ScheduleEnd.Text = FormatLocalTime(schedule.End);
            }
        }
        ScheduleStatus.Text = preferences.Schedule is { } window
            ? $"记录时段 {FormatLocalTime(window.Start)}–{FormatLocalTime(window.End)}" : "全天记录";
        UpdatePrivacyApplications();
        UpdateUsageHotkey();
    }

    private void UpdatePrivacyApplications()
    {
        var apps = usage.Apps.OrderByDescending(app => app.Excluded).ThenBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(app => new PrivacyApp(app.Key, app.Name, app.Excluded)).ToArray();
        if (!displayedPrivacyApps.SequenceEqual(apps))
        {
            var selected = PrivacyApps.SelectedValue as string;
            PrivacyApps.ItemsSource = displayedPrivacyApps = apps;
            PrivacyApps.SelectedValue = selected;
        }
        UpdateExclusionButton();
    }

    private void UpdateExclusionButton()
    {
        var selection = PrivacyApps.SelectedItem as PrivacyApp;
        ExcludeApplicationButton.IsEnabled = !usage.Busy && selection is not null;
        ExcludeApplicationButton.Content = selection?.Excluded == true ? "恢复统计" : "排除统计";
    }

    private void PrivacyAppChanged(object sender, SelectionChangedEventArgs e)
    {
        if (usageUiReady)
            UpdateExclusionButton();
    }

    private async void ToggleAppExclusion(object sender, RoutedEventArgs e)
    {
        if (PrivacyApps.SelectedItem is PrivacyApp selection && usage.Apps.FirstOrDefault(app => app.Key == selection.Key) is { } app)
            await usage.SetAppExclusionAsync(app, !app.Excluded);
    }

    private async void BrowseExcludedApplication(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "选择要排除的桌面程序", Filter = "Windows 程序|*.exe", CheckFileExists = true };
        if (picker.ShowDialog(settingsWindow ?? (Window)this) != true)
            return;
        var selected = WindowsUsageSource.ApplicationFromImage(picker.FileName);
        await usage.SetAppExclusionAsync(usage.Apps.FirstOrDefault(app => app.Key == selected.Key) ?? selected, true);
        PrivacyApps.SelectedValue = usage.ResolveKey(selected);
    }

    private async void ChangeTemporaryPrivacy(object sender, RoutedEventArgs e) =>
        await usage.SetPrivacyModeAsync(TemporaryPrivacy.IsChecked == true);

    private async void ChangeUsageHotkey(object sender, RoutedEventArgs e) =>
        await usage.SetRecordingControlsAsync(UsageHotkey.IsChecked == true, usage.Preferences.Schedule);

    private async void SaveSchedule(object sender, RoutedEventArgs e)
    {
        if (!TimeOnly.TryParseExact(ScheduleStart.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            || !TimeOnly.TryParseExact(ScheduleEnd.Text.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var end)
            || start == end)
        {
            ScheduleStatus.Text = "请输入不同的开始和结束时间，例如 09:00 和 18:00。";
            return;
        }
        await usage.SetRecordingControlsAsync(usage.Preferences.HotkeyEnabled, new(start.Hour * 60 + start.Minute, end.Hour * 60 + end.Minute));
    }

    private async void ClearSchedule(object sender, RoutedEventArgs e) =>
        await usage.SetRecordingControlsAsync(usage.Preferences.HotkeyEnabled, null);

    private static string FormatLocalTime(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    private void UpdateUsageHotkey()
    {
        if (mainWindowSource is null)
            return;
        var notice = UsageHotkeyLabel;
        if (usage.Preferences.HotkeyEnabled && !usageHotkeyRegistered)
        {
            usageHotkeyRegistered = RegisterHotKey(mainWindowSource.Handle, UsageHotkeyId, UsageHotkeyModifiers, UsageHotkeyKey);
            if (!usageHotkeyRegistered)
                notice += Marshal.GetLastWin32Error() == 1409 ? " 已被其他程序使用。" : " 暂时无法注册为全局快捷键。";
        }
        else if (!usage.Preferences.HotkeyEnabled && usageHotkeyRegistered)
        {
            _ = UnregisterHotKey(mainWindowSource.Handle, UsageHotkeyId);
            usageHotkeyRegistered = false;
        }
        UsageHotkeyStatus.Text = notice;
    }

    private async void HandleUsageHotkey()
    {
        if (usage.PrivacyMode || usage.Preferences.Recording != RecordingPreference.Off)
            await ToggleUsageRecordingAsync();
    }

    private Task ToggleUsageRecordingAsync() => usage.PrivacyMode && usage.Error is null
        ? usage.SetPrivacyModeAsync(false) : usage.ToggleAsync();

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
