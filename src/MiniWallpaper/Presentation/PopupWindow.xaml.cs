using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MiniWallpaper.Presentation;

public partial class PopupWindow : Window
{
    internal PopupWindow(string title, Window? owner, double width = 420)
    {
        InitializeComponent();
        Title = title;
        Width = width;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        if (owner is not null)
            Owner = owner;
        Loaded += (_, _) => InitialFocus?.Focus();
    }

    internal FrameworkElement? InitialFocus { get; set; }
    internal event Action? AcceptRequested;

    internal void SetActions(string accept, bool destructive = false, bool cancel = true, bool acceptOnEnter = true)
    {
        Actions.Visibility = Visibility.Visible;
        AcceptButton.Content = accept;
        AcceptButton.Style = (Style)FindResource(destructive ? "DangerButton" : "AccentButton");
        AcceptButton.IsDefault = acceptOnEnter;
        CancelButton.Visibility = cancel ? Visibility.Visible : Visibility.Collapsed;
        CancelButton.IsDefault = cancel && !acceptOnEnter;
        InitialFocus = cancel && !acceptOnEnter ? CancelButton : AcceptButton;
    }

    internal static bool Confirm(Window owner, string title, string message, string action, bool destructive = false)
    {
        var popup = new PopupWindow(title, owner) { Body = { Content = Describe(title, message) } };
        popup.SetActions(action, destructive, acceptOnEnter: false);
        return popup.ShowDialog() == true;
    }

    internal static void Alert(string title, string message)
    {
        var popup = new PopupWindow(title, null) { Body = { Content = Describe(title, message) } };
        popup.SetActions("关闭", cancel: false);
        popup.ShowDialog();
    }

    internal static StackPanel Describe(string title, string message)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 0),
            Foreground = (Brush)Application.Current.FindResource("SecondaryInkBrush"),
        });
        return panel;
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        if (InterfaceMotion.Enabled && Content is UIElement panel)
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(.78, 1, (Duration)FindResource("SurfaceTransition")));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }

    private void ClosePopup(object sender, RoutedEventArgs e) => Close();
    private void AcceptPopup(object sender, RoutedEventArgs e)
    {
        if (AcceptRequested is { } accept)
            accept();
        else
            DialogResult = true;
    }
}
