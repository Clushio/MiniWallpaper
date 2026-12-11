using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using MiniWallpaper.Presentation;
using MiniWallpaper.Todo;

namespace MiniWallpaper;

public partial class MainWindow
{
    private const int QuickTodoHotkeyId = 0x4D58;
    private const uint NoRepeat = 0x4000;
    private bool quickHotkeyRegistered;
    private PopupWindow? quickTodoWindow;
    private CheckBox quickEnabled = null!;
    private TextBox quickShortcut = null!;
    private TextBlock quickStatus = null!;
    private (uint Modifiers, uint Key) pendingShortcut;

    private void ConfigureQuickTodo()
    {
        AddSection(TodoShortcutSettings, "全局快速添加");
        quickEnabled = new CheckBox { Content = "启用全局快捷键", Margin = new(0, 4, 0, 8) };
        TodoShortcutSettings.Children.Add(quickEnabled);
        var line = new DockPanel();
        var save = new Button { Content = "保存快捷键", Style = (Style)FindResource("FlatButton"), Margin = new(8, 0, 0, 0) };
        DockPanel.SetDock(save, Dock.Right);
        line.Children.Add(save);
        quickShortcut = TodoTextField("按下新的快速添加快捷键", "", 48);
        quickShortcut.IsReadOnly = true;
        quickShortcut.ToolTip = "按下修饰键和字母、数字或 F1–F12";
        quickShortcut.PreviewKeyDown += CaptureQuickShortcut;
        line.Children.Add(quickShortcut);
        TodoShortcutSettings.Children.Add(line);
        quickStatus = DrawerNote("");
        TodoShortcutSettings.Children.Add(quickStatus);
        save.Click += (_, _) => SaveQuickShortcut();
        UpdateQuickShortcutFields();
    }

    private void UpdateQuickShortcutFields()
    {
        var options = settings.Todo;
        quickEnabled.IsChecked = options.QuickAddEnabled;
        pendingShortcut = (options.QuickAddModifiers, options.QuickAddKey);
        quickShortcut.Text = ShortcutLabel(pendingShortcut.Modifiers, pendingShortcut.Key);
    }

    private void CaptureQuickShortcut(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape)
            return;
        e.Handled = true;
        var modifiers = (uint)Keyboard.Modifiers;
        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (modifiers > 0 && TodoOptions.IsShortcutKey(virtualKey))
        {
            pendingShortcut = (modifiers, virtualKey);
            quickShortcut.Text = ShortcutLabel(modifiers, virtualKey);
            quickStatus.Text = "";
        }
    }

    private static string ShortcutLabel(uint modifiers, uint key) =>
        ((modifiers & 2) != 0 ? "Ctrl + " : "") + ((modifiers & 1) != 0 ? "Alt + " : "")
        + ((modifiers & 4) != 0 ? "Shift + " : "") + ((modifiers & 8) != 0 ? "Win + " : "")
        + KeyInterop.KeyFromVirtualKey((int)key);

    private void SaveQuickShortcut()
    {
        var old = settings.Todo;
        var desired = old with { QuickAddEnabled = quickEnabled.IsChecked == true,
            QuickAddModifiers = pendingShortcut.Modifiers, QuickAddKey = pendingShortcut.Key };
        if (desired.QuickAddEnabled && desired.QuickAddModifiers == 3 && desired.QuickAddKey == UsageHotkeyKey)
        {
            quickStatus.Text = "此组合键已用于暂停和恢复使用记录。";
            return;
        }
        if (desired != old || (desired.QuickAddEnabled && !quickHotkeyRegistered))
        {
            if (TryRegisterQuickShortcut(desired) is { } error)
            {
                _ = TryRegisterQuickShortcut(old);
                quickStatus.Text = error;
                return;
            }
            ChangeSettings(settings with { Todo = desired });
        }
        quickStatus.Text = settingsDirty ? "暂时无法保存快捷键。" : "快捷键设置已保存。";
    }

    private string? TryRegisterQuickShortcut(TodoOptions options)
    {
        if (mainWindowSource is null)
            return null;
        var hwnd = mainWindowSource.Handle;
        ReleaseQuickShortcut(hwnd);
        if (!options.QuickAddEnabled)
            return null;
        quickHotkeyRegistered = RegisterHotKey(hwnd, QuickTodoHotkeyId, options.QuickAddModifiers | NoRepeat, options.QuickAddKey);
        if (quickHotkeyRegistered)
            return null;
        return Marshal.GetLastPInvokeError() == 1409
            ? "此组合键已被占用，请换一个组合。"
            : "Windows 暂时无法注册此快捷键，仍可从托盘菜单新建。";
    }

    private void ReleaseQuickShortcut(nint hwnd)
    {
        if (quickHotkeyRegistered)
        {
            _ = UnregisterHotKey(hwnd, QuickTodoHotkeyId);
            quickHotkeyRegistered = false;
        }
    }

    private void ShowQuickTodo()
    {
        if (closed || exitRequested)
            return;
        if (quickTodoWindow is { } existing)
        {
            existing.Activate();
            existing.InitialFocus?.Focus();
            return;
        }
        var id = Guid.NewGuid();
        var draft = new TodoDraft("", "", null, null, null, TodoPriority.Medium);
        var popup = new PopupWindow("快速添加待办", null, 460) { Topmost = true };
        quickTodoWindow = popup;
        popup.Closed += (_, _) => quickTodoWindow = null;
        if (WindowChrome.GetWindowChrome(popup) is { } chrome)
        {
            var rounded = (WindowChrome)chrome.Clone();
            rounded.CornerRadius = new(12);
            WindowChrome.SetWindowChrome(popup, rounded);
        }
        var body = new StackPanel();
        var title = TodoTextField("待办名称", "", 160);
        body.Children.Add(DrawerNote("准备做什么？"));
        body.Children.Add(title);
        var schedule = new TodoScheduleEditor(draft, settings.Todo);
        var priority = TodoChoice("优先级", Enum.GetValues<TodoPriority>().Select(PriorityLabel), (int)TodoPriority.Medium);
        schedule.Children.Add(DrawerNote("优先级"));
        schedule.Children.Add(priority);
        body.Children.Add(new Expander { Header = "日期与优先级", Content = schedule, Margin = new(0, 12, 0, 0),
            Foreground = popup.Foreground });
        var feedback = TodoFeedback();
        body.Children.Add(feedback);
        popup.Body.Content = body;
        popup.SetActions("添加待办", cancel: false);
        popup.InitialFocus = title;
        title.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && popup.AcceptButton.IsEnabled)
            {
                e.Handled = true;
                popup.AcceptButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
        popup.AcceptRequested += async () =>
        {
            if (!schedule.ReadTimes(out var start, out var end))
            {
                feedback.Text = "请输入有效时间，例如 09:30。";
                return;
            }
            var item = draft with { Title = title.Text, Date = schedule.Date, Start = start, End = end, Priority = (TodoPriority)priority.SelectedIndex };
            if (item.ValidationError() is { } error)
            {
                feedback.Text = error;
                return;
            }
            popup.AcceptButton.IsEnabled = false;
            var saved = await SaveTodoChangeAsync(() => todo.SaveAsync(id, item), feedback);
            if (saved && popup.IsVisible)
                popup.Close();
            popup.AcceptButton.IsEnabled = true;
        };
        popup.Show();
        popup.Activate();
        title.Focus();
    }
}
