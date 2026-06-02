using System.Windows;

namespace AsapErpClone.Wpf.Views;

public partial class ChequeDetailsWindow : Window
{
    public ChequeDetailsWindow(string? chequeNumber = null, string? bankName = null, DateTime? expectedCreditDate = null)
    {
        InitializeComponent();
        ChequeNumberTextBox.Text = chequeNumber ?? string.Empty;
        BankNameTextBox.Text = bankName ?? string.Empty;
        ExpectedCreditDatePicker.SelectedDate = expectedCreditDate ?? DateTime.Today.AddDays(7);
    }

    public string ChequeNumber => ChequeNumberTextBox.Text.Trim();

    public string BankName => BankNameTextBox.Text.Trim();

    public DateTime? ExpectedCreditDate => ExpectedCreditDatePicker.SelectedDate;

    private void OkButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ChequeNumber))
        {
            MessageBox.Show(this, "Cheque Number is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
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
