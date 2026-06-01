using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class RecordPaymentWindow : Window
{
    private readonly decimal _invoiceTotal;
    private readonly decimal _alreadyPaid;
    private readonly decimal _outstanding;

    public RecordPaymentWindow(
        DataRow invoiceRow,
        string documentNoColumn = "invoiceNo",
        string partyColumn = "customer",
        string dateColumn = "invoiceDate",
        string totalColumn = "invoiceTotal",
        string sectionTitle = "Invoice Details",
        string documentNoLabel = "Invoice No:",
        string partyLabel = "Customer:",
        string dateLabel = "Invoice Date:")
    {
        InitializeComponent();

        _invoiceTotal = ReadDecimal(invoiceRow, totalColumn, 0);
        _alreadyPaid = ReadDecimal(invoiceRow, "paymentAmount", 0);
        _outstanding = Math.Max(_invoiceTotal - _alreadyPaid, 0);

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
        LoadPaymentAccounts();
    }

    public decimal PaymentAmount { get; private set; }

    public DateTime PaymentDate { get; private set; }

    public string PaymentMethod { get; private set; } = string.Empty;

    public string PaymentAccount { get; private set; } = string.Empty;

    public string ReferenceNo { get; private set; } = string.Empty;

    public string Notes { get; private set; } = string.Empty;

    private void LoadPaymentAccounts()
    {
        var options = new List<string> { "-- Select Payment Account --" };
        try
        {
            var configurationService = new ConfigurationService(AppContext.BaseDirectory);
            var schemaCatalog = configurationService.LoadSchemaCatalog();
            var chartSchema = schemaCatalog.GetSchemaOrDefault("accounting-chart-of-accounts", "Chart of Accounts");
            var chartTable = new JsonRecordStore("AsapErpClone").Load(chartSchema);

            var accounts = chartTable.Rows
                .Cast<DataRow>()
                .Where(IsSelectableChartAccount)
                .Select(FormatChartAccountLabel)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(label => label, StringComparer.OrdinalIgnoreCase)
                .ToList();

            options.AddRange(accounts);
        }
        catch
        {
            // Keep placeholder only if chart of accounts cannot be loaded.
        }

        PaymentAccountCombo.ItemsSource = options;
        PaymentAccountCombo.SelectedIndex = 0;
    }

    private static bool IsSelectableChartAccount(DataRow row)
    {
        var accountName = ReadRowText(row, "accountName");
        if (string.IsNullOrWhiteSpace(accountName))
        {
            return false;
        }

        var status = ReadRowText(row, "status", "Active");
        if (!status.Equals("Active", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var accountClass = ReadRowText(row, "accountClass", "Detail Account");
        return !accountClass.Contains("Header", StringComparison.OrdinalIgnoreCase);
    }

    private static string FormatChartAccountLabel(DataRow row)
    {
        var accountCode = ReadRowText(row, "accountCode");
        var accountName = ReadRowText(row, "accountName");
        return string.IsNullOrWhiteSpace(accountCode)
            ? accountName
            : $"{accountCode} - {accountName}";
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

        var paymentAccount = PaymentAccountCombo.SelectedItem?.ToString() ?? PaymentAccountCombo.Text.Trim();
        if (string.IsNullOrWhiteSpace(paymentAccount) ||
            paymentAccount.Equals("-- Select Payment Account --", StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "Payment Account is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        PaymentAmount = amount;
        PaymentDate = TransactionDateTimeHelper.FromDatePicker(PaymentDatePicker.SelectedDate);
        PaymentMethod = paymentMethod;
        PaymentAccount = ExtractChartAccountName(paymentAccount);
        ReferenceNo = ReferenceTextBox.Text.Trim();
        Notes = NotesTextBox.Text.Trim();

        DialogResult = true;
        Close();
    }

    private static string ExtractChartAccountName(string selectedLabel)
    {
        var separatorIndex = selectedLabel.LastIndexOf(" - ", StringComparison.Ordinal);
        return separatorIndex >= 0
            ? selectedLabel[(separatorIndex + 3)..].Trim()
            : selectedLabel.Trim();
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
        DialogResult = false;
        Close();
    }
}
