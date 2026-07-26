using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class RecordContactOpeningPaymentWindow : Window
{
    private readonly DocumentPaymentStore _paymentStore = new();
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly decimal _openingBalance;
    private readonly decimal _alreadyPaid;
    private readonly decimal _outstanding;

    private string? _chequeNumber;
    private string? _chequeBankName;
    private DateTime? _chequeExpectedCreditDate;

    public RecordContactOpeningPaymentWindow(
        DataRow contactRow,
        decimal openingBalance,
        decimal alreadyPaid,
        decimal outstanding,
        bool isSupplier = false)
    {
        InitializeComponent();

        _paymentAccountLookup = new PaymentAccountLookupService(
            new JsonRecordStore("AsapErpClone"),
            new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog());

        _openingBalance = openingBalance;
        _alreadyPaid = alreadyPaid;
        _outstanding = outstanding;

        if (isSupplier)
        {
            Title = "Pay Opening Balance";
            HeaderText.Text = "Pay Opening Balance";
            PartyLabelText.Text = "Supplier:";
            PaidAmountLabelText.Text = "Already Paid:";
            RecordPaymentButton.Content = "Pay Opening Balance";
        }

        CustomerValueText.Text = ReadRowText(contactRow, "contactName", ReadRowText(contactRow, "businessName"));
        ContactCodeValueText.Text = string.IsNullOrWhiteSpace(ReadRowText(contactRow, "contactCode"))
            ? "—"
            : ReadRowText(contactRow, "contactCode");
        ReferenceKeyValueText.Text = ContactOpeningBalanceService.ResolveDocumentKey(contactRow);

        OpeningBalanceValueText.Text = _openingBalance.ToString("0.00", CultureInfo.InvariantCulture);
        PaidAmountValueText.Text = _alreadyPaid.ToString("0.00", CultureInfo.InvariantCulture);
        OutstandingValueText.Text = _outstanding.ToString("0.00", CultureInfo.InvariantCulture);

        PaymentDatePicker.SelectedDate = DateTime.Today;
        AmountTextBox.Text = _outstanding.ToString("0.00", CultureInfo.InvariantCulture);
        MaxAmountText.Text = $"Maximum: {_outstanding:0.00}";

        PaymentMethodCombo.SelectedIndex = 0;
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountCombo, string.Empty);
    }

    public decimal PaymentAmount { get; private set; }

    public DateTime PaymentDate { get; private set; }

    public string PaymentMethod { get; private set; } = string.Empty;

    public string PaymentAccount { get; private set; } = string.Empty;

    public string ReferenceNo { get; private set; } = string.Empty;

    public string Notes { get; private set; } = string.Empty;

    public string ChequeNumber => _chequeNumber ?? string.Empty;

    public string ChequeBankName => _chequeBankName ?? string.Empty;

    public DateTime? ChequeExpectedCreditDate => _chequeExpectedCreditDate;

    public bool IsChequePayment =>
        PaymentMethod.Contains("cheque", StringComparison.OrdinalIgnoreCase);

    private void PaymentMethodCombo_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var paymentMethod = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ??
                            PaymentMethodCombo.Text.Trim();
        if (!paymentMethod.Contains("cheque", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var chequeWindow = new ChequeDetailsWindow(
            _chequeNumber,
            _chequeBankName,
            _chequeExpectedCreditDate,
            _paymentStore)
        {
            Owner = this
        };
        if (ModelessDialogRunner.Show(chequeWindow) == true)
        {
            _chequeNumber = chequeWindow.ChequeNumber;
            _chequeBankName = chequeWindow.BankName;
            _chequeExpectedCreditDate = chequeWindow.ExpectedCreditDate;
            if (string.IsNullOrWhiteSpace(ReferenceTextBox.Text))
            {
                ReferenceTextBox.Text = _chequeNumber;
            }
        }
    }

    private void RecordPaymentButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (PaymentDatePicker.SelectedDate is null)
        {
            MessageBox.Show(this, "Payment Date is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!decimal.TryParse(AmountTextBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount) || amount <= 0)
        {
            MessageBox.Show(this, "Amount must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (amount > _outstanding)
        {
            MessageBox.Show(this, $"Amount cannot exceed outstanding opening balance ({_outstanding:0.00}).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var paymentMethod = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? PaymentMethodCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(paymentMethod) ||
            paymentMethod.Equals("Select Payment Method", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Payment Method is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var paymentAccount = PaymentAccountCombo.SelectedItem?.ToString() ?? PaymentAccountCombo.Text.Trim();
        if (PaymentAccountLookupService.IsPlaceholderAccount(paymentAccount))
        {
            MessageBox.Show(this, "Payment Account is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PaymentAmount = amount;
        PaymentDate = TransactionDateTimeHelper.FromDatePicker(PaymentDatePicker.SelectedDate);
        PaymentMethod = paymentMethod;
        PaymentAccount = PaymentAccountLookupService.ExtractAccountName(paymentAccount);
        ReferenceNo = ReferenceTextBox.Text.Trim();
        Notes = NotesTextBox.Text.Trim();

        if (paymentMethod.Contains("cheque", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(_chequeNumber))
            {
                var chequeWindow = new ChequeDetailsWindow(paymentStore: _paymentStore) { Owner = this };
                if (ModelessDialogRunner.Show(chequeWindow) != true)
                {
                    return;
                }

                _chequeNumber = chequeWindow.ChequeNumber;
                _chequeBankName = chequeWindow.BankName;
                _chequeExpectedCreditDate = chequeWindow.ExpectedCreditDate;
            }

            if (string.IsNullOrWhiteSpace(_chequeNumber))
            {
                MessageBox.Show(this, "Cheque Number is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!TryValidateUniqueChequeNumber(_chequeNumber))
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(ReferenceNo))
            {
                ReferenceNo = _chequeNumber;
            }
        }

        this.CloseWithResult(true);
    }

    private bool TryValidateUniqueChequeNumber(string chequeNumber)
    {
        var duplicate = _paymentStore.FindChequePayment(chequeNumber);
        if (duplicate is null)
        {
            return true;
        }

        MessageBox.Show(
            this,
            DocumentPaymentStore.FormatChequeDuplicateMessage(chequeNumber, duplicate),
            "Duplicate Cheque Number",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
        return false;
    }

    private static string ReadRowText(DataRow row, string columnName, string fallback = "")
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return fallback;
        }

        var value = row[columnName]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}
