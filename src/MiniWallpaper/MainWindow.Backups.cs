using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using MiniWallpaper.Presentation;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private readonly UsageStore data;
    private readonly WallpaperLibrary? libraryOverride;
    private readonly DispatcherTimer backupTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(30) };
    private bool backingUp;

    private void ConfigureBackups()
    {
        data.BackupDirectory = settings.Backup.Directory;
        BackupPath.Text = data.Backups;
        backupTimer.Tick += async (_, _) => await SaveBackupAsync(true);
        backupTimer.Start();
    }

    private void ChooseBackupDirectory(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择备份位置", InitialDirectory = data.Backups };
        if (picker.ShowDialog(settingsWindow) != true)
            return;
        data.BackupDirectory = picker.FolderName;
        BackupPath.Text = data.Backups;
        ChangeSettings(settings with { Backup = settings.Backup with { Directory = picker.FolderName } });
        UsageDataStatus.Text = settingsDirty ? "无法保存备份位置。" : "备份位置已更新，已有文件仍保留在原处。";
        RefreshBackups();
    }

    private async void BackupOptionsClicked(object sender, RoutedEventArgs e)
    {
        if (settingsWindow is null) return;
        var popup = new PopupWindow("自动备份", settingsWindow, 364);
        var body = new StackPanel();
        popup.Body.Content = body;
        int[] periods = [0, 1, 7, 30];
        var interval = TodoChoice("自动备份频率", ["关闭", "每天", "每 7 天", "每 30 天"], Array.IndexOf(periods, settings.Backup.IntervalDays));
        var keep = TodoTextField("保留自动备份数量", settings.Backup.Retain.ToString(), 3);
        AddTodoField(body, "备份频率", interval);
        AddTodoField(body, "保留最近几份（1–100）", keep);
        body.Children.Add(DrawerNote("运行期间定期备份，错过时在下次启动补做。仅清理当前目录中的自动备份。"));
        var feedback = TodoFeedback();
        body.Children.Add(feedback);
        popup.SetActions("保存");
        popup.AcceptRequested += () =>
        {
            if (!int.TryParse(keep.Text, out var count) || count is < 1 or > 100)
            {
                feedback.Text = "请输入 1 到 100 之间的份数。";
                return;
            }
            ChangeSettings(settings with { Backup = settings.Backup with { IntervalDays = periods[interval.SelectedIndex], Retain = count } });
            if (settingsDirty)
            {
                feedback.Text = "无法保存备份设置。";
                return;
            }
            popup.DialogResult = true;
        };
        if (popup.ShowDialog() == true)
        {
            RefreshBackups();
            await SaveBackupAsync(true);
        }
    }

    private static bool BackupError(Exception e) => UsageService.IsStorageError(e) ||
        e is JsonException or ArgumentException or FormatException or OverflowException or InvalidOperationException or NotSupportedException;

    private async void BackupNow(object sender, RoutedEventArgs e) => await SaveBackupAsync(false);

    private async Task SaveBackupAsync(bool automatic)
    {
        var options = settings.Backup;
        if (backingUp || closed || exitRequested || (automatic && options.IntervalDays == 0))
            return;
        backingUp = true;
        BackupControls.IsEnabled = false;
        try
        {
            if (automatic)
            {
                var existing = await Task.Run(() => UsageStore.ListBackups(data.Backups));
                if (!options.IsDue(existing, DateTimeOffset.UtcNow) || closed || exitRequested)
                    return;
            }
            UsageDataStatus.Text = "正在备份…";
            SaveSettings();
            if (settingsDirty) throw new IOException();
            await usage.FlushForBackupAsync();
            var saved = await data.BackupAsync(automatic ? BackupKind.Automatic : BackupKind.Manual, options.Retain);
            UsageDataStatus.Text = $"已备份于 {saved.Created.ToLocalTime():yyyy/M/d HH:mm:ss}。";
            RefreshBackups();
        }
        catch (Exception error) when (BackupError(error))
        {
            UsageDataStatus.Text = "无法完成备份，请检查保存位置和可用空间。";
        }
        finally
        {
            backingUp = false;
            BackupControls.IsEnabled = true;
        }
    }

    private int backupRequest;
    private async void RefreshBackups()
    {
        var request = ++backupRequest;
        BackupSchedule.Content = settings.Backup.IntervalDays switch
        {
            0 => "自动备份 · 关", 1 => "每天备份", var days => $"每 {days} 天",
        };
        try
        {
            var directory = data.Backups;
            var entries = await Task.Run(() => UsageStore.ListBackups(directory)
                .Concat(string.Equals(directory, data.DefaultBackups, StringComparison.OrdinalIgnoreCase) ? [] :
                    UsageStore.ListBackups(data.DefaultBackups)).OrderByDescending(b => b.Created).ToArray());
            if (closed || request != backupRequest)
                return;
            BackupList.Items.Clear();
            foreach (var entry in entries)
            {
                var kind = entry.Kind switch
                {
                    BackupKind.Automatic => "自动", BackupKind.Upgrade => "升级前", BackupKind.BeforeRestore => "恢复前", _ => "手动",
                };
                BackupList.Items.Add(new ComboBoxItem { Content = $"{entry.Created.ToLocalTime():yyyy/MM/dd HH:mm:ss}    {kind}",
                    Tag = entry.FileName, ToolTip = entry.FileName });
            }
            BackupList.SelectedIndex = entries.Length > 0 ? 0 : -1;
            BackupList.IsEnabled = RestoreSelected.IsEnabled = entries.Length > 0;
            UpdateBackupFile();
        }
        catch (Exception error) when (BackupError(error))
        {
            UsageDataStatus.Text = "无法读取备份目录。";
        }
    }

    private void SelectBackup(object sender, SelectionChangedEventArgs e) => UpdateBackupFile();
    private void UpdateBackupFile()
    {
        if (BackupFile is not null)
        {
            var path = (BackupList.SelectedItem as ComboBoxItem)?.Tag as string;
            BackupFile.Text = Path.GetFileName(path) ?? "还没有备份，可选择其他位置的备份文件。";
            BackupFile.ToolTip = path;
        }
    }

    private async void RestoreBackup(object sender, RoutedEventArgs e)
    {
        if (settingsWindow is not { } owner || backingUp)
            return;
        var file = (BackupList.SelectedItem as ComboBoxItem)?.Tag as string;
        if (sender != RestoreSelected)
        {
            var picker = new OpenFileDialog { Title = "选择备份", Filter = "MiniWallpaper 备份|*.mwbackup", InitialDirectory = data.Backups };
            if (picker.ShowDialog(owner) != true)
                return;
            file = picker.FileName;
        }
        if (file is null)
            return;
        backingUp = true;
        BackupControls.IsEnabled = false;
        UsageDataStatus.Text = "正在校验备份…";
        try
        {
            using var stage = await data.PrepareRestoreAsync(file, ValidateBackupSettings);
            if (!owner.IsVisible || closed || exitRequested)
                return;
            if (!PopupWindow.Confirm(owner, "恢复备份", $"已校验「{Path.GetFileName(file)}」。\n将替换使用记录、全部待办和设置，并重新打开主窗口。会先保留现有数据的备份。壁纸视频文件不变。",
                "恢复并重新打开", destructive: true))
            {
                UsageDataStatus.Text = "已取消恢复。";
                return;
            }
            await ReopenWithBackupAsync(stage);
        }
        catch (Exception error) when (BackupError(error))
        {
            UsageDataStatus.Text = "备份损坏、版本不兼容或无法读取，未恢复。";
        }
        finally
        {
            backingUp = false;
            BackupControls.IsEnabled = true;
        }
    }

    private static void ValidateBackupSettings(string path)
    {
        var value = LocalJson.Read<WallpaperSettings>(path);
        if (value is not { Todo: not null, Backup: not null } || value.Volume is < 0 or > 100 ||
            !Enum.IsDefined(value.Scale) || value.Todo.Validated() != value.Todo || value.Backup.Validated() != value.Backup)
            throw new InvalidDataException("设置不完整。");
    }

    private async Task ReopenWithBackupAsync(UsageStore.RestoreStage stage)
    {
        var app = Application.Current;
        var shutdown = app.ShutdownMode;
        app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Closed += (_, _) => finished.TrySetResult();
        exitRequested = true;
        Close();
        await finished.Task;
        string message;
        try
        {
            if (usage.Error is not null || settingsDirty)
                throw new IOException();
            await data.RestoreAsync(stage);
            message = "已恢复备份。可在下方选择「恢复前」撤销本次恢复。";
        }
        catch (Exception error) when (BackupError(error))
        {
            message = "未能恢复备份，已保留原有数据。请检查磁盘空间和文件权限。";
        }
        var replacement = new MainWindow(settingsStore, libraryOverride, data);
        app.MainWindow = replacement;
        app.ShutdownMode = shutdown;
        replacement.Launch(false);
        replacement.UsageDataStatus.Text = message;
        replacement.ShowPreferences();
        replacement.DataNav.IsChecked = true;
        replacement.DataNav.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }
}
