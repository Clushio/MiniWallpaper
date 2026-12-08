using System.Windows;
using System.Windows.Controls;
using MiniWallpaper.Presentation;

namespace MiniWallpaper;

public partial class MainWindow
{
    private void CreateFolder(object sender, RoutedEventArgs e)
    {
        var parent = SelectedFolder;
        var title = SelectedCollection is { Kind: CollectionKind.Folder } row
            ? $"在「{row.Label}」中新建文件夹" : "新建文件夹";
        var name = AskFolderName(title, string.Empty);
        if (name is null || !FolderNameAvailable(name, parent))
            return;

        var folder = new LibraryFolder(Guid.NewGuid(), parent, name);
        if (TrySaveFolders([..folders, folder]))
            RefreshNavigation(CollectionKind.Folder, folder.Id);
    }

    private void RenameFolder(object sender, RoutedEventArgs e)
    {
        var current = folders.FirstOrDefault(folder => folder.Id == SelectedFolder);
        if (current is null)
            return;
        var name = AskFolderName("重命名文件夹", current.Name);
        if (name is null || name == current.Name || !FolderNameAvailable(name, current.ParentId, current.Id))
            return;
        var renamed = folders.Select(folder => folder.Id == current.Id ? folder with { Name = name } : folder).ToList();
        if (TrySaveFolders(renamed))
            RefreshNavigation(CollectionKind.Folder, current.Id, selectedWallpaper?.Id);
    }

    private void DeleteFolder(object sender, RoutedEventArgs e)
    {
        if (SelectedFolder is not Guid id)
            return;
        if (wallpapers.Any(item => item.FolderId == id) || folders.Any(folder => folder.ParentId == id))
        {
            ShowStatus("请先移走其中的壁纸，并删除子文件夹。", isError: true);
            return;
        }

        var parent = folders.First(folder => folder.Id == id).ParentId;
        if (TrySaveFolders(folders.Where(folder => folder.Id != id).ToList()))
            RefreshNavigation(parent is null ? CollectionKind.All : CollectionKind.Folder, parent);
    }

    private bool FolderNameAvailable(string name, Guid? parent, Guid? except = null)
    {
        if (name is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0)
        {
            ShowStatus("文件夹名称不能包含斜线。", isError: true);
            return false;
        }
        if (folders.Any(folder => folder.Id != except && folder.ParentId == parent
            && string.Equals(folder.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowStatus("这里已有同名文件夹。", isError: true);
            return false;
        }
        return true;
    }

    private bool TrySaveFolders(List<LibraryFolder> updated)
    {
        try
        {
            library.SaveFolders(updated);
            folders = updated;
            ShowStatus("已保存文件夹");
            return true;
        }
        catch (Exception ex) when (WallpaperLibrary.IsStorageError(ex))
        {
            ShowStatus("无法保存文件夹。请检查壁纸库目录权限。", isError: true);
            return false;
        }
    }

    private string? AskFolderName(string title, string initialName) => AskName(title, initialName, "文件夹名称");

    private string? AskName(string title, string initialName, string label)
    {
        var dialog = new PopupWindow(title, this, 360);
        var field = new TextBox
        {
            Style = (Style)FindResource("FlatField"), Text = initialName, MaxLength = 45,
            Margin = new Thickness(0, 10, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetName(field, label);
        var content = new StackPanel();
        content.Children.Add(new TextBlock { Text = label, FontSize = 18, FontWeight = FontWeights.SemiBold });
        content.Children.Add(field);
        dialog.Body.Content = content;
        dialog.SetActions("保存");
        dialog.InitialFocus = field;
        dialog.Loaded += (_, _) => field.SelectAll();
        dialog.AcceptButton.IsEnabled = !string.IsNullOrWhiteSpace(initialName);
        field.TextChanged += (_, _) => dialog.AcceptButton.IsEnabled = !string.IsNullOrWhiteSpace(field.Text);
        return dialog.ShowDialog() == true ? field.Text.Trim() : null;
    }
}
