using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PurchaseReturnWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly DocumentLineStore _lineStore;
    private readonly JsonRecordStore _recordStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly ReturnPostingService _returnPostingService;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly PurchaseReturnQuantityService _returnQuantityService;
    private readonly ModuleSchema _purchaseSchema = BuildPurchaseSchema();
    private readonly List<PurchaseOption> _purchaseOptions = [];
    private readonly ObservableCollection<ReturnLineItem> _returnLines = [];
    private bool _isInitializing;
    private decimal _loadedSettledAmount;
    private decimal _previousReturnAmount;
    private string _loadedSettlementStatus = "Pending Settlement";
    private string _loadedSettlementNotes = string.Empty;
    private string _loadedSettlementMethod = string.Empty;
    private string _loadedSettlementAccount = string.Empty;
    private string _loadedLastSettlementDate = string.Empty;

    public PurchaseReturnWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        ErpWorkflowService workflowService,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _lineStore = lineStore;
        _workflowService = workflowService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        _schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _returnPostingService = new ReturnPostingService(_recordStore, _schemaCatalog);
        _paymentAccountLookup = new PaymentAccountLookupService(_recordStore, _schemaCatalog);
        _returnQuantityService = new PurchaseReturnQuantityService(_recordStore, _lineStore, _schemaCatalog);
        HeaderTitleText.Text = isEditMode ? "Edit Purchase Return" : "Create Purchase Return";
        ReturnDatePicker.SelectedDate = DateTime.Today;
        ReturnItemsGrid.ItemsSource = _returnLines;
        _paymentAccountLookup.BindPaymentAccountComboBox(SettlementAccountComboBox);
        SettlementMethodComboBox.SelectedIndex = 0;
        RecordSettlementCheckBox.IsChecked = false;
        SettlementPanel.IsEnabled = false;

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
                    PaidAmount = ReadDecimal(row, "paymentAmount"),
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
        _loadedSettledAmount = ReadDecimal(GetValue(values, "settledAmount"));
        _previousReturnAmount = ReadDecimal(GetValue(values, "returnAmount"));
        _loadedSettlementStatus = GetValue(values, "settlementStatus", "Pending Settlement");
        _loadedSettlementNotes = GetValue(values, "settlementNotes");
        _loadedSettlementMethod = GetValue(values, "settlementMethod");
        _loadedSettlementAccount = GetValue(values, "settlementAccount");
        _loadedLastSettlementDate = GetValue(values, "lastSettlementDate");
        ReturnNoTextBox.IsReadOnly = _isEditMode && !string.IsNullOrWhiteSpace(ReturnNoTextBox.Text);

        var settlementMethod = string.IsNullOrWhiteSpace(_loadedSettlementMethod)
            ? "Cash Received"
            : _loadedSettlementMethod;
        SelectComboByText(SettlementMethodComboBox, settlementMethod);
        if (string.IsNullOrWhiteSpace(SettlementMethodComboBox.Text))
        {
            SettlementMethodComboBox.Text = settlementMethod;
        }

        if (!string.IsNullOrWhiteSpace(_loadedSettlementAccount))
        {
            _paymentAccountLookup.BindPaymentAccountComboBox(
                SettlementAccountComboBox,
                _loadedSettlementAccount);
        }

        SettlementReferenceTextBox.Text = GetValue(values, "settlementReference");
        if (string.IsNullOrWhiteSpace(SettlementReferenceTextBox.Text))
        {
            SettlementReferenceTextBox.Text = GetValue(values, "settlementNotes");
        }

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
        UpdateSettlementUiState();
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

        var excludeReturnNo = _isEditMode ? ReturnNoTextBox.Text.Trim() : null;
        var returnedByLine = _returnQuantityService.LoadReturnedQuantitiesByLineKey(
            selectedPurchase.PurchaseNo,
            excludeReturnNo);

        foreach (var line in sourceLines.OrderBy(item => item.LineNo))
        {
            if (line.Quantity <= 0)
            {
                continue;
            }

            var productName = string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName;
            var lineKey = PurchaseReturnQuantityService.BuildLineKey(line.Sku, productName);
            var alreadyReturned = returnedByLine.GetValueOrDefault(lineKey);
            var remaining = Math.Max(0, line.Quantity - alreadyReturned);

            _returnLines.Add(new ReturnLineItem
            {
                LineNo = _returnLines.Count + 1,
                Sku = line.Sku,
                ProductName = productName,
                PurchasedQty = line.Quantity,
                AlreadyReturnedQty = alreadyReturned,
                RemainingQty = remaining,
                ReturnQty = 0,
                Rate = line.UnitPrice > 0 ? line.UnitPrice : line.UnitCost
            });
        }

        var fullyReturnedCount = _returnLines.Count(item => item.RemainingQty <= 0);
        PurchaseSummaryText.Text = _returnLines.Count == 0
            ? $"Purchase {selectedPurchase.PurchaseNo} has no item lines."
            : fullyReturnedCount == _returnLines.Count
                ? $"Purchase {selectedPurchase.PurchaseNo} | Supplier: {selectedPurchase.Supplier} | All items are already fully returned."
                : $"Purchase {selectedPurchase.PurchaseNo} | Supplier: {selectedPurchase.Supplier} | Lines: {_returnLines.Count} | Available to return: {_returnLines.Count - fullyReturnedCount}";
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

            if (line.ReturnQty > line.RemainingQty)
            {
                line.ReturnQty = line.RemainingQty;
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
        UpdateSettlementUiState();
    }

    private void RecordSettlementCheckBox_OnChanged(object sender, RoutedEventArgs e)
    {
        SettlementPanel.IsEnabled = RecordSettlementCheckBox.IsChecked == true;
        if (RecordSettlementCheckBox.IsChecked == true)
        {
            UpdateSettlementUiState();
        }
    }

    private void SettlementAmountTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }
    }

    private void UpdateSettlementUiState()
    {
        var returnAmount = CalculateReturnAmount();
        var purchasePaid = (PurchaseComboBox.SelectedItem as PurchaseOption)?.PaidAmount ?? 0m;
        var cashRefundDue = PurchaseReturnBalanceService.GetCashRefundDue(returnAmount, purchasePaid);
        var pendingCash = Math.Max(cashRefundDue - _loadedSettledAmount, 0m);
        PendingBalanceText.Text = cashRefundDue <= 0.01m
            ? "No cash settlement needed (unpaid purchase — return clears the payable)."
            : $"Pending cash refund for this return: Rs. {pendingCash:0.00}";

        var isFullySettled = returnAmount > 0 && pendingCash <= 0.01m;
        RecordSettlementCheckBox.IsEnabled = !isFullySettled && cashRefundDue > 0.01m;
        if (isFullySettled || cashRefundDue <= 0.01m)
        {
            RecordSettlementCheckBox.IsChecked = false;
            SettlementPanel.IsEnabled = false;
        }

        if (RecordSettlementCheckBox.IsChecked == true &&
            string.IsNullOrWhiteSpace(SettlementAmountTextBox.Text))
        {
            SettlementAmountTextBox.Text = pendingCash.ToString("0.00", CultureInfo.InvariantCulture);
        }

        var status = _isEditMode && RecordSettlementCheckBox.IsChecked != true
            ? _loadedSettlementStatus
            : ResolveSettlementStatus(_loadedSettledAmount, returnAmount, purchasePaid);
        PendingBalanceText.Text += $"  |  Status: {status}";

        SaveButton.Content = RecordSettlementCheckBox.IsChecked == true
            ? "Save Return & Process Settlement"
            : _isEditMode ? "Update Purchase Return" : "Save Purchase Return";
    }

    private decimal CalculateReturnAmount() =>
        _returnLines.Where(line => line.ReturnQty > 0).Sum(line => line.ReturnQty * line.Rate);

    private static string ResolveSettlementStatus(decimal settledAmount, decimal returnAmount) =>
        ResolveSettlementStatus(settledAmount, returnAmount, purchasePaidAmount: 0m);

    private static string ResolveSettlementStatus(
        decimal settledAmount,
        decimal returnAmount,
        decimal purchasePaidAmount) =>
        PurchaseReturnBalanceService.ResolveSettlementStatus(settledAmount, returnAmount, purchasePaidAmount);

    private static void SelectComboByText(ComboBox comboBox, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in comboBox.Items)
        {
            var text = item switch
            {
                ComboBoxItem comboBoxItem => comboBoxItem.Content?.ToString(),
                _ => item?.ToString()
            };

            if (text is not null && text.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                comboBox.Text = text;
                return;
            }
        }

        comboBox.Text = value;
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

        foreach (var line in selectedLines)
        {
            if (line.ReturnQty > line.RemainingQty + 0.0001m)
            {
                MessageBox.Show(
                    this,
                    $"Return quantity for '{line.ProductName}' cannot exceed available qty {line.RemainingQty:0.##}.",
                    "Validation",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
        }

        var returnAmount = selectedLines.Sum(line => line.ReturnQty * line.Rate);
        if (returnAmount <= 0)
        {
            MessageBox.Show(this, "Return amount must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["returnNo"] = returnNo;
        Values["returnDate"] = TransactionDateTimeHelper.ToStorageFromDatePicker(
            ReturnDatePicker.SelectedDate,
            TransactionDateTimeHelper.TryParseNullable(GetValue(Values, "returnDate")));
        Values["supplier"] = selectedPurchase.Supplier;
        Values["referenceBill"] = selectedPurchase.PurchaseNo;
        Values["returnAmount"] = returnAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["reason"] = NotesTextBox.Text.Trim();

        var settlementAmountThisSave = 0m;
        if (RecordSettlementCheckBox.IsChecked == true)
        {
            settlementAmountThisSave = ReadDecimal(SettlementAmountTextBox.Text);
            if (settlementAmountThisSave <= 0)
            {
                MessageBox.Show(this, "Settlement amount must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var pendingBeforeSettlement = Math.Max(returnAmount - _loadedSettledAmount, 0m);
            if (settlementAmountThisSave > pendingBeforeSettlement + 0.01m)
            {
                MessageBox.Show(
                    this,
                    $"Settlement amount cannot exceed the pending balance of Rs. {pendingBeforeSettlement:0.00}.",
                    "Validation",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            // Settlement is a cash refund against amounts already paid on the purchase.
            var maxRefundable = Math.Max(selectedPurchase.PaidAmount, 0m);
            if (maxRefundable <= 0.01m)
            {
                MessageBox.Show(
                    this,
                    "This purchase is unpaid, so there is no cash refund to settle. Save the return without settlement — it will clear the supplier payable for the returned amount.",
                    "Validation",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            if (settlementAmountThisSave > maxRefundable + 0.01m)
            {
                MessageBox.Show(
                    this,
                    $"Settlement cannot exceed the paid amount on purchase {selectedPurchase.PurchaseNo} (Rs. {maxRefundable:0.00}).",
                    "Validation",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            var settlementMethod = SettlementMethodComboBox.Text.Trim();
            if (string.IsNullOrWhiteSpace(settlementMethod) ||
                settlementMethod.Equals("Select Payment Method", StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Select a settlement method.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var settlementAccount = SettlementAccountComboBox.SelectedItem?.ToString()?.Trim()
                ?? SettlementAccountComboBox.Text.Trim();
            if (PaymentAccountLookupService.IsPlaceholderAccount(settlementAccount))
            {
                MessageBox.Show(this, "Select a payment account.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Values["settlementMethod"] = settlementMethod;
            Values["settlementAccount"] = PaymentAccountLookupService.ExtractAccountName(settlementAccount);
            Values["settlementReference"] = SettlementReferenceTextBox.Text.Trim();
            Values["lastSettlementDate"] = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        var totalSettledAmount = _loadedSettledAmount + settlementAmountThisSave;
        if (totalSettledAmount > returnAmount)
        {
            totalSettledAmount = returnAmount;
        }

        Values["settledAmount"] = totalSettledAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["settlementStatus"] = ResolveSettlementStatus(
            totalSettledAmount,
            returnAmount,
            selectedPurchase.PaidAmount);
        Values["status"] = Values["settlementStatus"].Equals("Completed", StringComparison.OrdinalIgnoreCase)
            ? "Completed"
            : "Pending";

        if (settlementAmountThisSave > 0)
        {
            var settlementNote =
                $"[{DateTime.Today:yyyy-MM-dd}] Rs. {settlementAmountThisSave:0.00} via {Values["settlementMethod"]} ({Values["settlementAccount"]})";
            if (!string.IsNullOrWhiteSpace(Values["settlementReference"]))
            {
                settlementNote += $" - {Values["settlementReference"]}";
            }

            var existingNotes = GetValue(Values, "settlementNotes");
            Values["settlementNotes"] = string.IsNullOrWhiteSpace(existingNotes)
                ? settlementNote
                : $"{existingNotes}{Environment.NewLine}{settlementNote}";
        }
        else
        {
            Values["settlementNotes"] = _loadedSettlementNotes;
            Values["settlementMethod"] = _loadedSettlementMethod;
            Values["settlementAccount"] = _loadedSettlementAccount;
            Values["lastSettlementDate"] = _loadedLastSettlementDate;
        }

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

        var previousLines = _lineStore.Load("purchase-return-lines.json", returnNo);
        var returnDate = TransactionDateTimeHelper.TryParseNullable(Values["returnDate"]) ?? DateTime.Today;
        try
        {
            _workflowService.ApplyPurchaseReturnStock(
                previousLines,
                returnLines,
                selectedPurchase.Warehouse,
                returnDate);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Update", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        _lineStore.Save("purchase-return-lines.json", returnNo, returnLines);

        try
        {
            _returnPostingService.PostPurchaseReturn(
                returnNo,
                returnDate,
                returnAmount);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Return saved, but GL posting failed: {ex.Message}",
                "Return Posting",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        var returnBalanceDelta = returnAmount - _previousReturnAmount;
        if (returnBalanceDelta != 0m)
        {
            try
            {
                _workflowService.AdjustContactBalance(
                    selectedPurchase.Supplier,
                    "Supplier",
                    -returnBalanceDelta);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"Return saved, but contact balance could not be updated: {ex.Message}",
                    "Contact Balance",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            try
            {
                new PurchaseReturnBalanceService(_recordStore, _schemaCatalog).ApplyReturnDelta(
                    selectedPurchase.PurchaseNo,
                    returnNo,
                    returnBalanceDelta);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    $"Return saved, but purchase balance could not be updated: {ex.Message}",
                    "Purchase Balance",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        _previousReturnAmount = returnAmount;

        if (settlementAmountThisSave > 0)
        {
            ProcessPurchaseRefund(
                selectedPurchase.PurchaseNo,
                returnNo,
                settlementAmountThisSave,
                Values["settlementMethod"] ?? string.Empty,
                Values["settlementAccount"] ?? string.Empty);
        }

        var message = settlementAmountThisSave > 0
            ? $"Purchase return {returnNo} saved. Settlement of Rs. {settlementAmountThisSave:0.00} recorded. Status: {Values["settlementStatus"]}."
            : _isEditMode
                ? $"Purchase return {returnNo} updated. Status: {Values["settlementStatus"]}."
                : $"Purchase return {returnNo} saved. Status: {Values["settlementStatus"]}.";
        WizardUiTestContext.ShowInformationIfAllowed(this, message, "Purchase Return");
        this.CloseWithResult(true);
    }

    private void ProcessPurchaseRefund(
        string purchaseNo,
        string returnNo,
        decimal settlementAmount,
        string settlementMethod,
        string paymentAccount)
    {
        var refundDelta = settlementAmount;
        if (refundDelta <= 0)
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
            var refundNote =
                $"Refund {refundDelta:0.00} via {settlementMethod} ({paymentAccount}) processed via purchase return {returnNo} on {DateTime.Today:yyyy-MM-dd}.";
            purchaseRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
                ? refundNote
                : $"{existingNotes}{Environment.NewLine}{refundNote}";
        }

        _recordStore.Save(_purchaseSchema, purchasesTable);

        try
        {
            _workflowService.RecordPurchaseReturnRefund(
                returnNo,
                purchaseNo,
                refundDelta,
                DateTime.Today,
                settlementMethod,
                paymentAccount);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Return settlement saved, but cash/bank GL posting failed: {ex.Message}",
                "Settlement Posting",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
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
        public decimal PaidAmount { get; init; }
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
        public decimal AlreadyReturnedQty { get; set; }
        public decimal RemainingQty { get; set; }
        public decimal ReturnQty { get; set; }
        public decimal Rate { get; set; }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}
