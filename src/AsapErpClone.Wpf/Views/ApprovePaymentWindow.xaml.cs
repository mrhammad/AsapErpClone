using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;

namespace AsapErpClone.Wpf.Views;

public partial class ApprovePaymentWindow : Window
{
    private readonly DocumentPaymentRecord _payment;
    private bool _isInitializing;

    public ApprovePaymentWindow(DocumentPaymentRecord payment)
    {
        _payment = payment ?? throw new ArgumentNullException(nameof(payment));
        _isInitializing = true;
        InitializeComponent();
        _isInitializing = false;

        AmountSummaryText.Text = $"Rs. {_payment.Amount:0.00}";
        MethodSummaryText.Text = string.IsNullOrWhiteSpace(_payment.PaymentMethod)
            ? "—"
            : _payment.PaymentMethod.ToUpperInvariant();
        ReferenceLineText.Text = $"Reference: {_payment.PaymentId}";
        var documentLabel = _payment.DocumentType.Equals("Purchase", StringComparison.OrdinalIgnoreCase)
            ? "Purchase"
            : "Invoice";
        InvoiceLineText.Text = $"{documentLabel}: {_payment.DocumentNo}";
        ContactLineText.Text = $"Contact: {_payment.PartyName}";
        ChequeRefLineText.Text = $"Cheque/Ref: {_payment.DisplayReference}";

        CreditDatePicker.SelectedDate = _payment.ChequeExpectedCreditDate ?? DateTime.Today;
        ApprovalNotesTextBox.Text = _payment.Notes ?? string.Empty;

        UpdateDeductionSummary();
    }

    public PaymentApprovalResult? Result { get; private set; }

    private void BankDeductionsCheckBox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        DeductionFieldsPanel.IsEnabled = BankDeductionsCheckBox.IsChecked == true;
        if (BankDeductionsCheckBox.IsChecked != true)
        {
            WhtTextBox.Text = "0";
            AdvanceTaxTextBox.Text = "0";
            BankChargesTextBox.Text = "0";
            OtherDeductionTextBox.Text = "0";
        }

        UpdateDeductionSummary();
    }

    private void DeductionField_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isInitializing)
        {
            UpdateDeductionSummary();
        }
    }

    private void UpdateDeductionSummary()
    {
        var total = ReadDecimal(WhtTextBox.Text) +
                    ReadDecimal(AdvanceTaxTextBox.Text) +
                    ReadDecimal(BankChargesTextBox.Text) +
                    ReadDecimal(OtherDeductionTextBox.Text);
        TotalDeductionsText.Text = $"- Rs. {total:0.00}";
        NetToBankText.Text = $"Rs. {Math.Max(_payment.Amount - total, 0):0.00}";
    }

    private void ApproveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (CreditDatePicker.SelectedDate is null)
        {
            MessageBox.Show(this, "Credit Date is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var applyDeductions = BankDeductionsCheckBox.IsChecked == true;
        Result = new PaymentApprovalResult
        {
            Approved = true,
            CreditDate = CreditDatePicker.SelectedDate.Value,
            ApprovalNotes = ApprovalNotesTextBox.Text.Trim(),
            Wht = applyDeductions ? ReadDecimal(WhtTextBox.Text) : 0,
            AdvanceTax = applyDeductions ? ReadDecimal(AdvanceTaxTextBox.Text) : 0,
            BankCharges = applyDeductions ? ReadDecimal(BankChargesTextBox.Text) : 0,
            OtherDeduction = applyDeductions ? ReadDecimal(OtherDeductionTextBox.Text) : 0
        };

        DialogResult = true;
        Close();
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private static decimal ReadDecimal(string text) =>
        decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value) ? value : 0;
}
