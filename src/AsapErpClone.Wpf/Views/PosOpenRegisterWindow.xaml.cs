using System.Globalization;
using System.Windows;
using System.Windows.Input;

namespace AsapErpClone.Wpf.Views;

public partial class PosOpenRegisterWindow : Window
{
    public PosOpenRegisterWindow()
    {
        InitializeComponent();
        CashInHandTextBox.Text = "0";
        Loaded += (_, _) =>
        {
            CashInHandTextBox.Focus();
            CashInHandTextBox.SelectAll();
        };
    }

    public decimal OpeningCashAmount { get; private set; }

    private void OpenRegisterButton_OnClick(object sender, RoutedEventArgs e) =>
        TryOpenRegister();

    private void CashInHandTextBox_OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TryOpenRegister();
            e.Handled = true;
        }
    }

    private void TryOpenRegister()
    {
        if (!decimal.TryParse(CashInHandTextBox.Text.Trim(), NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) ||
            amount < 0)
        {
            MessageBox.Show(this, "Enter a valid cash in hand amount.", "Open Cash Register", MessageBoxButton.OK, MessageBoxImage.Warning);
            CashInHandTextBox.Focus();
            CashInHandTextBox.SelectAll();
            return;
        }

        OpeningCashAmount = amount;
        DialogResult = true;
        Close();
    }
}
