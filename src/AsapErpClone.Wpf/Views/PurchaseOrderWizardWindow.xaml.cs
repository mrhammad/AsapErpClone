using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using AsapErpClone.Wpf.Behaviors;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PurchaseOrderWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isReadOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;
    private readonly PurchaseOrderFulfillmentService _purchaseOrderFulfillment;
    private readonly PurchaseRecordService _purchaseRecordService;
    private readonly PurchaseAutoPostService _purchaseAutoPostService;
    private readonly PaymentRecordingService _paymentRecordingService;
    private readonly DocumentPaymentStore _documentPaymentStore;
    private List<DocumentLine> _lines = [];
    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _productOptions = [];
    private string _poStatus = "Pending";
    private string _convertedPurchaseNo = string.Empty;

    public PurchaseOrderWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        IDictionary<string, string>? initialValues = null,
        bool isReadOnly = false)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isReadOnly = isReadOnly;
        _lineStore = lineStore;
        _calculationService = calculationService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        _locationLookup = new LocationLookupService(_recordStore);
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _purchaseOrderFulfillment = new PurchaseOrderFulfillmentService(_recordStore, _lineStore, schemaCatalog);
        _purchaseRecordService = new PurchaseRecordService(_recordStore, _lineStore, schemaCatalog);
        var workflowService = new ErpWorkflowService(_recordStore, schemaCatalog, _lineStore, _calculationService);
        _documentPaymentStore = new DocumentPaymentStore("AsapErpClone");
        _paymentRecordingService = new PaymentRecordingService(_documentPaymentStore);
        _purchaseAutoPostService = new PurchaseAutoPostService(
            _recordStore,
            schemaCatalog,
            workflowService,
            paymentStore: _documentPaymentStore,
            paymentRecording: _paymentRecordingService,
            documentLineStore: _lineStore);

        HeaderTitleText.Text = _isReadOnly
            ? "View Purchase Order"
            : isEditMode ? "Edit Purchase Order" : "Create Purchase Order";
        SaveButton.Content = isEditMode ? "Update Purchase Order" : "Create Purchase Order";
        LoadSupplierOptions();
        LoadProductOptions();
        LoadLocationOptions();
        if (_isEditMode)
        {
            ApplyDefaults();
            if (initialValues is not null)
            {
                LoadValues(initialValues);
            }

            LoadLinesForCurrentDocument();
        }
        else
        {
            ResetCreateForm(initialValues);
        }

        RefreshPurchaseOrderItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();

        UpdateConvertButtonVisibility();

        if (_isReadOnly)
        {
            ApplyReadOnlyMode();
        }
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> ProductOptions => _productOptions;

    private void ResetCreateForm(IDictionary<string, string>? initialValues)
    {
        SupplierComboBox.Text = string.Empty;
        ReferenceNoTextBox.Text = string.Empty;
        NotesTextBox.Text = string.Empty;
        _lines = [];

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
    }

    private void ApplyDefaults()
    {
        if (string.IsNullOrWhiteSpace(PoNoTextBox.Text))
        {
            PoNoTextBox.Text = $"PO-{DateTime.Today:yyyy}-{DateTime.Now:HHmmss}";
        }

        PoDatePicker.SelectedDate = DateTime.Today;
        TermsDaysTextBox.Text = "0";
        ShippingChargesTextBox.Text = "0";
        DiscountTextBox.Text = "0";
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation();
    }

    private void LoadLocationOptions() =>
        _locationLookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);

    private void LoadValues(IDictionary<string, string> values)
    {
        PoNoTextBox.Text = GetValue(values, "poNo");
        SupplierComboBox.Text = GetValue(values, "supplier");
        ReferenceNoTextBox.Text = GetValue(values, "referenceNo");
        PoDatePicker.SelectedDate = ParseDate(GetValue(values, "poDate")) ?? DateTime.Today;
        ExpectedDeliveryPicker.SelectedDate = ParseDate(GetValue(values, "expectedDate"));
        TermsDaysTextBox.Text = GetValue(values, "termsDays", "0");
        LocationComboBox.Text = ResolveStoredLocationText(GetValue(values, "location"));
        NotesTextBox.Text = GetValue(values, "notes");
        ShippingChargesTextBox.Text = GetValue(values, "shipping", "0");
        DiscountTextBox.Text = GetValue(values, "discount", "0");
        _poStatus = GetValue(values, "poStatus", "Pending");
        _convertedPurchaseNo = GetValue(values, "convertedPurchaseNo");
        RefreshFulfillmentState();
    }

    private void RefreshFulfillmentState()
    {
        var poNo = PoNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        var summary = _purchaseOrderFulfillment.GetFulfillment(poNo);
        _poStatus = summary.Status;
        if (summary.RelatedPurchases.Count > 0)
        {
            _convertedPurchaseNo = string.Join(
                ", ",
                summary.RelatedPurchases.Select(item => item.PurchaseNo));
        }
    }

    private bool IsPurchaseOrderFullyReceived()
    {
        var poNo = PoNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return _poStatus.Equals("Completed", StringComparison.OrdinalIgnoreCase);
        }

        return _purchaseOrderFulfillment.GetFulfillment(poNo).IsFullyReceived;
    }

    private void UpdateConvertButtonVisibility()
    {
        ConvertToPurchaseButton.Visibility =
            _isEditMode && !_isReadOnly && !IsPurchaseOrderFullyReceived()
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void LoadSupplierOptions()
    {
        try
        {
            var contactsSchema = new ModuleSchema
            {
                Id = "contacts",
                Title = "Contacts",
                StorageFile = "contacts.json",
                Fields =
                [
                    new FieldSchema { Key = "contactType", Label = "Type" },
                    new FieldSchema { Key = "contactName", Label = "Name" },
                    new FieldSchema { Key = "businessName", Label = "Business Name" },
                    new FieldSchema { Key = "firstName", Label = "First Name" },
                    new FieldSchema { Key = "lastName", Label = "Last Name" }
                ]
            };

            var contacts = _recordStore.Load(contactsSchema);
            var suppliers = contacts.Rows
                .Cast<DataRow>()
                .Where(IsSupplierContact)
                .Select(ContactPartyMatcher.ResolveBusinessDisplayName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            SupplierComboBox.ItemsSource = suppliers;
        }
        catch
        {
            SupplierComboBox.ItemsSource = null;
        }
    }

    private void LoadProductOptions()
    {
        try
        {
            var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
            var catalogResolver = new ProductCatalogResolver(_recordStore, schemaCatalog);
            _productLookup.Clear();
            _productOptions = catalogResolver.LoadActiveSellableProducts()
                .Select(item =>
                {
                    var catalogItem = new ProductCatalogItem
                    {
                        Name = item.DisplayName,
                        Sku = item.Sku,
                        HsCode = item.HsCode,
                        Unit = item.Unit,
                        CostPrice = item.CostPrice
                    };
                    _productLookup[item.DisplayName] = catalogItem;
                    return item.DisplayName;
                })
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            _productLookup.Clear();
            _productOptions = [];
        }
    }

    private static bool IsSupplierContact(DataRow row)
    {
        var contactType = row.Table.Columns.Contains("contactType")
            ? row["contactType"]?.ToString() ?? string.Empty
            : string.Empty;
        return contactType.Contains("supplier", StringComparison.OrdinalIgnoreCase);
    }

    private static string ResolveContactName(DataRow row) => ContactPartyMatcher.ResolveBusinessDisplayName(row);

    private static string GetValue(IDictionary<string, string> values, string key, string fallback = "")
        => values.TryGetValue(key, out var value) ? value ?? fallback : fallback;

    private static DateTime? ParseDate(string text)
    {
        return DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var date)
            ? date
            : null;
    }

    private static decimal ParseDecimal(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private string ResolveStoredLocationText(string? preferred)
    {
        var explicitLocation = preferred?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(explicitLocation))
        {
            return explicitLocation;
        }

        return _locationLookup.ResolveDefaultLocation();
    }

    private static ModuleSchema BuildPurchaseSchema()
    {
        return new ModuleSchema
        {
            Id = "purchases-list",
            Title = "Purchases",
            StorageFile = "purchases.json",
            Fields = [new FieldSchema { Key = "purchaseNo", Label = "Purchase No" }]
        };
    }

    private static ModuleSchema BuildPurchaseOrdersSchema()
    {
        return new ModuleSchema
        {
            Id = "purchase-orders-list",
            Title = "Purchase Orders",
            StorageFile = "purchase-orders.json",
            Fields =
            [
                new FieldSchema { Key = "poNo", Label = "PO No" },
                new FieldSchema { Key = "referenceNo", Label = "Reference No" },
                new FieldSchema { Key = "poDate", Label = "PO Date" },
                new FieldSchema { Key = "supplier", Label = "Supplier" },
                new FieldSchema { Key = "expectedDate", Label = "Expected Date" },
                new FieldSchema { Key = "termsDays", Label = "Terms (Days)" },
                new FieldSchema { Key = "location", Label = "Location" },
                new FieldSchema { Key = "sku", Label = "SKU" },
                new FieldSchema { Key = "productName", Label = "Product Name" },
                new FieldSchema { Key = "orderedQty", Label = "Ordered Qty" },
                new FieldSchema { Key = "lineItemsCount", Label = "Line Items" },
                new FieldSchema { Key = "subtotal", Label = "SubTotal" },
                new FieldSchema { Key = "taxAmount", Label = "Tax Amount" },
                new FieldSchema { Key = "shipping", Label = "Shipping" },
                new FieldSchema { Key = "discount", Label = "Discount" },
                new FieldSchema { Key = "poAmount", Label = "PO Amount" },
                new FieldSchema { Key = "poStatus", Label = "Status" },
                new FieldSchema { Key = "convertedPurchaseNo", Label = "Converted Purchase No" },
                new FieldSchema { Key = "notes", Label = "Notes" }
            ]
        };
    }

    private void AddItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isReadOnly)
        {
            return;
        }

        var poNo = PoNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            MessageBox.Show(this, "Enter PO No before adding items.", "Order Items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new DocumentLine
        {
            DocumentNo = poNo,
            LineNo = _lines.Count + 1,
            Quantity = 1,
            UnitPrice = 0,
            UnitCost = 0,
            UnitName = "Pcs",
            Warehouse = LocationComboBox.Text.Trim()
        });
        RefreshPurchaseOrderItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void LoadLinesForCurrentDocument()
    {
        var poNo = PoNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(poNo)
            ? []
            : _lineStore.Load("purchase-order-lines.json", poNo);
        RefreshPurchaseOrderItemsGrid();
    }

    private void UpdateLineSummary()
    {
        if (_lines.Count == 0)
        {
            LineSummaryText.Text = "No items added.";
            return;
        }

        var totals = _calculationService.Calculate(_lines, 0, 0);
        LineSummaryText.Text = $"{_lines.Count} item(s), Qty {totals.TotalQuantity:0.##}, Subtotal {totals.Subtotal:0.00}";
    }

    private void RecalculateTotals()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = _lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var total = subtotal + tax + shipping - discount;
        if (total < 0)
        {
            total = 0;
        }

        SubtotalAmountText.Text = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        TaxAmountText.Text = tax.ToString("0.00", CultureInfo.InvariantCulture);
        TotalAmountText.Text = $"Total Amount: {total:0.00}";
    }

    private void RefreshPurchaseOrderItemsGrid() =>
        DataGridRefreshHelper.BindAndRefresh(PurchaseOrderItemsGrid, _lines);

    private void SchedulePurchaseOrderItemsGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(PurchaseOrderItemsGrid, _lines, Dispatcher);

    private void PurchaseOrderItemsGrid_OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (_isReadOnly)
        {
            return;
        }

        if (e.NewFocus is DataGridCell cell && !cell.IsEditing && !cell.IsReadOnly)
        {
            PurchaseOrderItemsGrid.BeginEdit(e);
        }
    }

    private void PurchaseOrderItemsGrid_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_isReadOnly)
        {
            return;
        }

        if (VisualTreeUtilities.FindAncestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        // Let delete / action buttons receive the click.
        if (VisualTreeUtilities.FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (VisualTreeUtilities.FindAncestor<ComboBox>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        var cell = VisualTreeUtilities.FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell != null && !cell.IsEditing && !cell.IsReadOnly)
        {
            PurchaseOrderItemsGrid.CurrentCell = new DataGridCellInfo(cell.DataContext, cell.Column);
            PurchaseOrderItemsGrid.BeginEdit(e);
            e.Handled = true;
        }
    }

    private void PurchaseOrderItemsGrid_OnCellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
    {
        if (_isReadOnly || e.EditAction == DataGridEditAction.Cancel)
        {
            return;
        }

        if (e.EditingElement is ComboBox combo &&
            e.Row.Item is DocumentLine line &&
            string.Equals(e.Column.Header?.ToString(), "Product", StringComparison.OrdinalIgnoreCase))
        {
            combo.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
            ApplyProductText(line, combo.Text);
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            UpdateLineSummary();
            RecalculateTotals();
            DataGridRefreshHelper.CommitEditAndRefresh(PurchaseOrderItemsGrid, _lines);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ProductComboBox_OnDropDownClosed(object sender, EventArgs e)
    {
        ApplySelectedProduct(sender, endEdit: true);
    }

    private void ProductComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not ComboBox combo || !combo.IsDropDownOpen)
        {
            return;
        }

        // Populate line data while dropdown is open; commit/refresh after it closes.
        ApplySelectedProduct(combo, endEdit: false);
    }

    private void ProductComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not ComboBox combo)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (combo.IsDropDownOpen || combo.IsKeyboardFocusWithin)
            {
                return;
            }

            ApplySelectedProduct(combo, endEdit: true);
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ApplySelectedProduct(object sender, bool endEdit)
    {
        if (_isReadOnly)
        {
            return;
        }

        if (sender is not ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        if (combo.SelectedItem is null && string.IsNullOrWhiteSpace(combo.Text))
        {
            return;
        }

        combo.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        NormalizeLineNumbers();
        UpdateLineSummary();
        RecalculateTotals();

        if (!endEdit)
        {
            return;
        }

        // Exit product cell edit and refresh so HS Code / Unit / Rate show immediately.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            DataGridRefreshHelper.CommitEditAndRefresh(PurchaseOrderItemsGrid, _lines);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ApplyProductText(DocumentLine line, string? text)
    {
        var selectedName = text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(selectedName))
        {
            return;
        }

        line.ProductName = selectedName;
        if (!_productLookup.TryGetValue(selectedName, out var product))
        {
            return;
        }

        line.ProductName = product.Name;
        line.Sku = product.Sku;
        line.HsCode = product.HsCode;
        if (!string.IsNullOrWhiteSpace(product.Unit))
        {
            line.UnitName = product.Unit;
        }

        if (line.UnitPrice <= 0 && product.CostPrice > 0)
        {
            line.UnitPrice = product.CostPrice;
        }

        if (line.UnitCost <= 0 && product.CostPrice > 0)
        {
            line.UnitCost = product.CostPrice;
        }
    }

    private void RemovePurchaseOrderItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isReadOnly)
        {
            return;
        }

        if (sender is not Button button || button.DataContext is not DocumentLine line)
        {
            return;
        }

        // Purchase order lines are a List (not ObservableCollection). Must end edit + refresh
        // or the grid stays stuck on the deleted/stale row.
        DataGridRefreshHelper.EndEditTransaction(PurchaseOrderItemsGrid, _lines);
        _lines.Remove(line);
        NormalizeLineNumbers();
        DataGridRefreshHelper.CommitEditAndRefresh(PurchaseOrderItemsGrid, _lines);
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void NormalizeLineNumbers()
    {
        var poNo = PoNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(poNo))
            {
                _lines[index].DocumentNo = poNo;
            }
        }
    }

    private void SummaryInput_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        RecalculateTotals();
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isReadOnly)
        {
            this.CloseWithResult(false);
            return;
        }

        var poNo = PoNoTextBox.Text.Trim();
        var supplier = SupplierComboBox.Text.Trim();
        var location = LocationComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            MessageBox.Show(this, "PO No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(supplier))
        {
            MessageBox.Show(this, "Supplier is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            MessageBox.Show(this, "Location is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_isEditMode && _lines.Count == 0)
        {
            _lines = _lineStore.Load("purchase-order-lines.json", poNo);
        }

        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = _lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var total = subtotal + tax + shipping - discount;
        if (total < 0)
        {
            total = 0;
        }

        Values["poNo"] = poNo;
        Values["supplier"] = supplier;
        Values["referenceNo"] = ReferenceNoTextBox.Text.Trim();
        Values["poDate"] = (PoDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["expectedDate"] = ExpectedDeliveryPicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        Values["termsDays"] = TermsDaysTextBox.Text.Trim();
        Values["location"] = location;
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
        Values["orderedQty"] = _lines.Sum(line => line.Quantity).ToString("0.##", CultureInfo.InvariantCulture);
        Values["subtotal"] = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxAmount"] = tax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["shipping"] = shipping.ToString("0.00", CultureInfo.InvariantCulture);
        Values["discount"] = discount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["poAmount"] = total.ToString("0.00", CultureInfo.InvariantCulture);
        _lineStore.Save("purchase-order-lines.json", poNo, _lines);
        var fulfillment = _purchaseOrderFulfillment.GetFulfillment(poNo);
        Values["receivedQty"] = fulfillment.ReceivedQty.ToString("0.##", CultureInfo.InvariantCulture);
        Values["pendingQty"] = fulfillment.PendingQty.ToString("0.##", CultureInfo.InvariantCulture);
        Values["poStatus"] = fulfillment.RelatedPurchases.Count > 0
            ? fulfillment.Status
            : _isEditMode
                ? _poStatus
                : "Pending";
        if (!string.IsNullOrWhiteSpace(_convertedPurchaseNo))
        {
            Values["convertedPurchaseNo"] = _convertedPurchaseNo;
        }

        Values["notes"] = NotesTextBox.Text.Trim();

        var first = _lines.FirstOrDefault();
        if (first is not null)
        {
            Values["sku"] = first.Sku;
            Values["productName"] = first.ProductName;
        }

        this.CloseWithResult(true);
    }

    private void ConvertToPurchaseButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isReadOnly || IsPurchaseOrderFullyReceived())
        {
            return;
        }

        if (!_isEditMode)
        {
            MessageBox.Show(this, "Create the purchase order first, then convert it to purchase.", "Convert to Purchase", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var poNo = PoNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            MessageBox.Show(this, "PO No is required for conversion.", "Convert to Purchase", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var poValues = _poValuesFromForm();
        if (PurchaseOrderReceiptHelper.TryCreateReceipt(
                this,
                poNo,
                poValues,
                _lineStore,
                _calculationService,
                _purchaseOrderFulfillment,
                _purchaseRecordService,
                out _,
                _purchaseAutoPostService,
                _paymentRecordingService,
                _documentPaymentStore))
        {
            UpdateConvertButtonVisibility();
            RefreshFulfillmentState();
        }
    }

    private Dictionary<string, string> _poValuesFromForm()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["poNo"] = PoNoTextBox.Text.Trim(),
            ["supplier"] = SupplierComboBox.Text.Trim(),
            ["referenceNo"] = ReferenceNoTextBox.Text.Trim(),
            ["location"] = LocationComboBox.Text.Trim(),
            ["termsDays"] = TermsDaysTextBox.Text.Trim(),
            ["discount"] = DiscountTextBox.Text.Trim(),
            ["shipping"] = ShippingChargesTextBox.Text.Trim(),
            ["notes"] = NotesTextBox.Text.Trim()
        };
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;
        public string Sku { get; init; } = string.Empty;
        public string HsCode { get; init; } = string.Empty;
        public string Unit { get; init; } = string.Empty;
        public decimal CostPrice { get; init; }
    }

    private void ApplyReadOnlyMode()
    {
        PoNoTextBox.IsReadOnly = true;
        SupplierComboBox.IsEnabled = false;
        ReferenceNoTextBox.IsReadOnly = true;
        PoDatePicker.IsEnabled = false;
        ExpectedDeliveryPicker.IsEnabled = false;
        TermsDaysTextBox.IsReadOnly = true;
        LocationComboBox.IsEnabled = false;
        NotesTextBox.IsReadOnly = true;
        ShippingChargesTextBox.IsReadOnly = true;
        DiscountTextBox.IsReadOnly = true;
        PurchaseOrderItemsGrid.IsReadOnly = true;
        AddItemButton.Visibility = Visibility.Collapsed;
        SaveButton.Visibility = Visibility.Collapsed;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }

    private void PrintDocumentButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.Print(this, BuildPrintModel());

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.ExportPdf(this, BuildPrintModel());

    private ErpDocumentPrintModel BuildPrintModel()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = _lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var total = subtotal + tax + shipping - discount;
        if (total < 0)
        {
            total = 0;
        }

        return new ErpDocumentPrintModel
        {
            DocumentTitle = "Purchase Order",
            DocumentNumber = PoNoTextBox.Text.Trim(),
            PartyLabel = "Supplier",
            PartyName = SupplierComboBox.Text.Trim(),
            HeaderFields =
            [
                new ErpDocumentPrintField { Label = "PO Date", Value = FormatPrintDate(PoDatePicker.SelectedDate) },
                new ErpDocumentPrintField { Label = "Expected Delivery", Value = FormatPrintDate(ExpectedDeliveryPicker.SelectedDate) },
                new ErpDocumentPrintField { Label = "Reference No", Value = ReferenceNoTextBox.Text.Trim() },
                new ErpDocumentPrintField { Label = "Terms (Days)", Value = TermsDaysTextBox.Text.Trim() },
                new ErpDocumentPrintField { Label = "Location", Value = LocationComboBox.Text.Trim() }
            ],
            Lines = _lines.ToList(),
            AmountLines =
            [
                new ErpDocumentPrintAmountLine { Label = "Subtotal", Value = subtotal.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Tax", Value = tax.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Shipping", Value = shipping.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Discount", Value = discount.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Grand Total", Value = total.ToString("0.00", CultureInfo.InvariantCulture), IsGrandTotal = true }
            ],
            Notes = NotesTextBox.Text.Trim()
        };
    }

    private static string FormatPrintDate(DateTime? date) =>
        date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
}
