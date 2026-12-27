using System.Reflection;
using Microsoft.Maui.Controls;
using XamlHeadless.Core;

namespace XamlHeadless.Maui;

/// <summary>
/// Dispatches synthetic pointer, focus, tap, and button activation interactions against mounted
/// headless .NET MAUI views so GestureRecognizers, VisualStateManager states, and Clicked handlers execute.
/// </summary>
public static class MauiSyntheticInput
{
    private static readonly MethodInfo? PointerSendEntered =
        typeof(PointerGestureRecognizer).GetMethod("SendPointerEntered", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly MethodInfo? PointerSendExited =
        typeof(PointerGestureRecognizer).GetMethod("SendPointerExited", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly MethodInfo? PointerSendPressed =
        typeof(PointerGestureRecognizer).GetMethod("SendPointerPressed", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly MethodInfo? PointerSendReleased =
        typeof(PointerGestureRecognizer).GetMethod("SendPointerReleased", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
    private static readonly MethodInfo? TapSendTapped =
        typeof(TapGestureRecognizer).GetMethod("SendTapped", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

    public static void Apply(VisualElement element, SyntheticInteractionKind kind)
    {
        switch (kind)
        {
            case SyntheticInteractionKind.PointerOver:
                InvokePointerGesture(element, PointerSendEntered);
                HeadlessMauiEngine.GoToVisualState(element, "PointerOver");
                break;

            case SyntheticInteractionKind.Pressed:
                if (element is IButtonController btnPress)
                    btnPress.SendPressed();
                InvokePointerGesture(element, PointerSendPressed);
                HeadlessMauiEngine.GoToVisualState(element, "Pressed");
                break;

            case SyntheticInteractionKind.Focused:
                element.Focus();
                HeadlessMauiEngine.GoToVisualState(element, "Focused");
                break;

            case SyntheticInteractionKind.KeyActivate:
                if (!element.IsEnabled)
                    break;
                if (element is IButtonController btnClick)
                {
                    btnClick.SendReleased();
                    btnClick.SendClicked();
                }
                else if (element is CheckBox cb)
                {
                    cb.IsChecked = !cb.IsChecked;
                }
                else if (element is Switch sw)
                {
                    sw.IsToggled = !sw.IsToggled;
                }
                else
                {
                    InvokeTapGesture(element);
                }
                break;

            case SyntheticInteractionKind.Normal:
            default:
                if (element is IButtonController btnRel)
                    btnRel.SendReleased();
                InvokePointerGesture(element, PointerSendReleased);
                InvokePointerGesture(element, PointerSendExited);
                element.Unfocus();
                HeadlessMauiEngine.GoToVisualState(element, "Normal");
                break;
        }
    }

    private static void InvokePointerGesture(VisualElement element, MethodInfo? method)
    {
        if (method is null || element is not View view)
            return;
        foreach (var gr in view.GestureRecognizers)
        {
            if (gr is PointerGestureRecognizer pgr)
            {
                try
                {
                    var parms = method.GetParameters();
                    object?[] args = parms.Length switch
                    {
                        1 => [element],
                        2 => [element, null],
                        3 => [element, null, null],
                        _ => new object?[parms.Length]
                    };
                    if (parms.Length > 0 && parms[0].ParameterType.IsInstanceOfType(element))
                        args[0] = element;
                    method.Invoke(pgr, args);
                }
                catch { }
            }
        }
    }

    private static void InvokeTapGesture(VisualElement element)
    {
        if (element is not View view)
            return;
        foreach (var gr in view.GestureRecognizers)
        {
            if (gr is TapGestureRecognizer tgr)
            {
                try
                {
                    if (TapSendTapped is not null)
                    {
                        var parms = TapSendTapped.GetParameters();
                        object?[] args = new object?[parms.Length];
                        if (parms.Length > 0 && parms[0].ParameterType.IsInstanceOfType(element))
                            args[0] = element;
                        TapSendTapped.Invoke(tgr, args);
                    }
                    else if (tgr.Command?.CanExecute(tgr.CommandParameter) == true)
                    {
                        tgr.Command.Execute(tgr.CommandParameter);
                    }
                }
                catch { }
            }
        }
    }
}
