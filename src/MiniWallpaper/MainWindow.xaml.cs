using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;
using MiniWallpaper.Usage;

namespace MiniWallpaper;

public partial class MainWindow : Window
{
    private static readonly Brush StatusColor = new SolidColorBrush(Color.FromRgb(167, 175, 189));
    private static readonly Brush ErrorColor = new SolidColorBrush(Color.FromRgb(255, 168, 180));
    private readonly SettingsStore settingsStore;
    private WallpaperLibrary library;
    private readonly CancellationTokenSource windowLifetime = new();
    private WallpaperSettings settings;
    private HwndSource? mainWindowSource;
    private bool settingsDirty;

    public MainWindow() : this(new SettingsStore(SettingsStore.LocalPath), null)
    {
    }

    internal MainWindow(SettingsStore store, WallpaperLibrary? overrideLibrary, UsageStore? usageStore = null)
    {
        settingsStore = store;
        libraryOverride = overrideLibrary;
        data = usageStore ?? new UsageStore(UsageStore.DefaultPath);
        data.SettingsFile = store.PathOnDisk;
        usage = new UsageService(data);
        todo = new TodoService(data);
        appIcons = new ApplicationIcons(Path.Combine(Path.GetDirectoryName(data.PathOnDisk)!, "Icons"));
        usage.AppUsed += appIcons.Observe;
        settings = store.Load(out var settingsNotice);
        InterfaceMotion.Mode = settings.ReduceAnimations ? InterfaceMotionMode.Off
            : settings.ForceAnimations ? InterfaceMotionMode.On : InterfaceMotionMode.FollowWindows;
        try
        {
            library = overrideLibrary ?? WallpaperLibrary.Resolve(settings.LibraryDirectory);
        }
        catch (Exception ex) when (WallpaperLibrary.IsStorageError(ex) || ex is ArgumentException)
        {
            library = new WallpaperLibrary(WallpaperLibrary.DefaultPath);
            settingsNotice = "无法访问所选壁纸库。可以在设置中更换保存位置。";
        }
        var id = settings.ManagedWallpaperId ?? library.FindVideoId(settings.VideoPath);
        if (id is null && WallpaperLibrary.IsSamePath(library.Root, WallpaperLibrary.DefaultPath))
        {
            var previous = new WallpaperLibrary(WallpaperLibrary.LegacyPath);
            var legacyId = previous.FindVideoId(settings.VideoPath);
            if (legacyId is Guid managed && File.Exists(library.VideoPath(managed)))
                id = managed;
        }
        if (id is Guid wallpaperId)
            settings = settings with { ManagedWallpaperId = wallpaperId, VideoPath = library.VideoPath(wallpaperId) };
        InitializeComponent();
        ConfigureUsageUi();
        ConfigureBackups();
        ConfigureTodoPage();
        ConfigureReminders();
        ConfigureQuickTodo();
        ConfigureTodoCalendar();
        ShowSettingsNotice(settingsNotice);
        InitializeStartupSetting();
        UpdatePreferencesControls();
        Loaded += LoadLibrary;
        Preview.SurfaceResized += ResizePreview;
        desktopTimer.Tick += OnDesktopTick;
        recoveryTimer.Tick += OnRecoveryTick;
        sourceTimer.Tick += OnSourceTick;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        const uint useImmersiveDarkMode = 20;
        int enabled = 1;
        _ = NativeMethods.DwmSetWindowAttribute(handle, useImmersiveDarkMode, in enabled, sizeof(int));
        mainWindowSource = HwndSource.FromHwnd(handle);
        taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        mainWindowSource?.AddHook(HandleWindowMessage);
        quickStatus.Text = TryRegisterQuickShortcut(settings.Todo) ?? "";
        RegisterDesktopSessionNotifications();
        RefreshTrayIcon();
        RestoreWallpaper();
        _ = StartUsageAsync();
    }

    private void ChangeSettings(WallpaperSettings updated)
    {
        if (settings != updated)
        {
            settings = updated;
            settingsDirty = true;
        }
        SaveSettings();
    }

    private void SaveSettings()
    {
        if (!settingsDirty)
            return;

        try
        {
            settingsStore.Save(settings);
            settingsDirty = false;
            ShowSettingsNotice(null);
        }
        catch (Exception ex) when (WallpaperLibrary.IsStorageError(ex))
        {
            ShowSettingsNotice("无法写入桌面壁纸设置。");
        }
    }

    private void ShowSettingsNotice(string? notice)
    {
        SettingsNotice.Text = notice ?? string.Empty;
        SettingsNotice.Visibility = notice is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowStatus(string message, bool isError = false)
    {
        Status.Text = message;
        Status.Foreground = isError ? ErrorColor : StatusColor;
    }

    private static bool IsPlaybackError(Exception ex) =>
        ex is ExternalException or DllNotFoundException or EntryPointNotFoundException
            or BadImageFormatException or InvalidOperationException or ArgumentException
            or NotImplementedException || WallpaperLibrary.IsStorageError(ex);

    private static string PlaybackError(Exception ex) => ex switch
    {
        DllNotFoundException or BadImageFormatException or EntryPointNotFoundException =>
            "无法加载播放器组件，请检查程序目录。",
        InvalidDataException => ex.Message,
        _ => $"无法播放此视频，请检查文件和编码（0x{ex.HResult:X8}）。",
    };

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        backupTimer.Stop();
        usageRefresh.Stop();
        overviewClock.Stop();
        StopReminders();
        quickTodoWindow?.Close();
        usage.Changed -= UsageStateChanged;
        todo.Changed -= PresentTodos;
        usage.AppUsed -= appIcons.Observe;
        windowLifetime.Cancel();
        windowLifetime.Dispose();
        StopPreview();
        ReleaseDesktopPlayback();
        recoveryTimer.Stop();
        sourceTimer.Stop();
        SaveSettings();
        Preview.SurfaceResized -= ResizePreview;
        desktopTimer.Tick -= OnDesktopTick;
        recoveryTimer.Tick -= OnRecoveryTick;
        sourceTimer.Tick -= OnSourceTick;
        base.OnClosed(e);
    }
}
