using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class RecordPaymentWindow : Window
{
    private readonly DocumentPaymentStore _paymentStore = new();
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly decimal _invoiceTotal;
    private readonly decimal _alreadyPaid;
    private readonly decimal _outstanding;

    private string? _chequeNumber;
    private string? _chequeBankName;
    private DateTime? _chequeExpectedCreditDate;

    public RecordPaymentWindow(
        DataRow invoiceRow,
        string documentNoColumn = "invoiceNo",
        string partyColumn = "customer",
        string dateColumn = "invoiceDate",
        string totalColumn = "invoiceTotal",
        string sectionTitle = "Invoice Details",
        string documentNoLabel = "Invoice No:",
        string partyLabel = "Customer:",
        string dateLabel = "Invoice Date:",
        decimal? approvedPaidOverride = null)
    {
        InitializeComponent();

        _paymentAccountLookup = new PaymentAccountLookupService(
            new JsonRecordStore("AsapErpClone"),
            new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog());

        _invoiceTotal = ReadDecimal(invoiceRow, totalColumn, 0);
        _alreadyPaid = approvedPaidOverride ?? ReadDecimal(invoiceRow, "paymentAmount", 0);
        var returnedAmount = ReadDecimal(invoiceRow, InvoiceReturnBalanceService.ReturnedAmountColumn, 0);
        _outstanding = InvoiceReturnBalanceService.ResolveOutstanding(_invoiceTotal, _alreadyPaid, returnedAmount);

        DocumentSectionTitleText.Text = sectionTitle;
        DocumentNoLabelText.Text = documentNoLabel;
        PartyLabelText.Text = partyLabel;
        DocumentDateLabelText.Text = dateLabel;
        InvoiceNoValueText.Text = ReadRowText(invoiceRow, documentNoColumn);
        CustomerValueText.Text = ReadRowText(invoiceRow, partyColumn);
        InvoiceDateValueText.Text = ReadRowText(invoiceRow, dateColumn);

        TotalAmountValueText.Text = _invoiceTotal.ToString("0.00", CultureInfo.InvariantCulture);
        PaidAmountValueText.Text = _alreadyPaid.ToString("0.00", CultureInfo.InvariantCulture);
        BalanceAmountValueText.Text = _outstanding.ToString("0.00", CultureInfo.InvariantCulture);
        PaymentStatusValueText.Text = ReadRowText(invoiceRow, "paymentStatus", "Unpaid");

        PaymentDatePicker.SelectedDate = DateTime.Today;
        AmountTextBox.Text = _outstanding.ToString("0.00", CultureInfo.InvariantCulture);
        MaxAmountText.Text = $"Maximum: {_outstanding:0.00}";

        PaymentMethodCombo.SelectedIndex = 0;
        _paymentAccountLookup.BindPaymentAccountComboBox(
            PaymentAccountCombo,
            ReadRowText(invoiceRow, "paymentAccount"));

        if (AppSession.BypassPaymentSupervision)
        {
            SupervisionNoticeBorder.Visibility = Visibility.Collapsed;
        }
        else
        {
            SupervisionNoticeText.Text =
                "Payment supervision enabled: payment is saved as pending until approved.";
        }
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
            MessageBox.Show(this, $"Amount cannot exceed outstanding balance ({_outstanding:0.00}).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var paymentMethod = (PaymentMethodCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? PaymentMethodCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(paymentMethod) ||
            paymentMethod.Equals("Select Payment Method", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Payment Method is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var walkInError = WalkInCustomerPaymentRules.TryValidate(CustomerValueText.Text, paymentMethod);
        if (!string.IsNullOrWhiteSpace(walkInError))
        {
            MessageBox.Show(this, walkInError, "Walk-in Customer", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        PaymentAccount = PaymentAccountLookupService.ExtractAccountName(
            PaymentAccountCombo.SelectedItem?.ToString() ?? PaymentAccountCombo.Text.Trim());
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

    private static decimal ReadDecimal(DataRow row, string columnName, decimal fallback)
    {
        if (!row.Table.Columns.Contains(columnName))
        {
            return fallback;
        }

        var text = row[columnName]?.ToString();
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}
