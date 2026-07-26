using System.Windows;
using System.Windows.Media;

namespace AsapErpClone.Wpf.Behaviors;

/// <summary>
/// Safe visual/logical tree helpers. Clicking text in a DataGrid header often yields a
/// <see cref="System.Windows.Documents.Run"/> as <c>OriginalSource</c>; that is not a
/// <see cref="Visual"/>, so <see cref="VisualTreeHelper.GetParent"/> throws.
/// </summary>
public static class VisualTreeUtilities
{
    public static T? FindAncestor<T>(DependencyObject? child) where T : DependencyObject
    {
        var current = child;
        while (current is not null)
        {
            if (current is T match)
            {
                return match;
            }

            current = GetParent(current);
        }

        return null;
    }

    public static DependencyObject? GetParent(DependencyObject? child)
    {
        if (child is null)
        {
            return null;
        }

        if (child is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            return VisualTreeHelper.GetParent(child) ?? LogicalTreeHelper.GetParent(child);
        }

        // ContentElements such as Run/Inline are not visuals.
        return LogicalTreeHelper.GetParent(child);
    }
}
