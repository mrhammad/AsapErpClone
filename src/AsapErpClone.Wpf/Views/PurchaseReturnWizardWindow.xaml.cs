using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PurchaseReturnWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly DocumentLineStore _lineStore;
    private readonly JsonRecordStore _recordStore;
    private readonly ModuleSchema _purchaseSchema = BuildPurchaseSchema();
    private readonly List<PurchaseOption> _purchaseOptions = [];
    private readonly ObservableCollection<ReturnLineItem> _returnLines = [];
    private bool _isInitializing;
    private decimal _previousReturnAmount;

    public PurchaseReturnWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _lineStore = lineStore;
        _recordStore = new JsonRecordStore("AsapErpClone");
        HeaderTitleText.Text = isEditMode ? "Edit Purchase Return" : "Create Purchase Return";
        ReturnDatePicker.SelectedDate = DateTime.Today;
        ReturnItemsGrid.ItemsSource = _returnLines;

        if (initialValues is not null && initialValues.TryGetValue("returnNo", out var returnNo))
        {
            ReturnNoTextBox.Text = returnNo ?? string.Empty;
        }

        LoadPurchases();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        UpdateSummary();
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);

    private void LoadPurchases()
    {
        _purchaseOptions.Clear();
        PurchaseComboBox.ItemsSource = null;
        try
        {
            var purchasesTable = _recordStore.Load(_purchaseSchema);
            var uniquePurchases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (DataRow row in purchasesTable.Rows)
            {
                var purchaseNo = ReadRowText(row, "purchaseNo");
                if (string.IsNullOrWhiteSpace(purchaseNo) || !uniquePurchases.Add(purchaseNo))
                {
                    continue;
                }

                _purchaseOptions.Add(new PurchaseOption
                {
                    PurchaseNo = purchaseNo,
                    Supplier = ReadRowText(row, "supplier"),
                    PurchaseDate = ParseDate(ReadRowText(row, "purchaseDate")),
                    GrandTotal = ReadDecimal(row, "grandTotal"),
                    PaymentStatus = ReadRowText(row, "paymentStatus", "Unpaid"),
                    Warehouse = ReadRowText(row, "warehouse", "Main Warehouse")
                });
            }

            _purchaseOptions.Sort((left, right) =>
            {
                var dateCompare = Nullable.Compare(right.PurchaseDate, left.PurchaseDate);
                if (dateCompare != 0)
                {
                    return dateCompare;
                }

                return string.Compare(right.PurchaseNo, left.PurchaseNo, StringComparison.OrdinalIgnoreCase);
            });

            PurchaseComboBox.ItemsSource = _purchaseOptions;
        }
        catch
        {
            PurchaseComboBox.ItemsSource = null;
        }
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        _isInitializing = true;
        ReturnNoTextBox.Text = GetValue(values, "returnNo");
        ReturnDatePicker.SelectedDate = ParseDate(GetValue(values, "returnDate")) ?? DateTime.Today;
        NotesTextBox.Text = GetValue(values, "reason");
        _previousReturnAmount = ReadDecimal(GetValue(values, "returnAmount"));
        ReturnNoTextBox.IsReadOnly = _isEditMode && !string.IsNullOrWhiteSpace(ReturnNoTextBox.Text);

        var purchaseNo = GetValue(values, "referenceBill");
        var selectedPurchase = _purchaseOptions.FirstOrDefault(item =>
            item.PurchaseNo.Equals(purchaseNo, StringComparison.OrdinalIgnoreCase));
        if (selectedPurchase is not null)
        {
            PurchaseComboBox.SelectedItem = selectedPurchase;
            if (_isEditMode)
            {
                PurchaseComboBox.IsEnabled = false;
            }

            LoadPurchaseLines(selectedPurchase);
            ApplyExistingReturnLines(ReturnNoTextBox.Text.Trim());
        }
        else
        {
            LoadPurchaseLines(null);
        }

        _isInitializing = false;
        UpdateSummary();
    }

    private void PurchaseComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        LoadPurchaseLines(PurchaseComboBox.SelectedItem as PurchaseOption);
        UpdateSummary();
    }

    private void LoadPurchaseLines(PurchaseOption? selectedPurchase)
    {
        _returnLines.Clear();
        if (selectedPurchase is null)
        {
            PurchaseSummaryText.Text = "Select a purchase invoice to load items.";
            return;
        }

        var sourceLines = _lineStore.Load("purchase-lines.json", selectedPurchase.PurchaseNo);
        if (sourceLines.Count == 0)
        {
            var fallbackRow = FindPurchaseRow(selectedPurchase.PurchaseNo);
            if (fallbackRow is not null)
            {
                sourceLines =
                [
                    new DocumentLine
                    {
                        DocumentNo = selectedPurchase.PurchaseNo,
                        LineNo = 1,
                        Sku = ReadRowText(fallbackRow, "sku"),
                        ProductName = ReadRowText(fallbackRow, "productName"),
                        Quantity = ReadDecimal(fallbackRow, "quantity", 1),
                        UnitPrice = ReadDecimal(fallbackRow, "unitCost"),
                        UnitCost = ReadDecimal(fallbackRow, "unitCost")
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
                PurchasedQty = line.Quantity,
                ReturnQty = 0,
                Rate = line.UnitPrice > 0 ? line.UnitPrice : line.UnitCost
            });
        }

        PurchaseSummaryText.Text = _returnLines.Count == 0
            ? $"Purchase {selectedPurchase.PurchaseNo} has no item lines."
            : $"Purchase {selectedPurchase.PurchaseNo} | Supplier: {selectedPurchase.Supplier} | Purchased lines: {_returnLines.Count}";
    }

    private void ApplyExistingReturnLines(string returnNo)
    {
        if (string.IsNullOrWhiteSpace(returnNo))
        {
            return;
        }

        var existingLines = _lineStore.Load("purchase-return-lines.json", returnNo);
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

    private DataRow? FindPurchaseRow(string purchaseNo)
    {
        var purchasesTable = _recordStore.Load(_purchaseSchema);
        return purchasesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadRowText(row, "purchaseNo").Equals(purchaseNo, StringComparison.OrdinalIgnoreCase));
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

            if (line.ReturnQty > line.PurchasedQty)
            {
                line.ReturnQty = line.PurchasedQty;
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

        var selectedPurchase = PurchaseComboBox.SelectedItem as PurchaseOption;
        if (selectedPurchase is null)
        {
            MessageBox.Show(this, "Select a purchase invoice before saving return.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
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
        Values["supplier"] = selectedPurchase.Supplier;
        Values["referenceBill"] = selectedPurchase.PurchaseNo;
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
                Warehouse = selectedPurchase.Warehouse
            })
            .ToList();
        _lineStore.Save("purchase-return-lines.json", returnNo, returnLines);
        ProcessPurchaseRefund(selectedPurchase.PurchaseNo, returnNo, returnAmount, _previousReturnAmount);

        var message = _isEditMode
            ? $"Purchase return {returnNo} updated and refund processed."
            : $"Purchase return {returnNo} saved and refund processed.";
        MessageBox.Show(this, message, "Purchase Return", MessageBoxButton.OK, MessageBoxImage.Information);
        DialogResult = true;
        Close();
    }

    private void ProcessPurchaseRefund(string purchaseNo, string returnNo, decimal refundAmount, decimal previousRefundAmount)
    {
        var refundDelta = refundAmount - previousRefundAmount;
        if (refundDelta == 0)
        {
            return;
        }

        var purchasesTable = _recordStore.Load(_purchaseSchema);
        var purchaseRow = purchasesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadRowText(row, "purchaseNo").Equals(purchaseNo, StringComparison.OrdinalIgnoreCase));
        if (purchaseRow is null)
        {
            return;
        }

        var total = ReadDecimal(purchaseRow, "grandTotal");
        var paid = ReadDecimal(purchaseRow, "paymentAmount");
        var nextPaid = paid - refundDelta;
        if (nextPaid < 0)
        {
            nextPaid = 0;
        }
        else if (total > 0 && nextPaid > total)
        {
            nextPaid = total;
        }

        if (purchaseRow.Table.Columns.Contains("paymentAmount"))
        {
            purchaseRow["paymentAmount"] = nextPaid.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (purchaseRow.Table.Columns.Contains("paymentStatus"))
        {
            purchaseRow["paymentStatus"] = nextPaid >= total && total > 0
                ? "Paid"
                : nextPaid > 0
                    ? "Partial"
                    : "Unpaid";
        }

        if (purchaseRow.Table.Columns.Contains("paymentReferenceNo"))
        {
            purchaseRow["paymentReferenceNo"] = returnNo;
        }

        if (purchaseRow.Table.Columns.Contains("notes"))
        {
            var existingNotes = ReadRowText(purchaseRow, "notes");
            var refundNote = refundDelta >= 0
                ? $"Refund {refundDelta:0.00} processed via purchase return {returnNo} on {DateTime.Today:yyyy-MM-dd}."
                : $"Refund adjustment {Math.Abs(refundDelta):0.00} reversed via purchase return {returnNo} on {DateTime.Today:yyyy-MM-dd}.";
            purchaseRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
                ? refundNote
                : $"{existingNotes}{Environment.NewLine}{refundNote}";
        }

        _recordStore.Save(_purchaseSchema, purchasesTable);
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

    private static ModuleSchema BuildPurchaseSchema()
    {
        return new ModuleSchema
        {
            Id = "purchases-list",
            Title = "Purchases",
            StorageFile = "purchases.json",
            Fields =
            [
                new FieldSchema { Key = "purchaseNo", Label = "Purchase No" },
                new FieldSchema { Key = "purchaseDate", Label = "Date" },
                new FieldSchema { Key = "supplier", Label = "Supplier" },
                new FieldSchema { Key = "warehouse", Label = "Warehouse" },
                new FieldSchema { Key = "sku", Label = "SKU" },
                new FieldSchema { Key = "productName", Label = "Product Name" },
                new FieldSchema { Key = "quantity", Label = "Quantity" },
                new FieldSchema { Key = "unitCost", Label = "Unit Cost" },
                new FieldSchema { Key = "grandTotal", Label = "Grand Total" },
                new FieldSchema { Key = "paymentAmount", Label = "Payment Amount" },
                new FieldSchema { Key = "paymentStatus", Label = "Payment Status" },
                new FieldSchema { Key = "paymentReferenceNo", Label = "Payment Reference No" },
                new FieldSchema { Key = "notes", Label = "Notes" }
            ]
        };
    }

    private sealed class PurchaseOption
    {
        public string PurchaseNo { get; init; } = string.Empty;
        public string Supplier { get; init; } = string.Empty;
        public DateTime? PurchaseDate { get; init; }
        public decimal GrandTotal { get; init; }
        public string PaymentStatus { get; init; } = "Unpaid";
        public string Warehouse { get; init; } = "Main Warehouse";

        public string DisplayText
        {
            get
            {
                var supplierText = string.IsNullOrWhiteSpace(Supplier) ? "Unknown Supplier" : Supplier;
                var dateText = PurchaseDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "-";
                return $"{PurchaseNo} - {supplierText} ({PaymentStatus}) [{dateText}] {GrandTotal:0.00}";
            }
        }
    }

    private sealed class ReturnLineItem
    {
        public int LineNo { get; set; }
        public string Sku { get; set; } = string.Empty;
        public string ProductName { get; set; } = string.Empty;
        public decimal PurchasedQty { get; set; }
        public decimal ReturnQty { get; set; }
        public decimal Rate { get; set; }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
