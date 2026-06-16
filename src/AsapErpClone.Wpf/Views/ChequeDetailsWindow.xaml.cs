using System.Windows;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class ChequeDetailsWindow : Window
{
    private readonly DocumentPaymentStore? _paymentStore;
    private readonly string? _excludePaymentId;

    public ChequeDetailsWindow(
        string? chequeNumber = null,
        string? bankName = null,
        DateTime? expectedCreditDate = null,
        DocumentPaymentStore? paymentStore = null,
        string? excludePaymentId = null)
    {
        _paymentStore = paymentStore;
        _excludePaymentId = excludePaymentId;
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

        if (_paymentStore is not null)
        {
            var duplicate = _paymentStore.FindChequePayment(ChequeNumber, _excludePaymentId);
            if (duplicate is not null)
            {
                MessageBox.Show(
                    this,
                    DocumentPaymentStore.FormatChequeDuplicateMessage(ChequeNumber, duplicate),
                    "Duplicate Cheque Number",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                ChequeNumberTextBox.Focus();
                return;
            }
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
