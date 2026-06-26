using System.Windows;

namespace AsapErpClone.Wpf.Services;

/// <summary>
/// Test-only switches for unattended wizard UI smoke runs.
/// </summary>
public static class WizardUiTestContext
{
    public static bool SuppressInformationMessageBoxes { get; set; }

    public static void ShowInformationIfAllowed(Window owner, string message, string title)
    {
        if (SuppressInformationMessageBoxes)
        {
            return;
        }

        MessageBox.Show(owner, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
