using ComicDeck.Core.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ComicDeck.Services;

/// <summary>
/// Translates normalized gamepad actions into WinUI 3 focus movement, control activation,
/// scrolling, and popup/dialog handling so the whole app can be used from the couch.
/// </summary>
public static class GamepadUiNavigator
{
    public static bool HasOpenPopup(XamlRoot? xamlRoot) =>
        xamlRoot is not null && VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot).Count > 0;

    public static DependencyObject? GetActiveSearchRoot(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return null;

        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
        for (var i = popups.Count - 1; i >= 0; i--)
        {
            if (popups[i].Child is { Visibility: Visibility.Visible } child)
                return child;
        }

        return xamlRoot.Content;
    }

    public static bool MoveFocus(XamlRoot? xamlRoot, GamepadDirection direction)
    {
        if (xamlRoot is null || direction == GamepadDirection.None) return false;

        var searchRoot = GetActiveSearchRoot(xamlRoot);
        if (searchRoot is null) return false;

        var focused = FocusManager.GetFocusedElement(xamlRoot) as DependencyObject;

        // If focus is inside a Slider, Left/Right scrubs the value instead of jumping away.
        if (focused is Slider slider && direction is GamepadDirection.Left or GamepadDirection.Right)
        {
            var range = slider.Maximum - slider.Minimum;
            var step = slider.StepFrequency > 0 && slider.StepFrequency < range / 2
                ? slider.StepFrequency
                : Math.Max(1, Math.Round(range * 0.05));
            var delta = direction == GamepadDirection.Right ? step : -step;
            if (slider.FlowDirection == FlowDirection.RightToLeft) delta = -delta;

            slider.Value = Math.Clamp(slider.Value + delta, slider.Minimum, slider.Maximum);
            return true;
        }

        // When nothing inside the active root (or popup) is focused, land on the first focusable item.
        if (focused is null || !IsDescendantOrSelf(searchRoot, focused))
        {
            if (FocusManager.FindFirstFocusableElement(searchRoot) is Control first)
                return first.Focus(FocusState.Keyboard);
            return false;
        }

        var navDir = direction switch
        {
            GamepadDirection.Up => FocusNavigationDirection.Up,
            GamepadDirection.Down => FocusNavigationDirection.Down,
            GamepadDirection.Left => FocusNavigationDirection.Left,
            GamepadDirection.Right => FocusNavigationDirection.Right,
            _ => FocusNavigationDirection.None
        };

        var options = new FindNextElementOptions
        {
            SearchRoot = searchRoot,
            XYFocusNavigationStrategyOverride = XYFocusNavigationStrategyOverride.Projection
        };

        return FocusManager.TryMoveFocus(navDir, options);
    }

    public static bool ActivateFocused(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return false;
        if (FocusManager.GetFocusedElement(xamlRoot) is not UIElement focused) return false;

        // ComboBox dropdown opens nicely on A without needing extra pattern hacks.
        if (focused is ComboBox combo)
        {
            combo.IsDropDownOpen = !combo.IsDropDownOpen;
            return true;
        }

        if (focused is AutoSuggestBox or TextBox)
        {
            focused.Focus(FocusState.Programmatic);
            return true;
        }

        var peer = FrameworkElementAutomationPeer.FromElement(focused)
                   ?? FrameworkElementAutomationPeer.CreatePeerForElement(focused);

        if (peer is not null)
        {
            if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider invoker)
            {
                invoker.Invoke();
                return true;
            }

            if (peer.GetPattern(PatternInterface.Toggle) is IToggleProvider toggler)
            {
                toggler.Toggle();
                return true;
            }

            if (peer.GetPattern(PatternInterface.ExpandCollapse) is IExpandCollapseProvider expander)
            {
                if (expander.ExpandCollapseState == Microsoft.UI.Xaml.Automation.ExpandCollapseState.Expanded)
                    expander.Collapse();
                else
                    expander.Expand();
                return true;
            }

            if (peer.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider selector)
            {
                selector.Select();
                return true;
            }
        }

        // ToggleSwitch inside a SettingsCard or standalone ToggleSwitch.
        if (focused is ToggleSwitch toggle)
        {
            toggle.IsOn = !toggle.IsOn;
            return true;
        }

        return false;
    }

    /// <summary>Opens the nearest descendant ContextFlyout on the focused item (e.g., comic card menu).</summary>
    public static bool OpenContextFlyout(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return false;
        if (FocusManager.GetFocusedElement(xamlRoot) is not DependencyObject focused) return false;

        var target = FindElementWithContextFlyout(focused);
        if (target?.ContextFlyout is not { } flyout) return false;

        flyout.ShowAt(target);
        return true;
    }

    /// <summary>Closes the topmost open flyout, dropdown, or ContentDialog. Returns true if something closed.</summary>
    public static bool CloseTopPopup(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return false;

        var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
        if (popups.Count == 0) return false;

        var top = popups[popups.Count - 1];
        if (FindDescendant<ContentDialog>(top.Child) is { } dialog)
        {
            dialog.Hide();
            return true;
        }

        top.IsOpen = false;
        return true;
    }

    /// <summary>Smoothly scrolls the nearest scrollable view under the active root or focused element.</summary>
    public static bool ScrollActive(XamlRoot? xamlRoot, double horizontalDelta, double verticalDelta, bool disableAnimation = true)
    {
        if (xamlRoot is null) return false;
        if (horizontalDelta == 0 && verticalDelta == 0) return false;

        var scroller = FindScrollableViewer(xamlRoot, horizontalDelta != 0, verticalDelta != 0);
        if (scroller is null) return false;

        var targetX = Math.Clamp(scroller.HorizontalOffset + horizontalDelta, 0, scroller.ScrollableWidth);
        var targetY = Math.Clamp(scroller.VerticalOffset + verticalDelta, 0, scroller.ScrollableHeight);
        scroller.ChangeView(
            horizontalDelta != 0 ? targetX : null,
            verticalDelta != 0 ? targetY : null,
            null,
            disableAnimation);
        return true;
    }

    public static bool FocusFirst(DependencyObject? root)
    {
        if (root is null) return false;
        if (FocusManager.FindFirstFocusableElement(root) is Control first)
            return first.Focus(FocusState.Keyboard);
        return false;
    }

    private static ScrollViewer? FindScrollableViewer(XamlRoot xamlRoot, bool wantX, bool wantY)
    {
        // Prefer an ancestor of the focused element (e.g., Library grid or Settings scroll viewer).
        if (FocusManager.GetFocusedElement(xamlRoot) is DependencyObject focused)
        {
            var current = focused;
            while (current is not null)
            {
                if (current is ScrollViewer sv && CanScroll(sv, wantX, wantY))
                    return sv;
                current = VisualTreeHelper.GetParent(current);
            }
        }

        var root = GetActiveSearchRoot(xamlRoot);
        return root is null ? null : FindDescendantScrollable(root, wantX, wantY);
    }

    private static bool CanScroll(ScrollViewer sv, bool wantX, bool wantY) =>
        (wantX && sv.ScrollableWidth > 0) || (wantY && sv.ScrollableHeight > 0);

    private static ScrollViewer? FindDescendantScrollable(DependencyObject root, bool wantX, bool wantY)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current is ScrollViewer sv && CanScroll(sv, wantX, wantY))
                return sv;

            var count = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(current, i));
        }

        return null;
    }

    private static FrameworkElement? FindElementWithContextFlyout(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (current is FrameworkElement fe && fe.ContextFlyout is not null)
                return fe;

            var count = VisualTreeHelper.GetChildrenCount(current);
            for (var i = 0; i < count; i++)
                queue.Enqueue(VisualTreeHelper.GetChild(current, i));
        }

        return null;
    }

    private static T? FindDescendant<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root is null) return null;
        if (root is T match) return match;

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var found = FindDescendant<T>(VisualTreeHelper.GetChild(root, i));
            if (found is not null) return found;
        }

        return null;
    }

    private static bool IsDescendantOrSelf(DependencyObject ancestor, DependencyObject node)
    {
        var current = node;
        while (current is not null)
        {
            if (ReferenceEquals(current, ancestor)) return true;
            current = VisualTreeHelper.GetParent(current);
        }
        return false;
    }
}
