using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class SalesReturnWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly DocumentLineStore _lineStore;
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchema _salesSchema = BuildSalesSchema();
    private readonly List<InvoiceOption> _invoiceOptions = [];
    private readonly ObservableCollection<ReturnLineItem> _returnLines = [];
    private bool _isInitializing;
    private bool _isReturnNoReadOnly;
    private decimal _previousReturnAmount;

    public SalesReturnWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _lineStore = lineStore;
        _recordStore = new JsonRecordStore("AsapErpClone");
        HeaderTitleText.Text = isEditMode ? "Edit Sale Return" : "Create Sale Return";

        ReturnItemsGrid.ItemsSource = _returnLines;
        ReturnDatePicker.SelectedDate = DateTime.Today;
        ReturnNoTextBox.Text = initialValues is not null && initialValues.TryGetValue("returnNo", out var returnNoValue)
            ? returnNoValue ?? string.Empty
            : string.Empty;

        LoadInvoices();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        UpdateSummary();
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadInvoices()
    {
        _invoiceOptions.Clear();
        InvoiceComboBox.ItemsSource = null;
        try
        {
            var salesTable = _recordStore.Load(_salesSchema);
            var uniqueInvoices = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow row in salesTable.Rows)
            {
                var invoiceNo = ReadRowText(row, "invoiceNo");
                if (string.IsNullOrWhiteSpace(invoiceNo) || !uniqueInvoices.Add(invoiceNo))
                {
                    continue;
                }

                _invoiceOptions.Add(new InvoiceOption
                {
                    InvoiceNo = invoiceNo,
                    Customer = ReadRowText(row, "customer"),
                    InvoiceDate = ParseDate(ReadRowText(row, "invoiceDate")),
                    InvoiceTotal = ReadDecimal(row, "invoiceTotal"),
                    PaymentStatus = ReadRowText(row, "paymentStatus", "Unpaid"),
                    Warehouse = ReadRowText(row, "warehouse", "Main Warehouse")
                });
            }

            _invoiceOptions.Sort((left, right) =>
            {
                var dateCompare = Nullable.Compare(right.InvoiceDate, left.InvoiceDate);
                if (dateCompare != 0)
                {
                    return dateCompare;
                }

                return string.Compare(right.InvoiceNo, left.InvoiceNo, StringComparison.OrdinalIgnoreCase);
            });

            InvoiceComboBox.ItemsSource = _invoiceOptions;
        }
        catch
        {
            InvoiceComboBox.ItemsSource = null;
        }
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        _isInitializing = true;
        ReturnNoTextBox.Text = GetValue(values, "returnNo");
        ReturnDatePicker.SelectedDate = ParseDate(GetValue(values, "returnDate")) ?? DateTime.Today;
        NotesTextBox.Text = GetValue(values, "reason");
        _isReturnNoReadOnly = _isEditMode && !string.IsNullOrWhiteSpace(ReturnNoTextBox.Text);
        ReturnNoTextBox.IsReadOnly = _isReturnNoReadOnly;
        _previousReturnAmount = ReadDecimal(GetValue(values, "returnAmount"));

        var invoiceNo = GetValue(values, "invoiceNo");
        var selectedInvoice = _invoiceOptions.FirstOrDefault(item =>
            item.InvoiceNo.Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
        if (selectedInvoice is not null)
        {
            InvoiceComboBox.SelectedItem = selectedInvoice;
            if (_isEditMode)
            {
                InvoiceComboBox.IsEnabled = false;
            }
            LoadInvoiceLines(selectedInvoice);
            ApplyExistingReturnLines(ReturnNoTextBox.Text.Trim());
        }
        else
        {
            LoadInvoiceLines(null);
        }

        _isInitializing = false;
        UpdateSummary();
    }

    private void InvoiceComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var selectedInvoice = InvoiceComboBox.SelectedItem as InvoiceOption;
        LoadInvoiceLines(selectedInvoice);
        UpdateSummary();
    }

    private void LoadInvoiceLines(InvoiceOption? selectedInvoice)
    {
        _returnLines.Clear();
        if (selectedInvoice is null)
        {
            InvoiceSummaryText.Text = "Select an invoice to load sold items.";
            return;
        }

        var sourceLines = _lineStore.Load("sales-lines.json", selectedInvoice.InvoiceNo);
        if (sourceLines.Count == 0)
        {
            var fallbackRow = FindInvoiceRow(selectedInvoice.InvoiceNo);
            if (fallbackRow is not null)
            {
                sourceLines =
                [
                    new DocumentLine
                    {
                        DocumentNo = selectedInvoice.InvoiceNo,
                        LineNo = 1,
                        Sku = ReadRowText(fallbackRow, "sku"),
                        ProductName = ReadRowText(fallbackRow, "productName"),
                        Quantity = ReadDecimal(fallbackRow, "quantity", 1),
                        UnitPrice = ReadDecimal(fallbackRow, "unitPrice"),
                        UnitCost = ReadDecimal(fallbackRow, "costAmount")
                    }
                ];
            }
        }

        foreach (var line in sourceLines.OrderBy(item => item.LineNo))
        {
            if (line.Quantity <= 0)
            {
                continue;
            }

            _returnLines.Add(new ReturnLineItem
            {
                LineNo = _returnLines.Count + 1,
                Sku = line.Sku,
                ProductName = string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName,
                SoldQty = line.Quantity,
                ReturnQty = 0,
                Rate = line.UnitPrice > 0 ? line.UnitPrice : line.UnitCost
            });
        }

        InvoiceSummaryText.Text = _returnLines.Count == 0
            ? $"Invoice {selectedInvoice.InvoiceNo} has no item lines."
            : $"Invoice {selectedInvoice.InvoiceNo} | Customer: {selectedInvoice.Customer} | Sold lines: {_returnLines.Count}";
    }

    private void ApplyExistingReturnLines(string returnNo)
    {
        if (string.IsNullOrWhiteSpace(returnNo))
        {
            return;
        }

        var existingLines = _lineStore.Load("sales-return-lines.json", returnNo);
        if (existingLines.Count == 0)
        {
            return;
        }

        foreach (var existingLine in existingLines)
        {
            var matched = _returnLines.FirstOrDefault(line =>
                (!string.IsNullOrWhiteSpace(existingLine.Sku) &&
                 line.Sku.Equals(existingLine.Sku, StringComparison.OrdinalIgnoreCase)) ||
                line.ProductName.Equals(existingLine.ProductName, StringComparison.OrdinalIgnoreCase));
            if (matched is null)
            {
                continue;
            }

            matched.ReturnQty = existingLine.Quantity;
            if (existingLine.UnitPrice > 0)
            {
                matched.Rate = existingLine.UnitPrice;
            }
        }

        DataGridRefreshHelper.RefreshItems(ReturnItemsGrid, _returnLines);
    }

    private DataRow? FindInvoiceRow(string invoiceNo)
    {
        var salesTable = _recordStore.Load(_salesSchema);
        return salesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadRowText(row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
    }

    private void ReturnItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeReturnLines();
            DataGridRefreshHelper.ScheduleRefresh(ReturnItemsGrid, _returnLines, Dispatcher);
            UpdateSummary();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void NormalizeReturnLines()
    {
        for (var index = 0; index < _returnLines.Count; index++)
        {
            var line = _returnLines[index];
            line.LineNo = index + 1;
            if (line.ReturnQty < 0)
            {
                line.ReturnQty = 0;
            }

            if (line.ReturnQty > line.SoldQty)
            {
                line.ReturnQty = line.SoldQty;
            }

            if (line.Rate < 0)
            {
                line.Rate = 0;
            }
        }
    }

    private void UpdateSummary()
    {
        var amount = _returnLines.Sum(line => line.ReturnQty * line.Rate);
        ReturnTotalText.Text = $"Return Total: {amount:0.00}";
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var returnNo = ReturnNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(returnNo))
        {
            MessageBox.Show(this, "Return No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var selectedInvoice = InvoiceComboBox.SelectedItem as InvoiceOption;
        if (selectedInvoice is null)
        {
            MessageBox.Show(this, "Select an invoice before saving sale return.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        NormalizeReturnLines();
        var selectedLines = _returnLines.Where(line => line.ReturnQty > 0).ToList();
        if (selectedLines.Count == 0)
        {
            MessageBox.Show(this, "Enter return quantity for at least one line item.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var returnAmount = selectedLines.Sum(line => line.ReturnQty * line.Rate);
        if (returnAmount <= 0)
        {
            MessageBox.Show(this, "Return amount must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["returnNo"] = returnNo;
        Values["returnDate"] = (ReturnDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["customer"] = selectedInvoice.Customer;
        Values["invoiceNo"] = selectedInvoice.InvoiceNo;
        Values["returnAmount"] = returnAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["reason"] = NotesTextBox.Text.Trim();

        var returnLines = selectedLines
            .Select((line, index) => new DocumentLine
            {
                DocumentNo = returnNo,
                LineNo = index + 1,
                Sku = line.Sku,
                ProductName = line.ProductName,
                Quantity = line.ReturnQty,
                UnitPrice = line.Rate,
                UnitCost = line.Rate,
                Warehouse = selectedInvoice.Warehouse
            })
            .ToList();
        _lineStore.Save("sales-return-lines.json", returnNo, returnLines);
        ProcessInvoiceRefund(selectedInvoice.InvoiceNo, returnNo, returnAmount, _previousReturnAmount);

        var message = _isEditMode
            ? $"Sale return {returnNo} updated and refund processed."
            : $"Sale return {returnNo} saved and refund processed.";
        MessageBox.Show(this, message, "Sale Return", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
        Close();
    }

    private void ProcessInvoiceRefund(string invoiceNo, string returnNo, decimal refundAmount, decimal previousRefundAmount)
    {
        var refundDelta = refundAmount - previousRefundAmount;
        if (refundDelta == 0)
        {
            return;
        }

        var salesTable = _recordStore.Load(_salesSchema);
        var invoiceRow = salesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadRowText(row, "invoiceNo").Equals(invoiceNo, StringComparison.OrdinalIgnoreCase));
        if (invoiceRow is null)
        {
            return;
        }

        var total = ReadDecimal(invoiceRow, "invoiceTotal");
        var paid = ReadDecimal(invoiceRow, "paymentAmount");
        var nextPaid = paid - refundDelta;
        if (nextPaid < 0)
        {
            nextPaid = 0;
        }
        else if (total > 0 && nextPaid > total)
        {
            nextPaid = total;
        }

        if (invoiceRow.Table.Columns.Contains("paymentAmount"))
        {
            invoiceRow["paymentAmount"] = nextPaid.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (invoiceRow.Table.Columns.Contains("paymentStatus"))
        {
            invoiceRow["paymentStatus"] = nextPaid >= total && total > 0
                ? "Paid"
                : nextPaid > 0
                    ? "Partial"
                    : "Unpaid";
        }

        if (invoiceRow.Table.Columns.Contains("paymentReferenceNo"))
        {
            invoiceRow["paymentReferenceNo"] = returnNo;
        }

        if (invoiceRow.Table.Columns.Contains("notes"))
        {
            var existingNotes = ReadRowText(invoiceRow, "notes");
            var refundNote = refundDelta >= 0
                ? $"Refund {refundDelta:0.00} processed via sale return {returnNo} on {DateTime.Today:yyyy-MM-dd}."
                : $"Refund adjustment {Math.Abs(refundDelta):0.00} reversed via sale return {returnNo} on {DateTime.Today:yyyy-MM-dd}.";
            invoiceRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
                ? refundNote
                : $"{existingNotes}{Environment.NewLine}{refundNote}";
        }

        _recordStore.Save(_salesSchema, salesTable);
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
    {
        return values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
    }

    private static DateTime? ParseDate(string text)
    {
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed)
            ? parsed
            : null;
    }

    private static decimal ReadDecimal(DataRow row, string column, decimal fallback = 0m)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        return ReadDecimal(row[column]?.ToString(), fallback);
    }

    private static decimal ReadDecimal(string? text, decimal fallback = 0m)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback;
    }

    private static string ReadRowText(DataRow row, string column, string fallback = "")
    {
        if (!row.Table.Columns.Contains(column))
        {
            return fallback;
        }

        var value = row[column]?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(value) ? fallback : value;
    }

    private static ModuleSchema BuildSalesSchema()
    {
        return new ModuleSchema
        {
            Id = "sales-list",
            Title = "Sales Invoices",
            StorageFile = "sales.json",
            Fields =
            [
                new FieldSchema { Key = "invoiceNo", Label = "Invoice No" },
                new FieldSchema { Key = "invoiceDate", Label = "Date" },
                new FieldSchema { Key = "customer", Label = "Customer" },
                new FieldSchema { Key = "warehouse", Label = "Warehouse" },
                new FieldSchema { Key = "sku", Label = "SKU" },
                new FieldSchema { Key = "productName", Label = "Product Name" },
                new FieldSchema { Key = "quantity", Label = "Quantity" },
                new FieldSchema { Key = "unitPrice", Label = "Unit Price" },
                new FieldSchema { Key = "invoiceTotal", Label = "Invoice Total" },
                new FieldSchema { Key = "paymentAmount", Label = "Payment Amount" },
                new FieldSchema { Key = "paymentStatus", Label = "Payment Status" },
                new FieldSchema { Key = "paymentReferenceNo", Label = "Payment Reference No" },
                new FieldSchema { Key = "notes", Label = "Notes" }
            ]
        };
    }

    private sealed class InvoiceOption
    {
        public string InvoiceNo { get; init; } = string.Empty;
        public string Customer { get; init; } = string.Empty;
        public DateTime? InvoiceDate { get; init; }
        public decimal InvoiceTotal { get; init; }
        public string PaymentStatus { get; init; } = "Unpaid";
        public string Warehouse { get; init; } = "Main Warehouse";

        public string DisplayText
        {
            get
            {
                var customerText = string.IsNullOrWhiteSpace(Customer) ? "Unknown Customer" : Customer;
                var dateText = InvoiceDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-";
                return $"{InvoiceNo} - {customerText} ({PaymentStatus}) [{dateText}] {InvoiceTotal:0.00}";
            }
        }
    }

    private sealed class ReturnLineItem
    {
        public int LineNo { get; set; }
        public string Sku { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public decimal SoldQty { get; set; }
        public decimal ReturnQty { get; set; }
        public decimal Rate { get; set; }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
