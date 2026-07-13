using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class SalesReturnWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly JsonRecordStore _recordStore;
    private readonly ErpWorkflowService _workflowService;
    private readonly ReturnPostingService _returnPostingService;
    private readonly SalesReturnQuantityService _returnQuantityService;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly ModuleSchema _salesSchema;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly List<InvoiceOption> _invoiceOptions = [];
    private readonly ObservableCollection<ReturnLineItem> _returnLines = [];
    private bool _isInitializing;
    private bool _isReturnNoReadOnly;
    private bool _refundAmountIsManual;
    private bool _isUpdatingRefundAmount;
    private decimal _previousReturnAmount;
    private decimal _previousRefundAmount;

    public SalesReturnWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        ErpWorkflowService workflowService,
        IDictionary<string, string>? initialValues = null,
        bool isViewOnly = false)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewOnly = isViewOnly;
        _lineStore = lineStore;
        _workflowService = workflowService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _schemaCatalog = schemaCatalog;
        _salesSchema = schemaCatalog.GetSchemaOrDefault("sales-list", "Sales Invoices");
        _returnPostingService = new ReturnPostingService(_recordStore, schemaCatalog);
        _returnQuantityService = new SalesReturnQuantityService(_recordStore, _lineStore);
        _paymentAccountLookup = new PaymentAccountLookupService(_recordStore);
        HeaderTitleText.Text = isViewOnly
            ? "View Sale Return"
            : isEditMode
                ? "Edit Sale Return"
                : "Create Sale Return";

        RefundMethodComboBox.SelectedIndex = 0;
        _paymentAccountLookup.BindPaymentAccountComboBox(RefundPaymentAccountComboBox);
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
        UpdateRefundUiState();

        if (_isViewOnly)
        {
            ApplyViewOnlyMode();
        }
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
        _previousRefundAmount = ReadDecimal(GetValue(values, "refundAmount"));
        _refundAmountIsManual = false;

        var refundStatus = GetValue(values, "refundProcessed");
        ProcessRefundCheckBox.IsChecked = _previousRefundAmount > 0 ||
                                            SalesReturnRefundStatus.IsCashRefundProcessed(refundStatus);

        SelectComboByText(RefundMethodComboBox, GetValue(values, "refundMethod", "Cash Refund"));
        _paymentAccountLookup.BindPaymentAccountComboBox(
            RefundPaymentAccountComboBox,
            GetValue(values, "paymentAccount"));
        RefundReferenceTextBox.Text = GetValue(values, "refundReference");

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

        if (!_isViewOnly && _isEditMode && SalesReturnRefundStatus.IsFinalized(GetValue(values, "refundProcessed")))
        {
            ApplyViewOnlyMode();
        }
    }

    private void ApplyViewOnlyMode()
    {
        SaveButton.Visibility = Visibility.Collapsed;
        CancelButton.Content = "Close";

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, CancelButton))
            {
                continue;
            }

            child.IsEnabled = false;
        }

        ReturnItemsGrid.IsReadOnly = true;
    }

    private static IEnumerable<Control> EnumerateInputControls(DependencyObject parent)
    {
        var count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < count; i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (child is Control control)
            {
                yield return control;
            }

            foreach (var nested in EnumerateInputControls(child))
            {
                yield return nested;
            }
        }
    }


    private void InvoiceComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var selectedInvoice = InvoiceComboBox.SelectedItem as InvoiceOption;
        _refundAmountIsManual = false;
        LoadInvoiceLines(selectedInvoice);
        UpdateSummary();
    }

    private void ProcessRefundCheckBox_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        _refundAmountIsManual = false;
        UpdateRefundUiState();
    }

    private void UpdateRefundUiState()
    {
        var selectedInvoice = InvoiceComboBox.SelectedItem as InvoiceOption;
        var returnAmount = _returnLines.Where(line => line.ReturnQty > 0).Sum(line => line.ReturnQty * line.Rate);
        var invoicePaid = GetInvoicePaidAmount(selectedInvoice);

        if (!_isInitializing && !_isEditMode && selectedInvoice is not null)
        {
            if (invoicePaid <= 0)
            {
                ProcessRefundCheckBox.IsChecked = false;
            }
            else if (selectedInvoice.InvoiceTotal > 0 && invoicePaid >= selectedInvoice.InvoiceTotal)
            {
                ProcessRefundCheckBox.IsChecked = true;
            }
        }

        if (selectedInvoice is not null && invoicePaid <= 0 && !_isInitializing)
        {
            ProcessRefundCheckBox.IsChecked = false;
        }

        var processRefund = ProcessRefundCheckBox.IsChecked == true;
        RefundPanel.IsEnabled = processRefund;
        ProcessRefundCheckBox.IsEnabled = !_isViewOnly && (selectedInvoice is null || invoicePaid > 0);

        if (selectedInvoice is null)
        {
            RefundHintText.Text = "Select an invoice to configure refund options.";
        }
        else if (invoicePaid <= 0)
        {
            RefundHintText.Text =
                $"Invoice {selectedInvoice.InvoiceNo} is unpaid. Stock and customer receivable will be adjusted — no cash refund.";
        }
        else if (invoicePaid < selectedInvoice.InvoiceTotal)
        {
            RefundHintText.Text =
                $"Invoice partially paid ({invoicePaid:0.00} of {selectedInvoice.InvoiceTotal:0.00}). " +
                $"Cash refund is optional and capped at {invoicePaid:0.00}.";
        }
        else
        {
            RefundHintText.Text =
                "Invoice fully paid. Enable to record cash/bank refund (up to amount paid on invoice).";
        }

        if (processRefund)
        {
            if (!_refundAmountIsManual)
            {
                var suggestedRefund = returnAmount > 0
                    ? Math.Min(returnAmount, invoicePaid > 0 ? invoicePaid : returnAmount)
                    : invoicePaid;
                _isUpdatingRefundAmount = true;
                RefundAmountTextBox.Text = suggestedRefund.ToString("0.00", CultureInfo.InvariantCulture);
                _isUpdatingRefundAmount = false;
            }
        }
        else if (!_refundAmountIsManual)
        {
            _isUpdatingRefundAmount = true;
            RefundAmountTextBox.Text = "0.00";
            _isUpdatingRefundAmount = false;
        }

        SaveButton.Content = processRefund
            ? "Save Return & Process Refund"
            : _isEditMode ? "Update Sale Return" : "Save Return";
    }

    private decimal GetInvoicePaidAmount(InvoiceOption? selectedInvoice)
    {
        if (selectedInvoice is null)
        {
            return 0m;
        }

        var invoiceRow = FindInvoiceRow(selectedInvoice.InvoiceNo);
        return invoiceRow is null ? 0m : ReadDecimal(invoiceRow, "paymentAmount");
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

        var excludeReturnNo = _isEditMode ? ReturnNoTextBox.Text.Trim() : null;
        var returnedByLine = _returnQuantityService.LoadReturnedQuantitiesByLineKey(
            selectedInvoice.InvoiceNo,
            excludeReturnNo);

        foreach (var line in sourceLines.OrderBy(item => item.LineNo))
        {
            if (line.Quantity <= 0)
            {
                continue;
            }

            var productName = string.IsNullOrWhiteSpace(line.ProductName) ? line.Sku : line.ProductName;
            var lineKey = SalesReturnQuantityService.BuildLineKey(line.Sku, productName);
            var alreadyReturned = returnedByLine.GetValueOrDefault(lineKey);
            var remaining = Math.Max(0, line.Quantity - alreadyReturned);

            var returnLine = new ReturnLineItem
            {
                LineNo = _returnLines.Count + 1,
                Sku = line.Sku,
                ProductName = productName,
                SoldQty = line.Quantity,
                AlreadyReturnedQty = alreadyReturned,
                RemainingQty = remaining,
                ReturnQty = 0,
                Rate = line.UnitPrice > 0 ? line.UnitPrice : line.UnitCost
            };
            returnLine.QuantityChanged += OnReturnLineQuantityChanged;
            _returnLines.Add(returnLine);
        }

        var fullyReturnedCount = _returnLines.Count(item => item.RemainingQty <= 0);
        InvoiceSummaryText.Text = _returnLines.Count == 0
            ? $"Invoice {selectedInvoice.InvoiceNo} has no item lines."
            : fullyReturnedCount == _returnLines.Count
                ? $"Invoice {selectedInvoice.InvoiceNo} | Customer: {selectedInvoice.Customer} | All items are already fully returned."
                : $"Invoice {selectedInvoice.InvoiceNo} | Customer: {selectedInvoice.Customer} | Lines: {_returnLines.Count} | Available to return: {_returnLines.Count - fullyReturnedCount}";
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

    private void OnReturnLineQuantityChanged(object? sender, EventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        _refundAmountIsManual = false;
        NormalizeReturnLines();
        UpdateSummary();
    }

    private void ReturnItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            _refundAmountIsManual = false;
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
        UpdateRefundUiState();
    }

    private void RefundAmountTextBox_OnTextChanged(object sender, TextChangedEventArgs e)
    {
        if (_isInitializing || _isUpdatingRefundAmount)
        {
            return;
        }

        _refundAmountIsManual = true;
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e) =>
        SaveReturn();

    private void SaveReturn()
    {
        if (_isViewOnly || SaveButton.Visibility != Visibility.Visible)
        {
            return;
        }

        if (!TryBuildReturnSaveContext(out var context))
        {
            return;
        }

        var previousLines = _lineStore.Load("sales-return-lines.json", context.ReturnNo);
        var returnDate = TransactionDateTimeHelper.TryParseNullable(context.ReturnDate) ?? DateTime.Today;
        try
        {
            _workflowService.ApplySalesReturnStock(
                previousLines,
                context.ReturnLines,
                context.SelectedInvoice.Warehouse,
                returnDate);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this, ex.Message, "Stock Update", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        Values["returnNo"] = context.ReturnNo;
        Values["returnDate"] = context.ReturnDate;
        Values["customer"] = context.SelectedInvoice.Customer;
        Values["invoiceNo"] = context.SelectedInvoice.InvoiceNo;
        Values["returnAmount"] = context.ReturnAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["refundMethod"] = context.RefundMethod;
        Values["refundAmount"] = context.RefundAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["paymentAccount"] = context.PaymentAccount;
        Values["refundReference"] = context.RefundReference;
        Values["refundProcessed"] = InvoiceReturnBalanceService.ResolveRefundStatus(
            context.RefundAmount,
            context.ReturnAmount,
            GetInvoicePaidAmount(context.SelectedInvoice));
        Values["reason"] = NotesTextBox.Text.Trim();

        _lineStore.Save("sales-return-lines.json", context.ReturnNo, context.ReturnLines);

        try
        {
            var costAmount = ReturnPostingService.CalculateReturnCost(context.ReturnLines);
            _returnPostingService.PostSalesReturn(
                context.ReturnNo,
                returnDate,
                context.SelectedInvoice.InvoiceNo,
                context.ReturnAmount,
                costAmount);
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

        var returnBalanceDelta = context.ReturnAmount - _previousReturnAmount;
        if (returnBalanceDelta != 0m)
        {
            try
            {
                _workflowService.AdjustContactBalance(
                    context.SelectedInvoice.Customer,
                    "Customer",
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
        }

        try
        {
            if (returnBalanceDelta != 0m)
            {
                new InvoiceReturnBalanceService(_recordStore, _schemaCatalog).ApplyReturnDelta(
                    context.SelectedInvoice.InvoiceNo,
                    context.ReturnNo,
                    returnBalanceDelta);
            }

            if (context.RefundAmount > 0)
            {
                ProcessInvoiceRefund(
                    context.SelectedInvoice.InvoiceNo,
                    context.ReturnNo,
                    context.RefundAmount,
                    _previousRefundAmount,
                    context.RefundMethod,
                    context.PaymentAccount,
                    context.RefundReference);
            }

            ReconcileInvoicePaymentStatus(context.SelectedInvoice.InvoiceNo);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Return saved, but invoice payment status could not be updated: {ex.Message}",
                "Invoice Adjustment",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _previousRefundAmount = context.RefundAmount;
        _previousReturnAmount = context.ReturnAmount;

        var message = context.RefundAmount > 0
            ? _isEditMode
                ? $"Sale return {context.ReturnNo} updated and refund of {context.RefundAmount:0.00} processed."
                : $"Sale return {context.ReturnNo} saved and refund of {context.RefundAmount:0.00} processed."
            : _isEditMode
                ? $"Sale return {context.ReturnNo} updated. Stock restored and customer receivable adjusted."
                : $"Sale return {context.ReturnNo} saved. Stock restored and customer receivable adjusted.";
        WizardUiTestContext.ShowInformationIfAllowed(this, message, "Sale Return");
        this.CloseWithResult(true);
    }

    private bool TryBuildReturnSaveContext(out ReturnSaveContext? context)
    {
        context = null;
        var returnNo = ReturnNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(returnNo))
        {
            MessageBox.Show(this, "Return No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var selectedInvoice = InvoiceComboBox.SelectedItem as InvoiceOption;
        if (selectedInvoice is null)
        {
            MessageBox.Show(this, "Select an invoice before saving sale return.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        NormalizeReturnLines();
        var selectedLines = _returnLines.Where(line => line.ReturnQty > 0).ToList();
        if (selectedLines.Count == 0)
        {
            MessageBox.Show(this, "Enter return quantity for at least one line item.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        foreach (var line in selectedLines)
        {
            if (line.ReturnQty > line.RemainingQty)
            {
                MessageBox.Show(
                    this,
                    $"Return quantity for '{line.ProductName}' cannot exceed {line.RemainingQty:0.##}. " +
                    $"Sold: {line.SoldQty:0.##}, already returned on other sale returns: {line.AlreadyReturnedQty:0.##}.",
                    "Validation",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return false;
            }
        }

        var returnAmount = selectedLines.Sum(line => line.ReturnQty * line.Rate);
        if (returnAmount <= 0)
        {
            MessageBox.Show(this, "Return amount must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        var processRefund = ProcessRefundCheckBox.IsChecked == true;
        var invoiceRow = FindInvoiceRow(selectedInvoice.InvoiceNo);
        var invoicePaid = invoiceRow is null ? 0 : ReadDecimal(invoiceRow, "paymentAmount");

        decimal refundAmount;
        string refundMethod;
        string paymentAccount;
        string refundReference;

        if (processRefund)
        {
            refundAmount = ReadDecimal(RefundAmountTextBox.Text, returnAmount);
            if (refundAmount <= 0)
            {
                MessageBox.Show(this, "Refund amount must be greater than zero.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (refundAmount > returnAmount)
            {
                MessageBox.Show(this, $"Refund amount cannot exceed the return total ({returnAmount:0.00}).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (invoicePaid > 0 && refundAmount > invoicePaid)
            {
                MessageBox.Show(this, $"Refund amount cannot exceed the invoice paid amount ({invoicePaid:0.00}).", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            paymentAccount = GetComboValue(RefundPaymentAccountComboBox);
            if (PaymentAccountLookupService.IsPlaceholderAccount(paymentAccount))
            {
                MessageBox.Show(this, "Select a payment account for the refund.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            refundMethod = GetComboValue(RefundMethodComboBox);
            if (string.IsNullOrWhiteSpace(refundMethod))
            {
                MessageBox.Show(this, "Refund method is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            refundReference = RefundReferenceTextBox.Text.Trim();
        }
        else
        {
            refundAmount = 0m;
            refundMethod = "Credit Note";
            paymentAccount = string.Empty;
            refundReference = string.Empty;
        }

        context = new ReturnSaveContext
        {
            ReturnNo = returnNo,
            ReturnDate = TransactionDateTimeHelper.ToStorageFromDatePicker(
                ReturnDatePicker.SelectedDate,
                TransactionDateTimeHelper.TryParseNullable(GetValue(Values, "returnDate"))),
            SelectedInvoice = selectedInvoice,
            ReturnAmount = returnAmount,
            RefundAmount = refundAmount,
            RefundMethod = refundMethod,
            PaymentAccount = paymentAccount,
            RefundReference = refundReference,
            ReturnLines = selectedLines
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
                .ToList()
        };

        return true;
    }

    private void ProcessInvoiceRefund(
        string invoiceNo,
        string returnNo,
        decimal refundAmount,
        decimal previousRefundAmount,
        string refundMethod,
        string paymentAccount,
        string refundReference)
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

        if (invoiceRow.Table.Columns.Contains("paymentReferenceNo"))
        {
            invoiceRow["paymentReferenceNo"] = string.IsNullOrWhiteSpace(refundReference) ? returnNo : refundReference;
        }

        if (invoiceRow.Table.Columns.Contains("paymentMethod"))
        {
            invoiceRow["paymentMethod"] = refundMethod;
        }

        if (invoiceRow.Table.Columns.Contains("paymentAccount"))
        {
            invoiceRow["paymentAccount"] = paymentAccount;
        }

        if (invoiceRow.Table.Columns.Contains("notes"))
        {
            var existingNotes = ReadRowText(invoiceRow, "notes");
            var refundNote = refundDelta >= 0
                ? $"Refund {refundDelta:0.00} via {refundMethod} ({paymentAccount}) on sale return {returnNo} on {DateTime.Today:yyyy-MM-dd}."
                : $"Refund adjustment {Math.Abs(refundDelta):0.00} reversed via sale return {returnNo} on {DateTime.Today:yyyy-MM-dd}.";
            invoiceRow["notes"] = string.IsNullOrWhiteSpace(existingNotes)
                ? refundNote
                : $"{existingNotes}{Environment.NewLine}{refundNote}";
        }

        _recordStore.Save(_salesSchema, salesTable);
    }

    private void ReconcileInvoicePaymentStatus(string invoiceNo)
    {
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            return;
        }

        var salesTable = _recordStore.Load(_salesSchema);
        var invoiceRow = salesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(row => ReadRowText(row, "invoiceNo").Equals(invoiceNo.Trim(), StringComparison.OrdinalIgnoreCase));
        if (invoiceRow is null)
        {
            return;
        }

        new InvoiceReturnBalanceService(_recordStore, _schemaCatalog).ReconcileRow(invoiceRow);
        _recordStore.Save(_salesSchema, salesTable);
    }

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
    {
        return values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : fallback;
    }

    private static string GetComboValue(ComboBox combo)
    {
        return combo.SelectedItem switch
        {
            ComboBoxItem item => item.Content?.ToString()?.Trim() ?? string.Empty,
            null => combo.Text.Trim(),
            var selected => selected.ToString()?.Trim() ?? string.Empty
        };
    }

    private static void SelectComboByText(ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in combo.Items)
        {
            var text = item switch
            {
                ComboBoxItem comboItem => comboItem.Content?.ToString(),
                _ => item?.ToString()
            };

            if (string.Equals(text, value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }

        if (combo.IsEditable)
        {
            combo.Text = value;
        }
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

    private sealed class ReturnSaveContext
    {
        public string ReturnNo { get; init; } = string.Empty;
        public string ReturnDate { get; init; } = string.Empty;
        public InvoiceOption SelectedInvoice { get; init; } = null!;
        public decimal ReturnAmount { get; init; }
        public decimal RefundAmount { get; init; }
        public string RefundMethod { get; init; } = string.Empty;
        public string PaymentAccount { get; init; } = string.Empty;
        public string RefundReference { get; init; } = string.Empty;
        public List<DocumentLine> ReturnLines { get; init; } = [];
    }

    private sealed class ReturnLineItem : INotifyPropertyChanged
    {
        private decimal _returnQty;
        private decimal _rate;

        public event PropertyChangedEventHandler? PropertyChanged;

        public event EventHandler? QuantityChanged;

        public int LineNo { get; set; }

        public string Sku { get; set; } = string.Empty;

        public string ProductName { get; set; } = string.Empty;

        public decimal SoldQty { get; set; }

        public decimal AlreadyReturnedQty { get; set; }

        public decimal RemainingQty { get; set; }

        public decimal ReturnQty
        {
            get => _returnQty;
            set
            {
                if (SetField(ref _returnQty, value))
                {
                    QuantityChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        public decimal Rate
        {
            get => _rate;
            set
            {
                if (SetField(ref _rate, value))
                {
                    QuantityChanged?.Invoke(this, EventArgs.Empty);
                }
            }
        }

        private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return false;
            }

            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
            return true;
        }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }
}
