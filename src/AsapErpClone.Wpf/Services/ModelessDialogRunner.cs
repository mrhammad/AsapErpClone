using System;
using System.Windows;
using System.Windows.Threading;

namespace AsapErpClone.Wpf.Services;

internal static class ModelessDialogRunner
{
    private static readonly DependencyProperty IsModelessProperty =
        DependencyProperty.RegisterAttached(
            "IsModeless",
            typeof(bool),
            typeof(ModelessDialogRunner),
            new PropertyMetadata(false));

    private static readonly DependencyProperty ResultProperty =
        DependencyProperty.RegisterAttached(
            "Result",
            typeof(bool?),
            typeof(ModelessDialogRunner),
            new PropertyMetadata(null));

    public static bool? Show(Window window)
    {
        bool? result = null;
        var frame = new DispatcherFrame();
        EnableUnattendedClose(window);

        if (window.Owner is Window owner)
        {
            if (owner.WindowState == WindowState.Minimized)
            {
                owner.WindowState = WindowState.Normal;
            }

            owner.Activate();
        }

        void OnClosed(object? sender, EventArgs e)
        {
            window.Closed -= OnClosed;
            result = GetResult(window);
            window.ClearValue(IsModelessProperty);
            if (window.Owner is Window owner)
            {
                owner.Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!owner.IsVisible)
                    {
                        return;
                    }

                    if (owner.WindowState == WindowState.Minimized)
                    {
                        owner.WindowState = WindowState.Normal;
                    }

                    owner.Activate();
                    owner.Focus();
                }), DispatcherPriority.Background);
            }
            frame.Continue = false;
        }

        window.Closed += OnClosed;
        window.Show();
        window.Activate();
        window.Focus();
        Dispatcher.PushFrame(frame);
        return result;
    }

    internal static void EnableUnattendedClose(Window window)
    {
        window.SetValue(IsModelessProperty, true);
        window.SetValue(ResultProperty, null);
    }

    internal static bool? GetResult(Window window) => (bool?)window.GetValue(ResultProperty);

    public static void CloseWithResult(this Window window, bool? result)
    {
        if ((bool)window.GetValue(IsModelessProperty))
        {
            window.SetValue(ResultProperty, result);
            window.Close();
            return;
        }

        try
        {
            window.DialogResult = result;
        }
        catch (InvalidOperationException)
        {
            // Window was opened with Show() (e.g. view-only invoice) rather than ShowDialog().
            window.SetValue(ResultProperty, result);
            window.Close();
        }
    }
}
