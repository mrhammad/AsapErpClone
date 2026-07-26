using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace AsapErpClone.Wpf.Behaviors;

/// <summary>
/// Registers app-wide right-click Copy support for plain labels without permanently
/// attaching a ContextMenu via an implicit TextBlock style (which breaks DataGrid
/// column-header clicks and can share menu instances incorrectly).
/// </summary>
public static class CopyTextMenuRegistration
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        EventManager.RegisterClassHandler(
            typeof(TextBlock),
            FrameworkElement.ContextMenuOpeningEvent,
            new ContextMenuEventHandler(OnTextBlockContextMenuOpening));
    }

    private static void OnTextBlockContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is not TextBlock textBlock)
        {
            return;
        }

        // DataGrid already has its own copy menu; header/cell TextBlocks must not
        // intercept right-clicks (and must not keep a stuck ContextMenu from styles).
        if (VisualTreeUtilities.FindAncestor<DataGrid>(textBlock) is not null ||
            VisualTreeUtilities.FindAncestor<DataGridColumnHeader>(textBlock) is not null)
        {
            if (ReferenceEquals(textBlock.ContextMenu?.Tag, CopyMenuTag))
            {
                textBlock.ContextMenu = null;
            }

            return;
        }

        // Honor an explicitly authored ContextMenu on the control.
        if (textBlock.ContextMenu is not null &&
            !ReferenceEquals(textBlock.ContextMenu.Tag, CopyMenuTag))
        {
            return;
        }

        var text = textBlock.Text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            e.Handled = true;
            return;
        }

        textBlock.ContextMenu = BuildCopyMenu(text);
    }

    private static ContextMenu BuildCopyMenu(string text)
    {
        var menu = new ContextMenu { Tag = CopyMenuTag };
        menu.Items.Add(new MenuItem
        {
            Header = "Copy",
            Command = CopyTextCommand.Instance,
            CommandParameter = text
        });
        return menu;
    }

    private static readonly object CopyMenuTag = new();
}
