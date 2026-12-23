using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using MiniWallpaper.Presentation;

namespace MiniWallpaper;

public partial class MainWindow
{
    private PopupWindow? settingsWindow;

    private void ShowPreferences()
    {
        SettingsPageNav.IsChecked = true;
        if (settingsWindow is { } existing)
        {
            existing.Activate();
            return;
        }

        InitializeStartupSetting();
        UpdatePreferencesControls();
        UpdatePrivacyControls();
        UpdateTodoReminderPreferences();
        UpdateQuickShortcutFields();
        UpdateTodoCalendarPreferences();
        if (PreferencesPanel.Parent is Panel host)
            host.Children.Remove(PreferencesPanel);
        PreferencesPanel.Visibility = Visibility.Visible;

        var workArea = SystemParameters.WorkArea;
        var popup = new PopupWindow("设置", this, Math.Min(650, workArea.Width - 24))
        {
            Height = Math.Min(650, workArea.Height - 24),
            SizeToContent = SizeToContent.Manual,
            InitialFocus = SettingsRecordNav,
        };
        var bar = typeof(System.Windows.Controls.Primitives.ScrollBar);
        popup.Resources[bar] = FindResource(bar);
        popup.Body.Margin = new Thickness(0, 3, 0, 0);
        popup.Body.Content = PreferencesPanel;
        popup.Closed += (_, _) =>
        {
            popup.Body.Content = null;
            PreferencesPanel.Visibility = Visibility.Collapsed;
            settingsWindow = null;
            ScenePreview.Configure(false,false);
            var active = appPage switch
            {
                AppPage.Home => HomePageNav,
                AppPage.Todo => TodoPageNav,
                AppPage.Categories => CategoriesPageNav,
                AppPage.Wallpaper => WallpaperPageNav,
                _ => UsagePageNav,
            };
            active.IsChecked = true;
        };
        popup.Activated += (_,_) => RefreshSkyPreview();
        popup.Deactivated += (_,_) => ScenePreview.Configure(false,false);
        settingsWindow = popup;
        popup.Show();
        UpdateRenderingInfo();
    }

    private void ChangeSettingsSection(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string section })
            return;
        SettingsRecording.Visibility = section == "Recording" ? Visibility.Visible : Visibility.Collapsed;
        SettingsData.Visibility = section == "Data" ? Visibility.Visible : Visibility.Collapsed;
        SettingsStartup.Visibility = section == "Startup" ? Visibility.Visible : Visibility.Collapsed;
        SettingsWallpaper.Visibility = section == "Wallpaper" ? Visibility.Visible : Visibility.Collapsed;
        SettingsTodo.Visibility = section == "Todo" ? Visibility.Visible : Visibility.Collapsed;
        SettingsHome.Visibility = section == "Home" ? Visibility.Visible : Visibility.Collapsed;
        RefreshSkyPreview();
        SettingsScroll.ScrollToTop();
        if (section == "Data")
            RefreshBackups();
        if (section == "Wallpaper")
        {
            ResetRenderingSample();
            UpdateRenderingInfo();
        }
    }

    private void UpdatePreferencesControls()
    {
        LibraryPathBox.Text = library.Root;
        ConfirmRemovalCheckBox.IsChecked = !settings.SkipRemovalConfirmation;
        ReducedDesktopRenderingCheckBox.IsChecked = settings.ReducedDesktopRendering;
        PauseInFullscreenCheckBox.IsChecked = settings.PauseInFullscreen;
        AppearanceChoice.SelectedValue = settings.Appearance;
        SeasonChoice.SelectedIndex = (int)settings.HomeSeason;
        SkyTimeChoice.SelectedIndex = (int)settings.HomeTime;
        HomeParticlesSwitch.IsChecked = settings.HomeParticles;
        HomeParallaxSwitch.IsChecked = settings.HomeParallax;
        HomeGlowSwitch.IsChecked = settings.HomeGlow;
        HomeRevealSwitch.IsChecked = settings.HomeReveal;
        AnimationModeChoice.SelectedValue = InterfaceMotion.Mode;
        UpdateAnimationModeStatus();
        OpenLibraryFolderButton.IsEnabled = ChooseLibraryButton.IsEnabled = libraryReady && !libraryBusy;
        DefaultLibraryButton.IsEnabled = libraryReady && !libraryBusy
            && !WallpaperLibrary.IsSamePath(library.Root, WallpaperLibrary.DefaultPath);
    }

    private void AppearanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AppearanceChoice.SelectedValue is not AppearanceMode mode)
        {
            AppearanceChoice.SelectedValue = settings.Appearance;
            return;
        }
        if (mode == settings.Appearance)
            return;
        ChangeSettings(settings with { Appearance = mode });
        RefreshAppearance();
    }

    private void RefreshAppearance()
    {
        Appearance.Current.Apply(settings.Appearance);
        if (mainWindowSource is { IsDisposed: false } source)
            ApplyTitleBarTheme(source.Handle);
    }

    private static void ApplyTitleBarTheme(nint handle)
    {
        const uint useImmersiveDarkMode = 20;
        int enabled = Appearance.Current.IsLight ? 0 : 1;
        _ = NativeMethods.DwmSetWindowAttribute(handle, useImmersiveDarkMode, in enabled, sizeof(int));
    }

    private void AnimationPreferenceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AnimationModeChoice.SelectedValue is not InterfaceMotionMode mode)
        {
            SeasonChoice.SelectedIndex = (int)settings.HomeSeason;
        SkyTimeChoice.SelectedIndex = (int)settings.HomeTime;
        HomeParticlesSwitch.IsChecked = settings.HomeParticles;
        HomeParallaxSwitch.IsChecked = settings.HomeParallax;
        HomeGlowSwitch.IsChecked = settings.HomeGlow;
        HomeRevealSwitch.IsChecked = settings.HomeReveal;
        AnimationModeChoice.SelectedValue = InterfaceMotion.Mode;
            return;
        }
        if (mode == InterfaceMotion.Mode)
            return;
        InterfaceMotion.Mode = mode;
        if (!InterfaceMotion.Enabled)
        {
            HomePage.FinishMotion();
            UsageDrawer.FinishMotion();
        }
        ChangeSettings(settings with
        {
            ForceAnimations = mode == InterfaceMotionMode.On,
            ReduceAnimations = mode == InterfaceMotionMode.Off,
        });
        UpdateAnimationModeStatus();
    }

    private void HomeEffectChanged(object sender, RoutedEventArgs e)
    {
        ChangeSettings(settings with
        {
            HomeParticles = HomeParticlesSwitch.IsChecked == true,
            HomeParallax = HomeParallaxSwitch.IsChecked == true,
            HomeGlow = HomeGlowSwitch.IsChecked == true,
            HomeReveal = HomeRevealSwitch.IsChecked == true
        });
        UpdateHomeMotion();
        RefreshSkyPreview();
    }

    private void SkyChoiceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (settingsWindow == null || SeasonChoice.SelectedIndex < 0 || SkyTimeChoice.SelectedIndex < 0) return;
        ChangeSettings(settings with { HomeTime=(SkyTime)SkyTimeChoice.SelectedIndex, HomeSeason=(SkySeason)SeasonChoice.SelectedIndex });
        UpdateHomeMotion();
        RefreshSkyPreview();
    }

    private void RefreshSkyPreview()
    {
        bool open = settingsWindow?.IsActive == true && SettingsHome.Visibility == Visibility.Visible;
        ScenePreview.Configure(open, settings.HomeGlow, settings.HomeParticles);
        if (!open) return;
        var (time,season,label) = HomeSky.Resolve(DateTime.Now, settings);
        ScenePreview.Show(time,season);
        SceneLabel.Text = label;
        HomeMotionNote.Text = InterfaceMotion.Enabled ? "首页离开前台时暂停持续动效。选择固定景色不会改变时钟和使用记录。" :
            "界面动画已关闭，可在「常规与启动」中开启。";
    }

    private void UpdateAnimationModeStatus()
    {
        HomeParticlesSwitch.IsEnabled = HomeParallaxSwitch.IsEnabled = HomeGlowSwitch.IsEnabled = HomeRevealSwitch.IsEnabled = InterfaceMotion.Mode != InterfaceMotionMode.Off;
        UpdateHomeMotion();
        AnimationModeStatus.Text = InterfaceMotion.Mode switch
        {
            InterfaceMotionMode.On => "MiniWallpaper 单独播放动画。",
            InterfaceMotionMode.Off => "图表和数值直接显示结果。",
            _ when InterfaceMotion.Enabled => "跟随 Windows 播放动画。",
            _ => "Windows 动画已关闭，图表和数值直接显示结果。",
        };
    }

    private void RemovalPreferenceChanged(object sender, RoutedEventArgs e) =>
        ChangeSettings(settings with { SkipRemovalConfirmation = ConfirmRemovalCheckBox.IsChecked != true });

    private void FullscreenPausePreferenceChanged(object sender, RoutedEventArgs e)
    {
        ChangeSettings(settings with { PauseInFullscreen = PauseInFullscreenCheckBox.IsChecked == true });
        RefreshDesktopPauseReason();
    }

    private void OpenLibraryFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = WallpaperLibrary.ValidateLocation(library.Root);
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            LibraryStatus.Text = "";
        }
        catch (Exception error) when (WallpaperLibrary.IsStorageError(error)
            || error is Win32Exception or InvalidOperationException or ArgumentException)
        {
            LibraryStatus.Text = "无法打开壁纸库文件夹。请检查磁盘是否可用。";
        }
    }

    private async void ChooseLibrary(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFolderDialog { Title = "选择壁纸库保存位置", Multiselect = false };
        if (Directory.Exists(library.Root))
            picker.InitialDirectory = library.Root;
        if (picker.ShowDialog(settingsWindow ?? (Window)this) == true)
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
            if (existing && !automatic && !PopupWindow.Confirm(settingsWindow ?? (Window)this, "切换壁纸库",
                "目标目录已有壁纸库。切换后会显示目标库的内容，当前库会保留。", "切换"))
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
        var dialog = new PopupWindow("移出壁纸库", this);
        var content = PopupWindow.Describe("移出壁纸库", $"将「{title}」的库内副本移入回收站。原始视频会保留。");
        var checkbox = new CheckBox
        {
            Content = "以后移除壁纸时不再提示",
            Style = (Style)FindResource("DarkCheck"),
            Margin = new Thickness(0, 15, 0, 0),
        };
        content.Children.Add(checkbox);
        dialog.Body.Content = content;
        dialog.SetActions("移入回收站", destructive: true, acceptOnEnter: false);
        var confirmed = dialog.ShowDialog() == true;
        skipNext = confirmed && checkbox.IsChecked == true;
        return confirmed;
    }
}
