using System.Windows;

namespace Joruvo.App;

/// <summary>
/// The device toolbar lives in a <see cref="System.Windows.Controls.Primitives.Popup"/> so it can
/// cover the swap-chain video surface. A Popup has its own HWND, but its content keeps the WPF
/// logical parent chain (Button → Popup → window), so mouse events raised inside it still tunnel
/// through the mirror window first. The mirror's preview handlers must ignore those events: a
/// toolbar click belongs to the toolbar and must not become a device touch.
/// </summary>
internal static class ControlBarEventFilter
{
    /// <summary>True when <paramref name="source"/> is the container or one of its logical descendants.</summary>
    public static bool IsWithin(DependencyObject container, object? source)
    {
        ArgumentNullException.ThrowIfNull(container);

        for (var current = source as DependencyObject; current is not null;)
        {
            if (ReferenceEquals(current, container))
            {
                return true;
            }

            DependencyObject? parent = current is FrameworkContentElement content
                ? content.Parent
                : LogicalTreeHelper.GetParent(current);

            // A hit inside a control template (for example the border of a Button) has no logical
            // parent; its templated parent is the control that owns it.
            if (parent is null && current is FrameworkElement element)
            {
                parent = element.TemplatedParent;
            }

            current = parent;
        }

        return false;
    }
}
