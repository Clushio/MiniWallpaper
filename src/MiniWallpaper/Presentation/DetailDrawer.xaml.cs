using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MiniWallpaper.Presentation;

public partial class DetailDrawer : UserControl
{
    private IInputElement? returnFocus;
    internal event Action? Dismissed;

    public DetailDrawer() => InitializeComponent();

    internal void Open(string title, FrameworkElement content)
    {
        var entering = Visibility != Visibility.Visible;
        Heading.Text = title;
        SetContent(content);
        Visibility = Visibility.Visible;
        if (!entering)
            return;
        returnFocus = Keyboard.FocusedElement;
        CloseButton.Focus();
        if (SystemParameters.ClientAreaAnimation)
        {
            var duration = (Duration)FindResource("SurfaceTransition");
            var translation = new TranslateTransform();
            RenderTransform = translation;
            translation.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(125, 0, duration)
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            });
            BeginAnimation(OpacityProperty, new DoubleAnimation(.45, 1, duration));
        }
    }

    internal void SetContent(FrameworkElement content)
    {
        Body.Content = content;
        Scroll.ScrollToTop();
    }

    internal void Dismiss()
    {
        if (Visibility != Visibility.Visible)
            return;
        Visibility = Visibility.Collapsed;
        Body.Content = null;
        Dismissed?.Invoke();
        if (returnFocus is { } target)
            Keyboard.Focus(target);
        returnFocus = null;
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => Dismiss();
}
