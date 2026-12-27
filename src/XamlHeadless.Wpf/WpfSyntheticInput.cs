using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using XamlHeadless.Core;

namespace XamlHeadless.Wpf;

/// <summary>
/// Dispatches synthetic pointer, focus, and keyboard activation interactions against mounted
/// headless WPF elements so real EventTriggers, VisualStateManager groups, and ButtonBase clicks execute.
/// </summary>
public static class WpfSyntheticInput
{
    private static readonly MethodInfo? ButtonOnClickMethod =
        typeof(ButtonBase).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic);

    public static void Apply(FrameworkElement element, SyntheticInteractionKind kind)
    {
        switch (kind)
        {
            case SyntheticInteractionKind.PointerOver:
                VisualStateManager.GoToState(element, "MouseOver", useTransitions: false);
                VisualStateManager.GoToState(element, "PointerOver", useTransitions: false);
                RaiseMouseEvent(element, Mouse.MouseEnterEvent);
                break;

            case SyntheticInteractionKind.Pressed:
                VisualStateManager.GoToState(element, "Pressed", useTransitions: false);
                RaiseMouseButtonEvent(element, UIElement.MouseLeftButtonDownEvent, MouseButton.Left);
                break;

            case SyntheticInteractionKind.Focused:
                element.Focusable = true;
                element.Focus();
                VisualStateManager.GoToState(element, "Focused", useTransitions: false);
                break;

            case SyntheticInteractionKind.KeyActivate:
                if (element.IsEnabled && element is ButtonBase btn)
                {
                    ButtonOnClickMethod?.Invoke(btn, null);
                }
                else if (element.IsEnabled && element is Control)
                {
                    RaiseKeyEvent(element, Keyboard.KeyDownEvent, Key.Space);
                    RaiseKeyEvent(element, Keyboard.KeyUpEvent, Key.Space);
                }
                break;

            case SyntheticInteractionKind.Normal:
            default:
                RaiseMouseButtonEvent(element, UIElement.MouseLeftButtonUpEvent, MouseButton.Left);
                RaiseMouseEvent(element, Mouse.MouseLeaveEvent);
                if (element.IsFocused)
                    Keyboard.ClearFocus();
                VisualStateManager.GoToState(element, "Unfocused", useTransitions: false);
                VisualStateManager.GoToState(element, "Normal", useTransitions: false);
                break;
        }
    }

    private static void RaiseMouseEvent(FrameworkElement element, RoutedEvent routedEvent)
    {
        try
        {
            var device = Mouse.PrimaryDevice;
            if (device is null) return;
            var args = new MouseEventArgs(device, Environment.TickCount) { RoutedEvent = routedEvent, Source = element };
            element.RaiseEvent(args);
        }
        catch { }
    }

    private static void RaiseMouseButtonEvent(FrameworkElement element, RoutedEvent routedEvent, MouseButton button)
    {
        try
        {
            var device = Mouse.PrimaryDevice;
            if (device is null) return;
            var args = new MouseButtonEventArgs(device, Environment.TickCount, button) { RoutedEvent = routedEvent, Source = element };
            element.RaiseEvent(args);
        }
        catch { }
    }

    private static void RaiseKeyEvent(FrameworkElement element, RoutedEvent routedEvent, Key key)
    {
        try
        {
            var device = Keyboard.PrimaryDevice;
            var source = PresentationSource.FromVisual(element);
            if (device is null || source is null) return;
            var args = new KeyEventArgs(device, source, Environment.TickCount, key) { RoutedEvent = routedEvent, Source = element };
            element.RaiseEvent(args);
        }
        catch { }
    }
}
