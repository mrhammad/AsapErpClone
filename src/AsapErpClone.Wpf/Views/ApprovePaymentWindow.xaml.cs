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

        CreditDatePicker.SelectedDate = _payment.IsCheque
            ? _payment.ChequeExpectedCreditDate ?? _payment.PaymentDate.Date
            : _payment.PaymentDate.Date;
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
        var deductions = CalculateDeductionAmounts(applyDeductions: BankDeductionsCheckBox.IsChecked == true);
        UpdatePercentHints(deductions.WhtAmount, deductions.AdvanceTaxAmount);

        TotalDeductionsText.Text = $"- Rs. {deductions.Total:0.00}";
        NetToBankText.Text = $"Rs. {Math.Max(_payment.Amount - deductions.Total, 0):0.00}";
    }

    private void UpdatePercentHints(decimal whtAmount, decimal advanceTaxAmount)
    {
        WhtAmountHintText.Text = whtAmount > 0
            ? $"= Rs. {whtAmount:0.00}"
            : string.Empty;
        AdvanceTaxAmountHintText.Text = advanceTaxAmount > 0
            ? $"= Rs. {advanceTaxAmount:0.00}"
            : string.Empty;
    }

    private DeductionAmounts CalculateDeductionAmounts(bool applyDeductions)
    {
        if (!applyDeductions)
        {
            return new DeductionAmounts(0, 0, 0, 0);
        }

        var whtAmount = CalculatePercentAmount(ReadPercent(WhtTextBox.Text));
        var advanceTaxAmount = CalculatePercentAmount(ReadPercent(AdvanceTaxTextBox.Text));
        var bankCharges = ReadDecimal(BankChargesTextBox.Text);
        var other = ReadDecimal(OtherDeductionTextBox.Text);
        return new DeductionAmounts(
            whtAmount,
            advanceTaxAmount,
            bankCharges,
            other);
    }

    private decimal CalculatePercentAmount(decimal percent) =>
        Math.Round(_payment.Amount * percent / 100m, 2, MidpointRounding.AwayFromZero);

    private void ApproveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (CreditDatePicker.SelectedDate is null)
        {
            MessageBox.Show(this, "Credit Date is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var applyDeductions = BankDeductionsCheckBox.IsChecked == true;
        var deductions = CalculateDeductionAmounts(applyDeductions);
        if (deductions.Total > _payment.Amount)
        {
            MessageBox.Show(
                this,
                $"Total deductions (Rs. {deductions.Total:0.00}) cannot exceed the payment amount (Rs. {_payment.Amount:0.00}).",
                "Validation",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        Result = new PaymentApprovalResult
        {
            Approved = true,
            CreditDate = CreditDatePicker.SelectedDate.Value,
            ApprovalNotes = ApprovalNotesTextBox.Text.Trim(),
            Wht = deductions.WhtAmount,
            AdvanceTax = deductions.AdvanceTaxAmount,
            BankCharges = deductions.BankCharges,
            OtherDeduction = deductions.OtherDeduction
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

    private static decimal ReadPercent(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        var normalized = text.Trim();
        if (normalized.EndsWith('%'))
        {
            normalized = normalized[..^1].Trim();
        }

        return ReadDecimal(normalized);
    }

    private readonly record struct DeductionAmounts(
        decimal WhtAmount,
        decimal AdvanceTaxAmount,
        decimal BankCharges,
        decimal OtherDeduction)
    {
        public decimal Total => WhtAmount + AdvanceTaxAmount + BankCharges + OtherDeduction;
    }
}
