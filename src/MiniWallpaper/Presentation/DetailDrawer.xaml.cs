using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MiniWallpaper.Presentation;

public partial class DetailDrawer : UserControl
{
    private IInputElement? returnFocus;
    private bool closing;
    private int transition;
    internal event Action? Dismissed;
    internal bool IsOpen => Visibility == Visibility.Visible && !closing;

    public DetailDrawer() => InitializeComponent();

    internal void Open(string title, FrameworkElement content)
    {
        if (IsOpen)
            return;
        var reopening = closing;
        var offset = reopening ? Slide.X : 66;
        var opacity = reopening ? DrawerPanel.Opacity : .65;
        var shade = reopening ? Shade.Opacity : 0;
        closing = false;
        transition++;
        StopAnimations();
        DrawerPanel.IsHitTestVisible = true;
        SetContent(title, content, animate: false);
        Visibility = Visibility.Visible;
        returnFocus = Keyboard.FocusedElement;
        CloseButton.Focus();
        if (InterfaceMotion.Enabled)
        {
            Slide.BeginAnimation(TranslateTransform.XProperty, InterfaceMotion.Ease(offset, 0, 285));
            DrawerPanel.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(opacity, 1, 285));
            Shade.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(shade, .20, 285));
        }
    }

    internal void SetContent(string title, FrameworkElement content, bool animate = true)
    {
        if (Body.IsKeyboardFocusWithin)
            CloseButton.Focus();
        Heading.Text = title;
        Body.Content = content;
        Scroll.ScrollToTop();
        if (animate && InterfaceMotion.Enabled)
            Body.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(.66, 1, 170));
    }

    internal void SetEditorFooter(FrameworkElement? actions, bool linked)
    {
        Footer.Content = actions;
        Shade.Visibility = linked ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void Dismiss(bool animate = true)
    {
        if (!IsOpen)
        {
            if (closing && !animate)
                FinishMotion();
            return;
        }
        closing = true;
        var ticket = ++transition;
        DrawerPanel.IsHitTestVisible = false;
        Dismissed?.Invoke();
        if (returnFocus is { } target)
            Keyboard.Focus(target);
        returnFocus = null;
        if (!animate || !InterfaceMotion.Enabled)
        {
            FinishMotion();
            return;
        }
        var exit = InterfaceMotion.Ease(Slide.X, 72, 250);
        exit.Completed += (_, _) =>
        {
            if (ticket == transition)
                FinishMotion();
        };
        Slide.BeginAnimation(TranslateTransform.XProperty, exit);
        DrawerPanel.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(DrawerPanel.Opacity, 0, 250));
        Shade.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(Shade.Opacity, 0, 250));
    }

    internal void FinishMotion()
    {
        if (closing)
        {
            transition++;
            closing = false;
            Visibility = Visibility.Collapsed;
            Body.Content = null;
        }
        StopAnimations();
    }

    private void StopAnimations()
    {
        Slide.BeginAnimation(TranslateTransform.XProperty, null);
        DrawerPanel.BeginAnimation(OpacityProperty, null);
        Shade.BeginAnimation(OpacityProperty, null);
        Body.BeginAnimation(OpacityProperty, null);
    }

    private void CloseClicked(object sender, RoutedEventArgs e) => Dismiss();

    private void OutsideClicked(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        Dismiss();
    }
}
