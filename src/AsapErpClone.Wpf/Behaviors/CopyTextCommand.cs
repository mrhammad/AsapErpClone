using System.Windows;
using System.Windows.Input;

namespace AsapErpClone.Wpf.Behaviors;

/// <summary>
/// Shared command used by the global "Copy" context menu to place a piece of text
/// (e.g. a label's content) on the clipboard. Bound from the application theme so
/// any TextBlock can be copied with the mouse.
/// </summary>
public sealed class CopyTextCommand : ICommand
{
    public static CopyTextCommand Instance { get; } = new();

    public event EventHandler? CanExecuteChanged
    {
        add { }
        remove { }
    }

    public bool CanExecute(object? parameter) =>
        !string.IsNullOrWhiteSpace(parameter?.ToString());

    public void Execute(object? parameter)
    {
        var text = parameter?.ToString();
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
        }
        catch (Exception)
        {
            // The clipboard can transiently be locked by another process; ignore.
        }
    }
}
