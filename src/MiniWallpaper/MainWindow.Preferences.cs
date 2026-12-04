using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace MiniWallpaper;

public partial class MainWindow
{
    private void TogglePreferences(object sender, RoutedEventArgs e)
    {
        var opening = PreferencesPanel.Visibility != Visibility.Visible;
        if (opening)
        {
            StopPreview();
            InitializeStartupSetting();
            UpdatePreferencesControls();
        }
        PreferencesPanel.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        LibraryPanel.Visibility = opening ? Visibility.Collapsed : Visibility.Visible;
        SearchPanel.Visibility = opening ? Visibility.Hidden : Visibility.Visible;
        ImportButton.Visibility = opening ? Visibility.Hidden : Visibility.Visible;
        PreferencesButton.Content = opening ? "返回壁纸库" : "设置";
        ResetRenderingSample();
        if (opening)
            UpdateRenderingInfo();
    }

    private void UpdatePreferencesControls()
    {
        LibraryPathBox.Text = library.Root;
        ConfirmRemovalCheckBox.IsChecked = !settings.SkipRemovalConfirmation;
        ReducedDesktopRenderingCheckBox.IsChecked = settings.ReducedDesktopRendering;
        PauseInFullscreenCheckBox.IsChecked = settings.PauseInFullscreen;
        ChooseLibraryButton.IsEnabled = libraryReady && !libraryBusy;
        DefaultLibraryButton.IsEnabled = libraryReady && !libraryBusy
            && !WallpaperLibrary.IsSamePath(library.Root, WallpaperLibrary.DefaultPath);
    }

    private void RemovalPreferenceChanged(object sender, RoutedEventArgs e) =>
        ChangeSettings(settings with { SkipRemovalConfirmation = ConfirmRemovalCheckBox.IsChecked != true });

    private void FullscreenPausePreferenceChanged(object sender, RoutedEventArgs e)
    {
        ChangeSettings(settings with { PauseInFullscreen = PauseInFullscreenCheckBox.IsChecked == true });
        RefreshDesktopPauseReason();
    }

    private async void ChooseLibrary(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择壁纸库保存位置", Multiselect = false };
        if (Directory.Exists(library.Root))
            picker.InitialDirectory = library.Root;
        if (picker.ShowDialog(this) == true)
            await ChangeLibraryAsync(picker.FolderName);
    }

    private async void RestoreDefaultLibrary(object sender, RoutedEventArgs e) =>
        await ChangeLibraryAsync(WallpaperLibrary.DefaultPath);

    private async Task ChangeLibraryAsync(string path, bool automatic = false)
    {
        if (libraryBusy)
            return;
        libraryBusy = true;
        StopPreview();
        UpdateLibraryCommands();
        var cancel = windowLifetime.Token;
        var original = library;
        try
        {
            var location = WallpaperLibrary.ValidateLocation(path);
            if (WallpaperLibrary.IsSamePath(location, original.Root))
                return;

            var destination = new WallpaperLibrary(location);
            var existing = WallpaperLibrary.HasData(location);
            if (existing && !automatic && MessageBox.Show(this,
                "目标目录已有壁纸库。切换后会显示目标库的内容，当前库会保留。继续切换？",
                "切换壁纸库", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                return;

            LibraryStatus.Text = existing ? "正在读取目标壁纸库…" : "正在复制壁纸库…";
            ShowStatus(LibraryStatus.Text);
            var content = await Task.Run(async () =>
            {
                if (!existing)
                    await original.CopyToAsync(destination, cancel).ConfigureAwait(false);
                return destination.Load();
            }, cancel);
            if (closed)
                return;
            if (content.UnreadableCount > 0)
                throw new InvalidDataException("目标库中有无法读取的记录，请检查目录后重试。");

            var updated = RebaseVideo(settings, original, destination) with
            {
                LibraryDirectory = WallpaperLibrary.IsSamePath(location, WallpaperLibrary.DefaultPath) ? "Library" : location,
            };
            settingsStore.Save(updated);
            settings = updated;
            settingsDirty = false;
            ShowSettingsNotice(null);
            library = destination;
            wallpapers = content.Wallpapers;
            folders = content.Folders;
            if (desktopRequest is { } request)
            {
                var moved = RebaseVideo(request, original, destination);
                if (moved.VideoPath is null)
                    StopWallpaper(clearSelection: true);
                else
                    desktopRequest = moved with { LibraryDirectory = updated.LibraryDirectory };
            }
            if (libraryReady)
            {
                SelectWallpaper(null);
                RefreshNavigation(CollectionKind.All, null, PreferredWallpaper());
                UpdateDesktopControls();
            }

            LibraryStatus.Text = existing ? "已切换壁纸库。" : "已更换保存位置。原目录保留了一份副本。";
            ShowStatus(LibraryStatus.Text);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (WallpaperLibrary.IsStorageError(ex) || ex is ArgumentException)
        {
            var reason = ex is InvalidDataException ? ex.Message : "请检查目标目录权限、可用空间或文件占用。";
            LibraryStatus.Text = automatic ? $"暂时继续使用旧壁纸库。{reason}" : $"无法更换保存位置。{reason}";
            ShowStatus(LibraryStatus.Text, isError: true);
        }
        finally
        {
            libraryBusy = false;
            if (!closed)
                UpdateLibraryCommands();
        }
    }

    private static WallpaperSettings RebaseVideo(WallpaperSettings state, WallpaperLibrary original, WallpaperLibrary target)
    {
        if ((state.ManagedWallpaperId ?? original.FindVideoId(state.VideoPath)) is not Guid id)
            return state;
        var newPath = target.VideoPath(id);
        return target.HasEntry(id)
            ? state with { ManagedWallpaperId = id, VideoPath = newPath }
            : state with { ManagedWallpaperId = null, VideoPath = null, WallpaperEnabled = false };
    }

    private bool ConfirmRemoval(string title, out bool skipNext)
    {
        var dialog = new Window
        {
            Title = "移出壁纸库",
            Owner = this,
            Width = 410,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
            Background = Background,
            Foreground = Foreground,
            FontFamily = FontFamily,
        };
        var checkbox = new CheckBox
        {
            Content = "以后移除壁纸时不再提示",
            Style = (Style)FindResource("DarkCheck"),
            Margin = new Thickness(0, 15, 0, 0),
        };
        var cancel = new Button
        {
            Content = "取消", Style = (Style)FindResource("ActionButton"),
            MinWidth = 64, IsCancel = true, IsDefault = true, Margin = new Thickness(0, 0, 8, 0),
        };
        var confirm = new Button
        {
            Content = "移入回收站", Style = (Style)FindResource("PrimaryButton"),
            MinWidth = 86,
        };
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0),
        };
        actions.Children.Add(cancel);
        actions.Children.Add(confirm);
        var content = new StackPanel { Margin = new Thickness(20) };
        content.Children.Add(new TextBlock
        {
            Text = $"将「{title}」的库内副本移入回收站？原始视频会保留。",
            TextWrapping = TextWrapping.Wrap,
        });
        content.Children.Add(checkbox);
        content.Children.Add(actions);
        dialog.Content = content;
        confirm.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => cancel.Focus();
        var confirmed = dialog.ShowDialog() == true;
        skipNext = confirmed && checkbox.IsChecked == true;
        return confirmed;
    }
}
