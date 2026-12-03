using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const int PageSize = 36;
    private List<WallpaperItem> wallpapers = [];
    private List<LibraryFolder> folders = [];
    private WallpaperItem? selectedWallpaper;
    private bool libraryReady;
    private bool libraryBusy;
    private bool refreshingLibrary;
    private bool fillingProperties;
    private int page;

    private enum CollectionKind
    {
        All,
        Favorites,
        Unfiled,
        Folder,
    }

    private sealed record NavigationRow(string Label, string Glyph, CollectionKind Kind, Guid? FolderId, Thickness Indent);
    private sealed record FolderChoice(Guid? Id, string Label);
    private sealed record WallpaperCard(WallpaperItem Item, string ThumbnailPath, bool IsApplied);

    private NavigationRow? SelectedCollection => Navigation.SelectedItem as NavigationRow;
    private Guid? SelectedFolder => SelectedCollection?.FolderId;
    private int SelectedVolume => (int)VolumeSlider.Value;
    private ScaleMode SelectedScale => FillMode.IsChecked == true ? ScaleMode.Fill : ScaleMode.Fit;

    private async void LoadLibrary(object sender, RoutedEventArgs e)
    {
        Loaded -= LoadLibrary;
        if (settings.LibraryDirectory is null && WallpaperLibrary.IsSamePath(library.Root, WallpaperLibrary.LegacyPath))
            await ChangeLibraryAsync(WallpaperLibrary.DefaultPath, automatic: true);
        if (closed)
            return;
        var content = await Task.Run(library.Load);
        if (closed)
            return;
        wallpapers = content.Wallpapers;
        folders = content.Folders;
        libraryReady = true;
        RefreshNavigation(CollectionKind.All, null, PreferredWallpaper());
        UpdateDesktopControls();
        if (content.UnreadableCount > 0)
            ShowStatus($"有 {content.UnreadableCount} 条壁纸库记录无法读取。", isError: true);
    }

    private Guid? PreferredWallpaper() =>
        wallpapers.FirstOrDefault(item => IsRequestedWallpaper(item.Id)
            || string.Equals(settings.VideoPath, library.VideoPath(item.Id), StringComparison.OrdinalIgnoreCase))?.Id;

    private void RefreshNavigation(CollectionKind kind, Guid? folderId, Guid? itemId = null)
    {
        List<NavigationRow> rows =
        [
            new("全部壁纸", "▦", CollectionKind.All, null, new Thickness()),
            new("收藏", "♥", CollectionKind.Favorites, null, new Thickness()),
            new("未分类", "◇", CollectionKind.Unfiled, null, new Thickness()),
        ];
        var children = folders.OrderBy(folder => folder.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToLookup(folder => folder.ParentId);
        var pending = new Stack<(LibraryFolder Folder, int Depth)>();
        foreach (var folder in children[null].Reverse())
            pending.Push((folder, 0));
        while (pending.TryPop(out var row))
        {
            rows.Add(new(row.Folder.Name, "▰", CollectionKind.Folder, row.Folder.Id,
                new Thickness(Math.Min(row.Depth, 4) * 12, 0, 0, 0)));
            foreach (var child in children[row.Folder.Id].Reverse())
                pending.Push((child, row.Depth + 1));
        }

        refreshingLibrary = true;
        Navigation.ItemsSource = rows;
        Navigation.SelectedItem = rows.FirstOrDefault(row => row.Kind == kind && row.FolderId == folderId) ?? rows[0];
        refreshingLibrary = false;
        RefreshFolderChoices();
        RefreshCards(itemId);
    }

    private void RefreshFolderChoices()
    {
        var previous = (FolderBox.SelectedItem as FolderChoice)?.Id;
        var byId = folders.ToDictionary(folder => folder.Id);
        var names = new List<FolderChoice> { new(null, "未分类") };

        foreach (var folder in folders)
        {
            var ancestors = new Stack<string>();
            var entry = folder;
            ancestors.Push(entry.Name);
            while (entry.ParentId is Guid parent && byId.TryGetValue(parent, out var ancestor))
            {
                ancestors.Push(ancestor.Name);
                entry = ancestor;
            }
            names.Add(new(folder.Id, string.Join(" / ", ancestors)));
        }

        fillingProperties = true;
        FolderBox.ItemsSource = names.OrderBy(choice => choice.Id is null ? 0 : 1)
            .ThenBy(choice => choice.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        SelectFolderChoice(previous);
        fillingProperties = false;
    }

    private void SelectFolderChoice(Guid? folderId)
    {
        FolderBox.SelectedItem = FolderBox.Items.Cast<FolderChoice>().FirstOrDefault(choice => choice.Id == folderId)
            ?? FolderBox.Items[0];
    }

    private void NavigationChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!libraryReady || refreshingLibrary)
            return;
        page = 0;
        RefreshCards(selectedWallpaper?.Id);
    }

    private void SearchChanged(object sender, TextChangedEventArgs e)
    {
        if (!libraryReady || refreshingLibrary)
            return;
        page = 0;
        RefreshCards(selectedWallpaper?.Id);
    }

    private void PreviousPage(object sender, RoutedEventArgs e)
    {
        page--;
        RefreshCards();
    }

    private void NextPage(object sender, RoutedEventArgs e)
    {
        page++;
        RefreshCards();
    }

    private void RefreshCards(Guid? keepItem = null)
    {
        if (!libraryReady)
            return;

        var collection = SelectedCollection;
        var query = SearchBox.Text.Trim();
        var folderIds = folders.Select(folder => folder.Id).ToHashSet();
        var visible = wallpapers.Where(item => collection?.Kind switch
        {
            CollectionKind.Favorites => item.IsFavorite,
            CollectionKind.Unfiled => item.FolderId is not Guid id || !folderIds.Contains(id),
            CollectionKind.Folder => item.FolderId == collection.FolderId,
            _ => true,
        }).Where(item => item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)
            || item.OriginalName.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderByDescending(item => item.ImportedAt).ThenBy(item => item.Id).ToList();

        var position = keepItem is Guid idToFind ? visible.FindIndex(item => item.Id == idToFind) : -1;
        var pageCount = Math.Max(1, (visible.Count + PageSize - 1) / PageSize);
        page = position >= 0 ? position / PageSize : Math.Clamp(page, 0, pageCount - 1);
        var cards = visible.Skip(page * PageSize).Take(PageSize)
            .Select(item => new WallpaperCard(item, library.ThumbnailPath(item.Id), IsRequestedWallpaper(item.Id))).ToList();

        refreshingLibrary = true;
        Cards.ItemsSource = cards;
        var selected = cards.FirstOrDefault(card => card.Item.Id == keepItem) ?? cards.FirstOrDefault();
        Cards.SelectedItem = selected;
        refreshingLibrary = false;

        CollectionTitle.Text = collection?.Label ?? "全部壁纸";
        CollectionCount.Text = $"{visible.Count} 张";
        EmptyCollection.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = query.Length != 0 ? "没有匹配的壁纸。" : collection?.Kind == CollectionKind.Favorites
            ? "还没有收藏。在壁纸属性中勾选收藏并保存。"
            : "这里还没有壁纸。导入或拖入本地 MP4。";
        Pagination.Visibility = pageCount > 1 ? Visibility.Visible : Visibility.Collapsed;
        PageNumber.Text = $"{page + 1} / {pageCount}";
        PreviousPageButton.IsEnabled = page > 0;
        NextPageButton.IsEnabled = page + 1 < pageCount;
        SelectWallpaper(selected?.Item);
    }

    private void CardChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!refreshingLibrary)
            SelectWallpaper((Cards.SelectedItem as WallpaperCard)?.Item);
    }

    private void SelectWallpaper(WallpaperItem? item)
    {
        if (item?.Id == selectedWallpaper?.Id)
        {
            selectedWallpaper = item;
            UpdateLibraryCommands();
            return;
        }

        StopPreview();
        selectedWallpaper = item;
        NoSelection.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        PropertiesPanel.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewImage.Source = item is null ? null : ThumbnailConverter.Read(library.ThumbnailPath(item.Id));
        if (item is not null)
        {
            fillingProperties = true;
            TitleBox.Text = item.Title;
            FavoriteCheck.IsChecked = item.IsFavorite;
            VolumeSlider.Value = item.Volume;
            FitMode.IsChecked = item.Scale == ScaleMode.Fit;
            FillMode.IsChecked = item.Scale == ScaleMode.Fill;
            SelectFolderChoice(item.FolderId);
            VolumeValue.Text = SelectedVolume == 0 ? "静音" : $"{SelectedVolume}%";
            PreviewImage.Stretch = SelectedScale == ScaleMode.Fill ? Stretch.UniformToFill : Stretch.Uniform;
            VideoMetadata.Text = FormatMetadata(item);
            fillingProperties = false;
        }
        UpdateLibraryCommands();
    }

    private static string FormatMetadata(WallpaperItem item)
    {
        var duration = TimeSpan.FromTicks(Math.Max(item.DurationTicks, 0));
        var time = duration.TotalHours >= 1 ? duration.ToString(@"h\:mm\:ss") : duration.ToString(@"m\:ss");
        return $"{item.Width} × {item.Height}  ·  {time}  ·  {item.ByteLength / 1048576.0:0.##} MiB";
    }

    private void DesktopSelectionChanged()
    {
        UpdateDesktopControls();
        RefreshCards(selectedWallpaper?.Id);
    }

    private void UpdateLibraryCommands()
    {
        UpdatePreferencesControls();
        ImportButton.IsEnabled = libraryReady && !libraryBusy;
        NewFolderButton.IsEnabled = libraryReady && !libraryBusy;
        RenameFolderButton.IsEnabled = DeleteFolderButton.IsEnabled = libraryReady && !libraryBusy && SelectedFolder is not null;
        WallpaperButton.IsEnabled = selectedWallpaper is not null && !libraryBusy;
        SavePropertiesButton.IsEnabled = selectedWallpaper is { } current && !libraryBusy && ReadDraft(current) != current;
        RemoveWallpaperButton.IsEnabled = selectedWallpaper is not null && !libraryBusy;
    }

    private void PropertiesChanged(object sender, RoutedEventArgs e)
    {
        if (!libraryReady || fillingProperties || selectedWallpaper is null)
            return;

        VolumeValue.Text = SelectedVolume == 0 ? "静音" : $"{SelectedVolume}%";
        if (sender == VolumeSlider || sender == FitMode || sender == FillMode)
        {
            PreviewImage.Stretch = SelectedScale == ScaleMode.Fill ? Stretch.UniformToFill : Stretch.Uniform;
            ConfigurePreview();
        }
        UpdateLibraryCommands();
    }

    private WallpaperItem ReadDraft(WallpaperItem item) => item with
    {
        Title = TitleBox.Text.Trim(),
        FolderId = (FolderBox.SelectedItem as FolderChoice)?.Id,
        IsFavorite = FavoriteCheck.IsChecked == true,
        Volume = SelectedVolume,
        Scale = SelectedScale,
    };

    private bool TrySaveProperties(out WallpaperItem item)
    {
        item = selectedWallpaper!;
        if (selectedWallpaper is not { } current || libraryBusy)
            return false;

        item = ReadDraft(current);
        if (item.Title.Length == 0)
        {
            ShowStatus("请输入壁纸名称。", isError: true);
            return false;
        }
        if (item == current)
            return true;
        try
        {
            library.Save(item);
            wallpapers[wallpapers.IndexOf(current)] = item;
            UpdateDesktopControls();
            RefreshCards(item.Id);
            return true;
        }
        catch (Exception ex) when (WallpaperLibrary.IsStorageError(ex))
        {
            ShowStatus("无法保存壁纸属性。请检查壁纸库目录权限。", isError: true);
            return false;
        }
    }

    private void SaveProperties(object sender, RoutedEventArgs e)
    {
        if (TrySaveProperties(out _))
            ShowStatus("已保存壁纸属性");
    }

    private async void ChooseVideos(object sender, RoutedEventArgs e)
    {
        if (!libraryReady || libraryBusy)
            return;

        var picker = new OpenFileDialog
        {
            Title = "导入本地 MP4",
            Filter = "MP4 视频 (*.mp4)|*.mp4",
            CheckFileExists = true,
            Multiselect = true,
        };
        if (picker.ShowDialog(this) == true)
            await ImportVideosAsync(picker.FileNames);
    }

    private void OnLibraryDragOver(object sender, DragEventArgs e)
    {
        e.Effects = libraryReady && !libraryBusy && e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnLibraryDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (libraryReady && !libraryBusy && e.Data.GetData(DataFormats.FileDrop) is string[] paths)
            await ImportVideosAsync(paths);
    }

    private async Task ImportVideosAsync(string[] paths)
    {
        libraryBusy = true;
        UpdateLibraryCommands();
        var folder = SelectedFolder;
        var cancel = windowLifetime.Token;
        WallpaperItem? last = null;
        var imported = 0;
        var duplicates = 0;
        var errors = 0;
        string? error = null;
        try
        {
            for (var i = 0; i < paths.Length; i++)
            {
                var path = paths[i];
                ShowStatus($"正在导入 {i + 1}/{paths.Length} · {Path.GetFileName(path)}");
                try
                {
                    var existing = wallpapers.ToArray();
                    var result = await Task.Run(() => library.ImportAsync(path, folder, existing, cancel), cancel);
                    if (closed)
                        return;

                    last = result.Item;
                    if (result.Existing)
                        duplicates++;
                    else
                    {
                        wallpapers.Add(last);
                        imported++;
                    }
                }
                catch (Exception ex) when (IsPlaybackError(ex))
                {
                    errors++;
                    error ??= $"{Path.GetFileName(path)} · {PlaybackError(ex)}";
                }
            }

            if (last is not null)
            {
                refreshingLibrary = true;
                SearchBox.Clear();
                refreshingLibrary = false;
                var destination = last.FolderId;
                var inFolder = folders.Any(candidate => candidate.Id == destination);
                RefreshNavigation(inFolder ? CollectionKind.Folder : CollectionKind.All, inFolder ? destination : null, last.Id);
            }
            var message = $"导入 {imported} 张 · 已在库中 {duplicates} 张";
            if (errors > 0)
                message += $" · 失败 {errors} 张。{error}";
            ShowStatus(message, isError: errors > 0);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        finally
        {
            libraryBusy = false;
            if (!closed)
                UpdateLibraryCommands();
        }
    }

    private async void RemoveWallpaper(object sender, RoutedEventArgs e)
    {
        if (selectedWallpaper is not { } item || libraryBusy)
            return;

        var skipNext = settings.SkipRemovalConfirmation;
        if (!skipNext && !ConfirmRemoval(item.Title, out skipNext))
            return;

        await RemoveWallpaperAsync(item, skipNext);
    }

    private async Task RemoveWallpaperAsync(WallpaperItem item, bool skipNext)
    {
        libraryBusy = true;
        UpdateLibraryCommands();
        var cancel = windowLifetime.Token;
        WallpaperSettings? interrupted = null;
        bool paused = false;
        try
        {
            var requested = desktopRequest;
            var matchesLegacy = requested is { ManagedWallpaperId: null, VideoPath: string path }
                && !IsRequestedWallpaper(item.Id)
                && await WallpaperLibrary.MatchesOriginalAsync(path, item, cancel);
            if (closed)
                return;

            if (IsRequestedWallpaper(item.Id) || (matchesLegacy && requested == desktopRequest))
            {
                interrupted = desktopRequest;
                paused = desktopState == PlaybackState.Paused || pauseAfterAttach;
                StopWallpaper(clearSelection: true);
            }

            StopPreview();
            library.Remove(item);
            wallpapers.Remove(item);
            var updated = settings with { SkipRemovalConfirmation = skipNext };
            if (settings.ManagedWallpaperId == item.Id || library.FindVideoId(settings.VideoPath) == item.Id)
                updated = updated with { VideoPath = null, ManagedWallpaperId = null, WallpaperEnabled = false };
            ChangeSettings(updated);
            RefreshCards();
            ShowStatus(interrupted is null ? "已移出壁纸库" : "已停止播放并移出壁纸库");
        }
        catch (OperationCanceledException)
        {
            RestoreAfterFailedRemoval(item, interrupted, paused);
        }
        catch (Exception ex) when (IsPlaybackError(ex))
        {
            RestoreAfterFailedRemoval(item, interrupted, paused);
            ShowStatus("无法移出壁纸库。请检查该文件是否正在使用。", isError: true);
        }
        finally
        {
            libraryBusy = false;
            if (!closed)
                UpdateLibraryCommands();
        }
    }

    private void RestoreAfterFailedRemoval(WallpaperItem item, WallpaperSettings? interrupted, bool paused)
    {
        if (closed)
            return;
        if (!library.HasEntry(item.Id))
        {
            wallpapers.Remove(item);
            RefreshCards();
            return;
        }
        if (interrupted is null)
            return;

        desktopRequest = interrupted;
        pauseAfterAttach = paused;
        TryRecoverDesktop();
    }
}
