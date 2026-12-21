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

    public DetailDrawer()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateEditorHeight();
    }

    private void UpdateEditorHeight() =>
        DrawerPanel.MinHeight = TaskEditorHost.Content is null ? 0 : Math.Clamp(RenderSize.Height - 20, 0, 575);

    internal void SetLinked(bool linked) => Shade.Visibility = linked ? Visibility.Collapsed : Visibility.Visible;

    internal void Escape()
    {
        if (TaskEditorHost.Content is TodoEditor editor) editor.Escape();
        else Dismiss();
    }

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
        UpdateEditorHeight();
        returnFocus = Keyboard.FocusedElement;
        if (content is not TodoEditor) CloseButton.Focus();
        if (InterfaceMotion.Enabled)
        {
            Slide.BeginAnimation(TranslateTransform.XProperty, InterfaceMotion.Ease(offset, 0, 285));
            DrawerPanel.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(opacity, 1, 285));
            Shade.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(shade, .20, 285));
        }
    }

    internal void SetContent(string title, FrameworkElement content, bool animate = true)
    {
        var editor = content as TodoEditor;
        TaskEditorHost.Content = editor;
        TaskEditorHost.Visibility = editor is null ? Visibility.Collapsed : Visibility.Visible;
        StandardDrawer.Visibility = editor is null ? Visibility.Visible : Visibility.Collapsed;
        DrawerPanel.Width = editor is null ? 410 : 424;
        DrawerPanel.VerticalAlignment = editor is null ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        DrawerPanel.CornerRadius = editor is null ? (CornerRadius)FindResource("PanelRadius") : new(15);
        UpdateEditorHeight();
        if (editor is not null)
        {
            Body.Content = null;
            return;
        }
        if (Body.IsKeyboardFocusWithin)
            CloseButton.Focus();
        Heading.Text = title;
        Body.Content = content;
        Scroll.ScrollToTop();
        if (animate && InterfaceMotion.Enabled)
            Body.BeginAnimation(OpacityProperty, InterfaceMotion.Ease(.66, 1, 170));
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
            TaskEditorHost.Content = null;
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
        if (TaskEditorHost.Content is TodoEditor editor) editor.RequestClose();
        else Dismiss();
    }
}
