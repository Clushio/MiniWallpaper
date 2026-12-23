using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MiniWallpaper.Usage;
using MiniWallpaper.Presentation;

namespace MiniWallpaper;

public partial class MainWindow
{
    private enum AppPage { Home, Usage, Todo, Categories, Wallpaper, Settings }
    private readonly UsageService usage;
    private readonly ApplicationIcons appIcons;
    private readonly DispatcherTimer usageRefresh = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(5) };
    private AppPage appPage;
    private int usageDays = 1;
    private bool usageUiReady;
    private bool updatingUsageControls;
    private bool usageReading;
    private bool refreshUsageAgain;
    private bool applyingSuggestions;
    private bool usageClosing;
    private bool usageClosed;
    private UsageReport? currentUsageReport;
    private const string AllApps = "*", ClassifiedApps = ":classified", ExcludedApps = ":excluded";
    private CategoryChoice[] categoryChoices = [];
    private IReadOnlyList<UsageRow> catalogRows = [];
    private ComboBox? openCategoryPicker;
    private sealed record CategoryChoice(string Id, string Name, Brush? Color = null)
    {
        public override string ToString() => Name;
    }

    private sealed record UsageRow(UsageApp App, string Initial, ApplicationIcons.Entry AppIcon, string CategoryName,
        Brush Color, TimeSpan Duration, UsageCategory? Suggestion = null)
    {
        public string Name => App.Name;
        public string Time => UsageChart.FormatDuration(Duration);
        public CategoryChoice[] Choices { get; init; } = [];
        public string CategoryId => App.CategoryId ?? "";
        public string? CatalogNote => App.Excluded ? "已排除" : Suggestion is { } suggestion ? $"建议 {suggestion.Name}" : null;
    }

    private void ConfigureUsageUi()
    {
        usageUiReady = true;
        Activated += (_,_) => UpdateHomeMotion();
        Deactivated += (_,_) => UpdateHomeMotion();
        appPage = AppPage.Home;
        ConfigureHomePage();
        ConfigureDetailDrawer();
        usage.Changed += UsageStateChanged;
        usageRefresh.Tick += (_, _) =>
        {
            if (appPage != AppPage.Home || usage.IsSampling || homeData is null)
                RequestUsageRefresh();
        };
        overviewClock.Tick += (_, _) => RefreshOverviewClock();
        IsVisibleChanged += (_, _) => UpdateUsageRefresh();
        StateChanged += (_, _) => UpdateUsageRefresh();
        UsageDataPath.Text = Path.GetDirectoryName(usage.DataPath);
        UsageStateChanged();
    }

    private async Task StartUsageAsync()
    {
        todoLoad = LoadTodosAsync();
        StartReminders();
        await Task.WhenAll(usage.InitializeAsync(), todoLoad);
        if (!closed)
        {
            RequestUsageRefresh();
            CheckReminders();
            await SaveBackupAsync(true);
        }
    }

    private void NavigatePage(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string route } || !Enum.TryParse<AppPage>(route, out var target))
            return;
        if (target == AppPage.Home && appPage == AppPage.Home && !UsageDrawer.IsOpen && homeData?.Current.Range.Days == HomePage.Days)
        {
            HomePage.PlayEntrance(firstVisit: false);
            return;
        }
        SwitchPage(target);
    }

    private void SwitchPage(AppPage target)
    {
        if (target == AppPage.Settings)
        {
            ShowPreferences();
            return;
        }
        if (appPage == AppPage.Wallpaper && target != AppPage.Wallpaper)
            StopPreview();
        if (appPage != target)
        {
            UsageDrawer.Dismiss(animate: false);
            if (target == AppPage.Home && homeTransition != HomeTransition.FirstVisit)
                homeTransition = HomeTransition.Return;
        }
        appPage = target;
        HomePage.Visibility = target == AppPage.Home ? Visibility.Visible : Visibility.Collapsed;
        TodoPage.Visibility = target == AppPage.Todo ? Visibility.Visible : Visibility.Collapsed;
        UsagePage.Visibility = target == AppPage.Usage ? Visibility.Visible : Visibility.Collapsed;
        CategoriesPage.Visibility = target == AppPage.Categories ? Visibility.Visible : Visibility.Collapsed;
        WallpaperPage.Visibility = target == AppPage.Wallpaper ? Visibility.Visible : Visibility.Collapsed;
        if (target == AppPage.Usage)
            UpdateUsagePeriodLabel(UsagePeriod);
        if (target == AppPage.Todo)
            PresentTodos();
        if (target != AppPage.Home && InterfaceMotion.Enabled)
        {
            FrameworkElement page = target switch
            {
                AppPage.Usage => UsagePage, AppPage.Todo => TodoPage, AppPage.Categories => CategoriesPage, _ => WallpaperPage,
            };
            page.BeginAnimation(OpacityProperty, new DoubleAnimation(.8, 1, (Duration)FindResource("SurfaceTransition")));
        }
        UpdateUsageRefresh();
    }

    private void UpdateHomeMotion()
    {
        if (!usageUiReady || closed) return;
        HomePage.ConfigureScene(settings,IsVisible && WindowState != WindowState.Minimized && appPage == AppPage.Home,IsActive);
    }

    private void UpdateUsageRefresh()
    {
        if (!usageUiReady || closed)
            return;
        var visible = IsVisible && WindowState != WindowState.Minimized;
        UpdateHomeMotion();
        if (visible && appPage is AppPage.Home or AppPage.Usage or AppPage.Todo)
        {
            RefreshOverviewClock();
            overviewClock.Start();
        }
        else
            overviewClock.Stop();

        if (visible && appPage is AppPage.Home or AppPage.Usage or AppPage.Categories)
        {
            if(appPage!=AppPage.Home) usageRefresh.Interval=TimeSpan.FromSeconds(5);
            usageRefresh.Start();
            RequestUsageRefresh();
        }
        else
            usageRefresh.Stop();
    }

    private void UsageStateChanged()
    {
        if (closed)
            return;
        if (usage.Busy) { yearRevision++; annualAsOf=default; }
        var preference = usage.Preferences.Recording;
        var action = usage.Error is not null ? "重试记录" : usage.PrivacyMode ? "退出隐私模式" : preference switch
        {
            RecordingPreference.Off => "开始记录",
            RecordingPreference.Paused => "继续记录",
            _ => "暂停记录",
        };
        UpdateRailRecording(preference, action);
        UpdateTrayRecording();
        UsageSettingsToggle.Content = action;
        UsageToggle.IsEnabled = UsageStartButton.IsEnabled = UsageSettingsToggle.IsEnabled = !usage.Busy;
        UsageError.Text = usage.Error ?? "";
        UsageError.Visibility = usage.Error is null ? Visibility.Collapsed : Visibility.Visible;
        UsageSettingsStatus.Text = usage.Error ?? usage.State;
        HomePage.FirstUse.Visibility = preference == RecordingPreference.Off ? Visibility.Visible : Visibility.Collapsed;
        HomePage.StartButton.IsEnabled = !usage.Busy;
        HomePage.StartButton.Content = action;
        HomePage.ReadError.Text = usage.Error ?? "";
        HomePage.ReadError.Visibility = usage.Error is null ? Visibility.Collapsed : Visibility.Visible;
        UpdateUsageEmpty();
        UpdateChoices();
        updatingUsageControls = true;
        UsageIdleChoice.SelectedIndex = usage.Preferences.IdleMinutes switch { 1 => 0, 5 => 2, _ => 1 };
        updatingUsageControls = false;
        UsageIdleChoice.IsEnabled = !usage.Busy;
        UpdatePrivacyControls();
        RefreshSelectionActions();
        if (!usage.Busy && usageRefresh.IsEnabled)
            RequestUsageRefresh();
    }

    private void UpdateUsageEmpty()
    {
        var firstUse = usage.Preferences.Recording == RecordingPreference.Off;
        UsageStartButton.Visibility = firstUse ? Visibility.Visible : Visibility.Collapsed;
        UsageIntro.Visibility = firstUse ? Visibility.Visible : Visibility.Collapsed;
        UsageEmpty.Text = firstUse ? "开启后，这里会显示你的使用时间。" : "这个时段暂无活跃记录。";
        UsageEmptyPanel.Visibility = usageDays != UsageRange.MonthDays
            && (currentUsageReport is null || currentUsageReport.Total == TimeSpan.Zero)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateChoices()
    {
        var choices = new[] { new CategoryChoice("", "未分类", UsageChart.ColorFor(null)) }
            .Concat(usage.Categories.Select(c => new CategoryChoice(c.Id, c.Name, UsageChart.ColorFor(c)))).ToArray();
        if (categoryChoices.SequenceEqual(choices))
            return;
        updatingUsageControls = true;
        var filter = CategoryFilter.SelectedValue as string ?? AllApps;
        var assigned = CategoryAssignment.SelectedValue as string ?? "";
        var managed = ManageCategoryChoice.SelectedValue as string;
        categoryChoices = choices;
        CategoryChoice[] filters =
        [
            new(AllApps, "全部"), new("", "未分类"), new(ClassifiedApps, "已分类"), new(ExcludedApps, "已排除"),
            .. choices.Skip(1),
        ];
        CategoryFilter.ItemsSource = filters;
        CategoryFilter.SelectedValue = filters.Any(c => c.Id == filter) ? filter : AllApps;
        CategoryAssignment.ItemsSource = choices;
        CategoryAssignment.SelectedValue = choices.Any(c => c.Id == assigned) ? assigned : "";
        ManageCategoryChoice.ItemsSource = choices.Skip(1);
        ManageCategoryChoice.SelectedValue = choices.Any(c => c.Id == managed) ? managed : choices.Skip(1).FirstOrDefault()?.Id;
        updatingUsageControls = false;
    }

    private async void RequestUsageRefresh()
    {
        if (!usageUiReady || closed || usageClosing || appPage is not (AppPage.Home or AppPage.Usage or AppPage.Categories))
            return;
        if (!IsVisible || WindowState == WindowState.Minimized) return;
        if (usageReading)
        {
            refreshUsageAgain = true;
            return;
        }

        usageReading = true;
        var requested = appPage;
        var range = requested == AppPage.Categories ? UsageRange.Current(7, DateTimeOffset.UtcNow, TimeZoneInfo.Local) : UsagePeriod;
        try
        {
            if (requested == AppPage.Home)
            {
                await RefreshHomeAsync();
                return;
            }
            var report = await usage.ReadReportAsync(range);
            if (closed || appPage != requested || (appPage == AppPage.Usage && range != UsagePeriod))
                return;
            if (requested == AppPage.Usage)
                PresentUsage(report);
            else
                PresentCatalog(report);
        }
        catch (Exception error) when (UsageService.IsStorageError(error))
        {
            if (!closed)
            {
                UsageError.Text = "无法读取本地使用记录。";
                UsageError.Visibility = Visibility.Visible;
                UsageCatalogStatus.Text = "无法读取本地使用记录。";
                HomePage.ReadError.Text = "无法读取本地使用记录。";
                HomePage.ReadError.Visibility = Visibility.Visible;
            }
        }
        finally
        {
            usageReading = false;
            if (refreshUsageAgain)
            {
                refreshUsageAgain = false;
                if (usageRefresh.IsEnabled)
                    RequestUsageRefresh();
            }
        }
    }

    private void PresentUsage(UsageReport report)
    {
        currentUsageReport = report;
        UpdateUsagePeriodLabel(report.Range);
        UpdateOverviewCharts(report);
        DisplayUsageTodos(report);
        UpdateUsageEmpty();
        UsageError.Visibility = usage.Error is null ? Visibility.Collapsed : Visibility.Visible;
        var monthly = usageDays == UsageRange.MonthDays;
        UsageRankingSection.Visibility = monthly ? Visibility.Collapsed : Visibility.Visible;
        if (!monthly)
            ShowUsageRankings(report);
    }

    private UsageRow MakeRow(UsageApp app, UsageCategory? category, TimeSpan duration) =>
        new(app, app.Name.Length == 0 ? "?" : StringInfo.GetNextTextElement(app.Name).ToUpperInvariant(),
            appIcons.Get(app.Key), category?.Name ?? "未分类", UsageChart.ColorFor(category), duration);

    private void PresentCatalog(UsageReport report)
    {
        // A periodic refresh must not replace the row underneath an open menu.
        if (openCategoryPicker is { IsDropDownOpen: true })
            return;
        var durations = report.Rankings.ToDictionary(row => row.App.Key, row => row.Duration);
        var categories = usage.Categories.ToDictionary(category => category.Id);
        catalogRows = usage.Apps.Select(app => MakeRow(app, app.CategoryId is null ? null : categories.GetValueOrDefault(app.CategoryId),
                durations.GetValueOrDefault(app.Key)) with
            {
                Choices = categoryChoices,
                Suggestion = UsageCategorySuggestions.Find(app, categories),
            })
            .OrderByDescending(row => row.Duration).ThenBy(row => row.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        UsageCatalogStatus.Text = usage.Error ?? "";
        var pendingLinks = usage.Suggestions.Count();
        ManageAppLinks.Content = pendingLinks == 0 ? "应用归并" : $"应用归并 · {pendingLinks}";
        FilterUsageCatalog();
    }

    private void FilterUsageCatalog()
    {
        if (!usageUiReady || updatingUsageControls)
            return;
        var search = UsageSearch.Text.Trim();
        var filter = CategoryFilter.SelectedValue as string ?? AllApps;
        var selected = UsageCatalog.SelectedItems.Cast<UsageRow>().Select(row => row.App.Key).ToHashSet();
        var result = catalogRows.Where(row => row.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
            && (filter switch
            {
                AllApps => true,
                ExcludedApps => row.App.Excluded,
                ClassifiedApps => !row.App.Excluded && row.App.CategoryId is not null,
                "" => !row.App.Excluded && row.App.CategoryId is null,
                _ => row.App.CategoryId == filter,
            })).ToArray();
        if (!UsageCatalog.Items.Cast<UsageRow>().SequenceEqual(result))
        {
            UsageCatalog.ItemsSource = result;
            foreach (var row in result.Where(row => selected.Contains(row.App.Key)))
                UsageCatalog.SelectedItems.Add(row);
        }

        CatalogEmpty.Visibility = result.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        CatalogEmpty.Text = catalogRows.Count == 0 ? "记录应用使用后，可以在这里归类。" : "没有匹配的应用。";
        RefreshSelectionActions();
    }

    private void RefreshSelectionActions()
    {
        var count = UsageCatalog.SelectedItems.Count;
        AssignCategoryButton.IsEnabled = !usage.Busy && count > 0;
        UsageDetailsButton.IsEnabled = !usage.Busy && count == 1;
        UsageSelection.Text = count == 0 ? "按住 Ctrl 或 Shift 多选" : $"已选 {count} 个应用";
        var suggestions = catalogRows.Count(row => row.Suggestion is not null);
        ApplyUsageSuggestions.Visibility = suggestions > 0 ? Visibility.Visible : Visibility.Collapsed;
        ApplyUsageSuggestions.Content = $"采纳 {suggestions} 条建议";
        ApplyUsageSuggestions.IsEnabled = !usage.Busy && !applyingSuggestions;
    }

    private void UsageFilterChanged(object sender, RoutedEventArgs e)
    {
        if (!usageUiReady || updatingUsageControls)
            return;
        if (CategoryFilter.SelectedIndex < 0 && CategoryFilter.HasItems)
            CategoryFilter.SelectedIndex = 0;
        else
            FilterUsageCatalog();
    }

    private void UsageSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (usageUiReady)
            RefreshSelectionActions();
    }

    private void UsageRangeChanged(object sender, RoutedEventArgs e)
    {
        usageDays = ReferenceEquals(sender, UsageMonth) ? UsageRange.MonthDays
            : ReferenceEquals(sender, UsageWeek) ? UsageRange.WeekDays : 1;
        RequestUsageRefresh();
    }

    private async void ToggleUsage(object sender, RoutedEventArgs e)
    {
        RegisterDesktopSessionNotifications();
        await ToggleUsageRecordingAsync();
    }

    private async void UsageIdleChanged(object sender, SelectionChangedEventArgs e)
    {
        if (usageUiReady && !updatingUsageControls && UsageIdleChoice.SelectedIndex >= 0)
            await usage.SetIdleAsync(new[] { 1, 3, 5 }[UsageIdleChoice.SelectedIndex]);
    }

    private void RowCategoryOpened(object sender, EventArgs e) => openCategoryPicker = (ComboBox)sender;

    private void RowCategoryClosed(object sender, EventArgs e)
    {
        if (ReferenceEquals(openCategoryPicker, sender))
            openCategoryPicker = null;
    }

    private void RowCategoryMouseWheel(object sender, MouseWheelEventArgs e)
    {
        // Scroll the catalog without changing the focused row's category.
        if (sender is ComboBox { IsDropDownOpen: false, IsKeyboardFocusWithin: true } picker
            && VisualTreeHelper.GetParent(picker) is UIElement parent)
        {
            e.Handled = true;
            parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = Mouse.MouseWheelEvent });
        }
    }

    private async void RowCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        e.Handled = true;
        if (sender is not ComboBox { IsLoaded: true, DataContext: UsageRow row, SelectedValue: string id } picker
            || row.CategoryId == id || (!picker.IsDropDownOpen && !picker.IsKeyboardFocusWithin))
            return;

        if (!usage.Busy && !applyingSuggestions)
            await usage.AssignCategoryAsync([row.App], id.Length == 0 ? null : id);

        if (ReferenceEquals(picker.DataContext, row) && usage.Apps.FirstOrDefault(a => a.Key == row.App.Key) is { } app
            && app.CategoryId == row.App.CategoryId)
            picker.GetBindingExpression(ComboBox.SelectedValueProperty)?.UpdateTarget();
    }

    private async void AssignUsageCategory(object sender, RoutedEventArgs e)
    {
        var selected = UsageCatalog.SelectedItems.Cast<UsageRow>().Select(row => row.App).ToArray();
        if (selected.Length > 0 && CategoryAssignment.SelectedValue is string id)
            await usage.AssignCategoryAsync(selected, id.Length == 0 ? null : id);
    }

    private async void ApplySuggestedCategories(object sender, RoutedEventArgs e)
    {
        if (usage.Busy || applyingSuggestions)
            return;

        applyingSuggestions = true;
        RefreshSelectionActions();
        try
        {
            var categories = usage.Categories.ToDictionary(category => category.Id);
            var groups = usage.Apps.Select(app => (App: app, Suggestion: UsageCategorySuggestions.Find(app, categories)))
                .Where(row => row.Suggestion is not null).GroupBy(row => row.Suggestion!.Id).ToArray();
            foreach (var group in groups)
            {
                await usage.AssignCategoryAsync(group.Select(row => row.App).ToArray(), group.Key);
                if (usage.Error is not null)
                    break;
            }
            RequestUsageRefresh();
        }
        finally
        {
            applyingSuggestions = false;
            RefreshSelectionActions();
        }
    }

    private void ToggleCategoryManagement(object sender, RoutedEventArgs e) =>
        ManageCategoriesPanel.Visibility = ManageCategoriesPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;

    private async void AddUsageCategory(object sender, RoutedEventArgs e) => await EditCategoryAsync(null);
    private async void RenameUsageCategory(object sender, RoutedEventArgs e)
    {
        if (usage.Categories.FirstOrDefault(c => c.Id == ManageCategoryChoice.SelectedValue as string) is { } category)
            await EditCategoryAsync(category);
    }

    private async Task EditCategoryAsync(UsageCategory? category)
    {
        var settings = PromptCategorySettings(category);
        if (settings is null)
            return;
        var updated = new UsageCategory(category?.Id ?? Guid.NewGuid().ToString("N"), settings.Value.Name, settings.Value.Color);
        await usage.SaveCategoryAsync(updated);
        ManageCategoryChoice.SelectedValue = updated.Id;
    }

    private (string Name, int Color)? PromptCategorySettings(UsageCategory? category) =>
        PromptLabel(this, category?.Name, category?.ColorIndex, false, usage.Categories
            .Where(item => item.Id != category?.Id).Select(item => (item.Name, item.ColorIndex)));

    private (string Name, int Color)? PromptLabel(Window owner, string? original, int? color, bool tag,
        IEnumerable<(string Name, int ColorIndex)> existing)
    {
        var kind = tag ? "标签" : "分类";
        var dialog = new PopupWindow((original is null ? "新建" : "编辑") + kind, owner, 380);
        var body = new StackPanel();
        var name = new TextBox { Style = (Style)FindResource("FlatField"), Text = original ?? "", MaxLength = 45 };
        body.Children.Add(CategoryLabel(kind + "名称"));
        body.Children.Add(name);
        if (!tag) body.Children.Add(CategoryLabel("分类颜色"));
        var palette = new ComboBox { Style = (Style)FindResource("UsageCombo") };
        var colors = new[] { "蓝色", "绿色", "红色", "橙色", "紫色", "青色", "粉色", "黄绿色" };
        for (var index = 0; index < UsageChart.PaletteSize; index++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 9, Height = 9, Fill = UsageChart.ColorAt(index), Margin = new(0, 0, 7, 0) });
            row.Children.Add(new TextBlock { Text = colors[index] });
            palette.Items.Add(new ComboBoxItem { Content = row, Tag = index, ToolTip = colors[index] });
        }
        var occupied = existing.ToLookup(item => (int)((uint)item.ColorIndex % (uint)UsageChart.PaletteSize));
        palette.SelectedIndex = color is null
            ? Enumerable.Range(0, UsageChart.PaletteSize).MinBy(index => occupied[index].Count())
            : (int)((uint)color.Value % (uint)UsageChart.PaletteSize);
        if (!tag) body.Children.Add(palette);
        var validation = CategoryLabel("");
        validation.Foreground = (Brush)FindResource("DangerInkBrush");
        body.Children.Add(validation);
        dialog.Body.Content = body;
        dialog.SetActions("保存");
        dialog.InitialFocus = name;
        dialog.Loaded += (_, _) => name.SelectAll();
        name.TextChanged += (_, _) => Validate();
        Validate();
        return dialog.ShowDialog() == true ? (name.Text.Trim(), palette.SelectedIndex) : null;

        TextBlock CategoryLabel(string text) => new()
        {
            Text = text, Style = (Style)FindResource("SettingsHint"), Margin = new(0, 9, 0, 5),
        };

        void Validate()
        {
            var text = name.Text.Trim();
            var duplicate = (!tag && text == "未分类") || existing.Any(item =>
                string.Equals(text, item.Name, StringComparison.OrdinalIgnoreCase));
            validation.Text = duplicate ? $"此名称已用于其他{kind}。" : "";
            dialog.AcceptButton.IsEnabled = text.Length > 0 && !duplicate;
        }
    }

    private async void DeleteUsageCategory(object sender, RoutedEventArgs e)
    {
        if (usage.Categories.FirstOrDefault(c => c.Id == ManageCategoryChoice.SelectedValue as string) is { } category
            && PopupWindow.Confirm(this, $"删除「{category.Name}」", "其中的应用会归到未分类。", "删除分类", destructive: true))
            await usage.DeleteCategoryAsync(category.Id);
    }

    private void ViewUsageApp(object sender, RoutedEventArgs e)
    {
        var row = (sender as FrameworkElement)?.DataContext switch
        {
            RankedUsageRow rank => rank.Application,
            UsageRow application => application,
            _ => UsageCatalog.SelectedItem as UsageRow,
        };
        if (row is not null && !usage.Busy)
            ShowApplicationDetail(row.App, appPage == AppPage.Usage ? UsagePeriod : null);
    }

    private async void ClearUsageHistory(object sender, RoutedEventArgs e)
    {
        if (!PopupWindow.Confirm(Window.GetWindow((DependencyObject)sender) ?? this, "清除使用记录",
            "将清除所有应用使用时长。应用分类和记录设置会保留。", "清除记录", destructive: true))
            return;
        await usage.ClearAsync();
        if (usage.Error is null)
            UsageDataStatus.Text = "已清除使用记录。";
    }

    private async void FinishUsageClose()
    {
        if (usageClosing)
            return;
        usageClosing = true;
        settingsWindow?.Close();
        usageRefresh.Stop();
        await usage.ShutdownAsync();
        usageClosed = true;
        _ = Dispatcher.BeginInvoke(new Action(Close));
    }
}
