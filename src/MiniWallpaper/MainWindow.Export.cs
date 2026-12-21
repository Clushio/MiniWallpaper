using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MiniWallpaper.Presentation;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow
{
    private async void ExportUsage(object sender, RoutedEventArgs e)
    {
        if (ChooseExport("使用时间", 1) is not { } output)
            return;
        try
        {
            var rows = await usage.ReadExportAsync(output.Range, TimeZoneInfo.Local);
            await Task.Run(() => DataExport.UsageCsv(output.Path, rows));
            UsageDataStatus.Text = $"已导出 {rows.Count} 行使用记录。";
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            UsageDataStatus.Text = "无法导出使用时间，请检查文件位置和权限。";
        }
    }

    private async void ExportTasks(object sender, RoutedEventArgs e)
    {
        if (ChooseExport("待办", 3) is not { } output)
            return;
        try
        {
            await todo.LoadAsync();
            var tasks = todo.Items;
            var labels = todo.Labels;
            var count = await Task.Run(() => DataExport.Tasks(output.Path, output.Json, output.Range, tasks, labels, DateTimeOffset.Now));
            UsageDataStatus.Text = $"已导出 {count} 项待办。";
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            UsageDataStatus.Text = "无法导出待办，请检查文件位置和权限。";
        }
    }

    private (string Path, ExportRange? Range, bool Json)? ChooseExport(string name, int initial)
    {
        var owner = (Window?)settingsWindow ?? this;
        var popup = new PopupWindow("导出" + name, owner, 382);
        var body = new StackPanel();
        popup.Body.Content = body;
        var range = TodoChoice("导出范围", ["今天", "近 7 天", "近 30 天", "全部历史", "自定义日期"], initial);
        AddTodoField(body, "日期范围", range);
        var custom = new StackPanel { Visibility = Visibility.Collapsed };
        var start = TodoDatePicker("开始日期", Today.AddDays(-6));
        var end = TodoDatePicker("结束日期", Today);
        AddTodoField(custom, "开始日期", start);
        AddTodoField(custom, "结束日期（含当天）", end);
        range.SelectionChanged += (_, _) => custom.Visibility = range.SelectedIndex == 4 ? Visibility.Visible : Visibility.Collapsed;
        body.Children.Add(custom);
        ComboBox? format = null;
        if (name == "待办")
        {
            format = TodoChoice("导出格式", ["JSON · 完整结构", "CSV · Excel 表格"], 0);
            AddTodoField(body, "文件格式", format);
            body.Children.Add(DrawerNote("按安排日期筛选，未安排的待办按创建日期筛选。包含已完成、已跳过和归档事项。"));
        }
        var feedback = TodoFeedback();
        body.Children.Add(feedback);
        start.SelectedDateChanged += (_, _) => feedback.Text = "";
        end.SelectedDateChanged += (_, _) => feedback.Text = "";
        range.SelectionChanged += (_, _) => feedback.Text = "";
        popup.SetActions("选择文件…");
        ExportRange? selected = null;
        popup.AcceptRequested += () =>
        {
            try
            {
                selected = ExportRange.Resolve(range.SelectedIndex, Today, start.SelectedDate, end.SelectedDate);
                popup.DialogResult = true;
            }
            catch (InvalidDataException error) { feedback.Text = error.Message; }
        };
        if (popup.ShowDialog() != true)
            return null;
        var json = format?.SelectedIndex == 0;
        var extension = json ? ".json" : ".csv";
        var picker = new SaveFileDialog
        {
            Title = "导出" + name, Filter = json ? "JSON 文件|*.json" : "CSV 文件|*.csv",
            AddExtension = true, DefaultExt = extension,
            FileName = $"MiniWallpaper-{name}-{DateTime.Today:yyyy-MM-dd}{extension}",
        };
        if (picker.ShowDialog(owner) != true)
            return null;
        if (!string.Equals(Path.GetExtension(picker.FileName), extension, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(picker.FileName, settingsStore.PathOnDisk, StringComparison.OrdinalIgnoreCase))
        {
            UsageDataStatus.Text = "请选择其他导出文件名。";
            return null;
        }
        return (picker.FileName, selected, json);
    }
}
