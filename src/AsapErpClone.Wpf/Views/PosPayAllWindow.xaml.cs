using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PosPayAllWindow : Window
{
    private readonly DocumentPaymentStore _paymentStore;
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly string _customerName;

    public PosPayAllWindow(
        decimal totalDue,
        IReadOnlyList<string>? accountOptions = null,
        string? defaultAccountName = null,
        string? customerName = null)
    {
        InitializeComponent();
        _paymentStore = new DocumentPaymentStore("AsapErpClone");
        _recordStore = new JsonRecordStore("AsapErpClone");
        _schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _customerName = customerName?.Trim() ?? string.Empty;
        TotalDue = totalDue;
        TotalDueTextBlock.Text = totalDue.ToString("0.00", CultureInfo.InvariantCulture);
        PaymentMethodComboBox.ItemsSource = WalkInCustomerPaymentRules.ResolveAllowedPaymentMethods(_customerName);
        PaymentMethodComboBox.SelectedIndex = 0;

        var accounts = (accountOptions ?? []).ToList();
        PaymentAccountComboBox.ItemsSource = accounts;
        if (!string.IsNullOrWhiteSpace(defaultAccountName))
        {
            var match = accounts.FirstOrDefault(option =>
                PaymentAccountLookupService.ExtractAccountName(option)
                    .Equals(defaultAccountName, StringComparison.OrdinalIgnoreCase));
            PaymentAccountComboBox.SelectedItem = match ?? accounts.FirstOrDefault();
        }
        else if (accounts.Count > 0)
        {
            PaymentAccountComboBox.SelectedIndex = 0;
        }

        var today = DateTime.Today;
        ChequeDatePicker.SelectedDate = today;
        BankTransferDatePicker.SelectedDate = today;
        UpdatePaymentMethodFieldsVisibility();
    }

    public decimal TotalDue { get; }

    public string SelectedPaymentMethod { get; private set; } = "Cash";

    public string SelectedPaymentAccount { get; private set; } = string.Empty;

    public string? ChequeNumber { get; private set; }

    public string? ChequeBankName { get; private set; }

    public DateTime? ChequeDate { get; private set; }

    public DateTime? ChequeExpectedCreditDate { get; private set; }

    public string? ChequeNote { get; private set; }

    public string? BankTransferBankName { get; private set; }

    public string? BankTransferReferenceNo { get; private set; }

    public DateTime? BankTransferDate { get; private set; }

    public string? BankTransferNote { get; private set; }

    private bool IsChequeSelected =>
        GetSelectedPaymentMethod().Contains("cheque", StringComparison.OrdinalIgnoreCase);

    private bool IsBankTransferSelected =>
        GetSelectedPaymentMethod().Contains("bank transfer", StringComparison.OrdinalIgnoreCase);

    private string GetSelectedPaymentMethod()
    {
        // SelectedItem is current on SelectionChanged; ComboBox.Text lags one selection behind.
        if (PaymentMethodComboBox.SelectedItem is string selected && !string.IsNullOrWhiteSpace(selected))
        {
            return selected.Trim();
        }

        return PaymentMethodComboBox.Text?.Trim() ?? string.Empty;
    }

    private void PaymentMethodComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdatePaymentMethodFieldsVisibility();

    private void UpdatePaymentMethodFieldsVisibility()
    {
        if (ChequeDetailsPanel is not null)
        {
            ChequeDetailsPanel.Visibility = IsChequeSelected ? Visibility.Visible : Visibility.Collapsed;
        }

        if (BankTransferDetailsPanel is not null)
        {
            BankTransferDetailsPanel.Visibility = IsBankTransferSelected ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void PayButton_OnClick(object sender, RoutedEventArgs e)
    {
        SelectedPaymentMethod = GetSelectedPaymentMethod();
        if (string.IsNullOrWhiteSpace(SelectedPaymentMethod))
        {
            MessageBox.Show(this, "Select a payment method.", "Pay", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var walkInError = WalkInCustomerPaymentRules.TryValidate(_customerName, SelectedPaymentMethod);
        if (!string.IsNullOrWhiteSpace(walkInError))
        {
            MessageBox.Show(this, walkInError, "Walk-in Customer", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SelectedPaymentAccount = PaymentAccountLookupService.ExtractAccountName(
            PaymentAccountComboBox.SelectedItem?.ToString() ?? PaymentAccountComboBox.Text);

        if (string.IsNullOrWhiteSpace(SelectedPaymentAccount))
        {
            MessageBox.Show(
                this,
                IsChequeSelected
                    ? "Select the bank account to deposit the cheque."
                    : IsBankTransferSelected
                        ? "Select the bank account that received the transfer."
                        : "Select the payment account to deposit this payment.",
                "Pay",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        ChequeNumber = null;
        ChequeBankName = null;
        ChequeDate = null;
        ChequeExpectedCreditDate = null;
        ChequeNote = null;
        BankTransferBankName = null;
        BankTransferReferenceNo = null;
        BankTransferDate = null;
        BankTransferNote = null;

        if (IsChequeSelected)
        {
            ChequeNumber = ChequeNumberTextBox.Text.Trim();
            ChequeBankName = ChequeBankTextBox.Text.Trim();
            ChequeDate = ChequeDatePicker.SelectedDate ?? DateTime.Today;
            ChequeExpectedCreditDate = ChequeDate;
            ChequeNote = ChequeNoteTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(ChequeNumber))
            {
                MessageBox.Show(this, "Enter the cheque number.", "Pay", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var chequeDuplicate = PaymentInstrumentUniqueness.TryValidate(
                _paymentStore,
                _recordStore,
                _schemaCatalog,
                SelectedPaymentMethod,
                ChequeNumber,
                ChequeNumber);
            if (!string.IsNullOrWhiteSpace(chequeDuplicate))
            {
                MessageBox.Show(this, chequeDuplicate, "Duplicate Cheque Number", MessageBoxButton.OK, MessageBoxImage.Warning);
                ChequeNumberTextBox.Focus();
                return;
            }
        }
        else if (IsBankTransferSelected)
        {
            BankTransferBankName = BankTransferBankNameTextBox.Text.Trim();
            BankTransferReferenceNo = BankTransferReferenceTextBox.Text.Trim();
            BankTransferDate = BankTransferDatePicker.SelectedDate ?? DateTime.Today;
            BankTransferNote = BankTransferNoteTextBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(BankTransferBankName))
            {
                MessageBox.Show(this, "Enter the bank name.", "Pay", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(BankTransferReferenceNo))
            {
                MessageBox.Show(this, "Enter the transfer reference #.", "Pay", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var transferDuplicate = PaymentInstrumentUniqueness.TryValidate(
                _paymentStore,
                _recordStore,
                _schemaCatalog,
                SelectedPaymentMethod,
                chequeNumber: null,
                BankTransferReferenceNo);
            if (!string.IsNullOrWhiteSpace(transferDuplicate))
            {
                MessageBox.Show(this, transferDuplicate, "Duplicate Transfer Reference", MessageBoxButton.OK, MessageBoxImage.Warning);
                BankTransferReferenceTextBox.Focus();
                return;
            }
        }

        this.CloseWithResult(true);
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}
