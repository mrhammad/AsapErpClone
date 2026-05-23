using System.Data;
using System.Globalization;
using System.Windows;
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

        HeaderTitleText.Text = _isReadOnly
            ? "View Purchase Order"
            : isEditMode ? "Edit Purchase Order" : "Create Purchase Order";
        SaveButton.Content = isEditMode ? "Update Purchase Order" : "Create Purchase Order";
        LoadSupplierOptions();
        LoadProductOptions();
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
        LocationComboBox.Text = "Main Warehouse";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        PoNoTextBox.Text = GetValue(values, "poNo");
        SupplierComboBox.Text = GetValue(values, "supplier");
        ReferenceNoTextBox.Text = GetValue(values, "referenceNo");
        PoDatePicker.SelectedDate = ParseDate(GetValue(values, "poDate")) ?? DateTime.Today;
        ExpectedDeliveryPicker.SelectedDate = ParseDate(GetValue(values, "expectedDate"));
        TermsDaysTextBox.Text = GetValue(values, "termsDays", "0");
        LocationComboBox.Text = GetValue(values, "location", "Main Warehouse");
        NotesTextBox.Text = GetValue(values, "notes");
        ShippingChargesTextBox.Text = GetValue(values, "shipping", "0");
        DiscountTextBox.Text = GetValue(values, "discount", "0");
        _poStatus = GetValue(values, "poStatus", "Pending");
        _convertedPurchaseNo = GetValue(values, "convertedPurchaseNo");
    }

    private bool IsPurchaseOrderConverted() =>
        !string.IsNullOrWhiteSpace(_convertedPurchaseNo) ||
        _poStatus.Equals("Completed", StringComparison.OrdinalIgnoreCase);

    private void UpdateConvertButtonVisibility()
    {
        ConvertToPurchaseButton.Visibility =
            _isEditMode && !_isReadOnly && !IsPurchaseOrderConverted()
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
                    new FieldSchema { Key = "firstName", Label = "First Name" },
                    new FieldSchema { Key = "lastName", Label = "Last Name" }
                ]
            };

            var contacts = _recordStore.Load(contactsSchema);
            var suppliers = contacts.Rows
                .Cast<DataRow>()
                .Where(IsSupplierContact)
                .Select(ResolveContactName)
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
            var schema = new ModuleSchema
            {
                Id = "products-list",
                Title = "Products",
                StorageFile = "products.json",
                Fields =
                [
                    new FieldSchema { Key = "name", Label = "Name" },
                    new FieldSchema { Key = "sku", Label = "SKU" },
                    new FieldSchema { Key = "hscCode", Label = "HS Code" },
                    new FieldSchema { Key = "unit", Label = "Unit" },
                    new FieldSchema { Key = "costPrice", Label = "Cost Price" }
                ]
            };

            var products = _recordStore.Load(schema);
            _productLookup.Clear();
            _productOptions = products.Rows
                .Cast<DataRow>()
                .Select(row => new ProductCatalogItem
                {
                    Name = row.Table.Columns.Contains("name") ? row["name"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    Sku = row.Table.Columns.Contains("sku") ? row["sku"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    HsCode = row.Table.Columns.Contains("hscCode") ? row["hscCode"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    Unit = row.Table.Columns.Contains("unit") ? row["unit"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    CostPrice = row.Table.Columns.Contains("costPrice") ? ParseDecimal(row["costPrice"]?.ToString()) : 0m
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item =>
                {
                    _productLookup[item.Name] = item;
                    return item.Name;
                })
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

    private static string ResolveContactName(DataRow row)
    {
        var contactName = row.Table.Columns.Contains("contactName")
            ? row["contactName"]?.ToString()?.Trim() ?? string.Empty
            : string.Empty;
        if (!string.IsNullOrWhiteSpace(contactName))
        {
            return contactName;
        }

        var firstName = row.Table.Columns.Contains("firstName")
            ? row["firstName"]?.ToString()?.Trim() ?? string.Empty
            : string.Empty;
        var lastName = row.Table.Columns.Contains("lastName")
            ? row["lastName"]?.ToString()?.Trim() ?? string.Empty
            : string.Empty;
        return $"{firstName} {lastName}".Trim();
    }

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

    private void PurchaseOrderItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (_isReadOnly)
        {
            return;
        }

        if (e.EditingElement is System.Windows.Controls.ComboBox combo)
        {
            combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();

            if (e.Row.Item is DocumentLine line)
            {
                ApplyProductText(line, combo.Text);
            }
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            UpdateLineSummary();
            RecalculateTotals();
            SchedulePurchaseOrderItemsGridRefresh();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void ProductComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        ApplySelectedProduct(sender);
    }

    private void ProductComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        ApplySelectedProduct(sender);
    }

    private void ApplySelectedProduct(object sender)
    {
        if (_isReadOnly)
        {
            return;
        }

        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        NormalizeLineNumbers();
        UpdateLineSummary();
        RecalculateTotals();
        SchedulePurchaseOrderItemsGridRefresh();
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

        if (sender is not System.Windows.Controls.Button button || button.DataContext is not DocumentLine line)
        {
            return;
        }

        _lines.Remove(line);
        NormalizeLineNumbers();
        RefreshPurchaseOrderItemsGrid();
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
            DialogResult = false;
            Close();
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
        Values["poStatus"] = IsPurchaseOrderConverted()
            ? "Completed"
            : _isEditMode
                ? _poStatus
                : "Pending";
        if (IsPurchaseOrderConverted())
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

        _lineStore.Save("purchase-order-lines.json", poNo, _lines);
        DialogResult = true;
        Close();
    }

    private void ConvertToPurchaseButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (_isReadOnly || IsPurchaseOrderConverted())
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

        if (_lines.Count == 0)
        {
            _lines = _lineStore.Load("purchase-order-lines.json", poNo);
        }

        if (_lines.Count == 0)
        {
            MessageBox.Show(this, "Add at least one item before converting to purchase.", "Convert to Purchase", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var purchaseNo = GenerateNextPurchaseNo();
        var purchaseLines = _lines
            .Select((line, index) => CloneLine(line, purchaseNo, index + 1))
            .ToList();

        var defaults = new Dictionary<string, string>
        {
            ["purchaseNo"] = purchaseNo,
            ["supplier"] = SupplierComboBox.Text.Trim(),
            ["referenceInvoiceNo"] = ReferenceNoTextBox.Text.Trim(),
            ["purchaseDate"] = (PoDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["termDays"] = TermsDaysTextBox.Text.Trim(),
            ["warehouse"] = LocationComboBox.Text.Trim(),
            ["purchaseOrderNo"] = poNo,
            ["status"] = "Draft",
            ["discount"] = DiscountTextBox.Text.Trim(),
            ["shippingCharges"] = ShippingChargesTextBox.Text.Trim(),
            ["notes"] = NotesTextBox.Text.Trim()
        };

        var wizard = new PurchaseWizardWindow(
            isEditMode: false,
            _lineStore,
            _calculationService,
            defaults,
            purchaseLines) { Owner = this };

        if (wizard.ShowDialog() != true)
        {
            return;
        }

        var savedPurchaseNo = SaveConvertedPurchaseRecord(wizard.Values, purchaseNo);
        MarkOrderAsConverted(poNo, savedPurchaseNo);
        _poStatus = "Completed";
        _convertedPurchaseNo = savedPurchaseNo;
        UpdateConvertButtonVisibility();
        MessageBox.Show(
            this,
            $"Purchase {savedPurchaseNo} was created from PO {poNo}.",
            "Converted to Purchase",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private string GenerateNextPurchaseNo()
    {
        var purchases = _recordStore.Load(BuildPurchaseSchema());
        var max = 0;
        foreach (DataRow row in purchases.Rows)
        {
            var raw = purchases.Columns.Contains("purchaseNo")
                ? row["purchaseNo"]?.ToString() ?? string.Empty
                : string.Empty;
            var digits = new string(raw.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            if (int.TryParse(digits, NumberStyles.Any, CultureInfo.InvariantCulture, out var value))
            {
                max = Math.Max(max, value);
            }
        }

        return $"PUR-{DateTime.Today:yyyy}-{(max + 1):0000}";
    }

    private void MarkOrderAsConverted(string poNo, string purchaseNo)
    {
        var schema = BuildPurchaseOrdersSchema();
        var table = _recordStore.Load(schema);
        var row = table.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("poNo") &&
                string.Equals(item["poNo"]?.ToString(), poNo, StringComparison.OrdinalIgnoreCase));
        if (row is null)
        {
            return;
        }

        if (table.Columns.Contains("poStatus"))
        {
            row["poStatus"] = "Completed";
        }

        if (table.Columns.Contains("convertedPurchaseNo"))
        {
            row["convertedPurchaseNo"] = purchaseNo;
        }

        if (table.Columns.Contains("notes"))
        {
            var note = $"Converted to purchase {purchaseNo} on {DateTime.Today:yyyy-MM-dd}.";
            var existing = row["notes"]?.ToString() ?? string.Empty;
            row["notes"] = string.IsNullOrWhiteSpace(existing)
                ? note
                : $"{existing}{Environment.NewLine}{note}";
        }

        _recordStore.Save(schema, table);
        _poStatus = "Completed";
        _convertedPurchaseNo = purchaseNo;
    }

    private string SaveConvertedPurchaseRecord(IDictionary<string, string?> values, string fallbackPurchaseNo)
    {
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        var purchasesSchema = schemaCatalog.GetSchemaOrDefault("purchases-list", "Purchases");
        var purchasesTable = _recordStore.Load(purchasesSchema);

        var purchaseNo = values.TryGetValue("purchaseNo", out var purchaseNoValue)
            ? purchaseNoValue?.Trim() ?? fallbackPurchaseNo
            : fallbackPurchaseNo;
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            purchaseNo = fallbackPurchaseNo;
        }

        var row = purchasesTable.Rows.Cast<DataRow>()
            .FirstOrDefault(item =>
                item.Table.Columns.Contains("purchaseNo") &&
                string.Equals(item["purchaseNo"]?.ToString()?.Trim(), purchaseNo, StringComparison.OrdinalIgnoreCase));

        row ??= purchasesTable.NewRow();
        foreach (var field in purchasesSchema.Fields)
        {
            row[field.Key] = values.TryGetValue(field.Key, out var fieldValue)
                ? fieldValue ?? string.Empty
                : string.Empty;
        }

        if (row.RowState == DataRowState.Detached)
        {
            purchasesTable.Rows.Add(row);
        }

        _recordStore.Save(purchasesSchema, purchasesTable);
        return purchaseNo;
    }

    private static DocumentLine CloneLine(DocumentLine source, string purchaseNo, int lineNo)
    {
        return new DocumentLine
        {
            DocumentNo = purchaseNo,
            LineNo = lineNo,
            Sku = source.Sku,
            ProductName = source.ProductName,
            Quantity = source.Quantity,
            UnitPrice = source.UnitPrice,
            UnitCost = source.UnitCost,
            ConversionFactor = source.ConversionFactor,
            ItemDiscount = source.ItemDiscount,
            AdtRate = source.AdtRate,
            HsCode = source.HsCode,
            UnitName = source.UnitName,
            BatchNumber = source.BatchNumber,
            ExpiryDate = source.ExpiryDate,
            GstRate = source.GstRate,
            Warehouse = source.Warehouse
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
        DialogResult = false;
        Close();
    }
}
