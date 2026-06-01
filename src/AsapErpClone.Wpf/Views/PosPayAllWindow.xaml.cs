using System.Globalization;
using System.Windows;

namespace AsapErpClone.Wpf.Views;

public partial class PosPayAllWindow : Window
{
    private static readonly string[] PaymentMethods = ["Cash", "Card", "Bank Transfer", "Cheque"];

    public PosPayAllWindow(decimal totalDue)
    {
        InitializeComponent();
        TotalDue = totalDue;
        TotalDueTextBlock.Text = totalDue.ToString("0.00", CultureInfo.InvariantCulture);
        PaymentMethodComboBox.ItemsSource = PaymentMethods;
        PaymentMethodComboBox.SelectedIndex = 0;
    }

    public decimal TotalDue { get; }

    public string SelectedPaymentMethod { get; private set; } = "Cash";

    private void PayButton_OnClick(object sender, RoutedEventArgs e)
    {
        SelectedPaymentMethod = PaymentMethodComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(SelectedPaymentMethod))
        {
            MessageBox.Show(this, "Select a payment method.", "Pay", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
