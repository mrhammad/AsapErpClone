using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class SalesOrderWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;
    private readonly SalesPersonLookupService _salesPersonLookup;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly SalesStockAvailabilityService _stockAvailability;
    private readonly TaxScheduleService _taxScheduleService;
    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DataRow> _productRowsByName = new(StringComparer.OrdinalIgnoreCase);
    private ObservableCollection<DocumentLine> _lines = new();
    private List<string> _productOptions = [];
    private string _orderStatus = "Draft";

    public SalesOrderWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        IDictionary<string, string>? initialValues = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _lineStore = lineStore;
        _calculationService = calculationService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        _schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _locationLookup = new LocationLookupService(_recordStore);
        _salesPersonLookup = new SalesPersonLookupService(_recordStore);
        _stockAvailability = new SalesStockAvailabilityService(_recordStore, _schemaCatalog);
        _taxScheduleService = new TaxScheduleService(_recordStore, _schemaCatalog);

        HeaderTitleText.Text = isEditMode ? "Edit Sale Order" : "Create Sale Order";
        LoadCustomerOptions();
        LoadProductOptions();
        LoadLocationOptions();
        LoadSalesPersonOptions();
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

        UpdateAvailableQuantities();
        UpdateLineSummary();
        RefreshLineTaxRates();
    }

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> ProductOptions => _productOptions;

    private void ResetCreateForm(IDictionary<string, string>? initialValues)
    {
        CustomerComboBox.Text = string.Empty;
        CustomerPoTextBox.Text = string.Empty;
        NotesTextBox.Text = string.Empty;
        _lines = new ObservableCollection<DocumentLine>();

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        RefreshSalesOrderItemsGrid();
        UpdateAvailableQuantities();
    }

    private void ApplyDefaults()
    {
        if (string.IsNullOrWhiteSpace(OrderNoTextBox.Text))
        {
            OrderNoTextBox.Text = $"SO-{DateTime.Today:yyyy}-{DateTime.Now:HHmmss}";
        }

        OrderDatePicker.SelectedDate = DateTime.Today;
        ExpectedDeliveryPicker.SelectedDate = DateTime.Today.AddDays(7);
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation();
        _salesPersonLookup.BindSalesPersonComboBox(SalesPersonComboBox);
        ShippingChargesTextBox.Text = "0";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        OrderNoTextBox.Text = GetValue(values, "orderNo");
        CustomerComboBox.Text = GetValue(values, "customer");
        OrderDatePicker.SelectedDate = ParseDate(GetValue(values, "orderDate")) ?? DateTime.Today;
        ExpectedDeliveryPicker.SelectedDate = ParseDate(GetValue(values, "deliveryDate"));
        CustomerPoTextBox.Text = GetValue(values, "customerPo");
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation(GetValue(values, "location"));
        _salesPersonLookup.BindSalesPersonComboBox(
            SalesPersonComboBox,
            GetValue(values, "salesPerson"));
        ShippingChargesTextBox.Text = GetValue(values, "shippingCharges", "0");
        NotesTextBox.Text = GetValue(values, "notes");
        _orderStatus = GetValue(values, "orderStatus", "Draft");
    }

    private void LoadLocationOptions() =>
        _locationLookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);

    private void LoadSalesPersonOptions() =>
        _salesPersonLookup.BindSalesPersonComboBox(SalesPersonComboBox);

    private static string GetSalesPersonValue(ComboBox combo)
    {
        return combo.SelectedItem?.ToString()?.Trim() ?? combo.Text.Trim();
    }

    private void LoadCustomerOptions()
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
            var customers = contacts.Rows
                .Cast<DataRow>()
                .Where(IsCustomerContact)
                .Select(ResolveContactName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            CustomerComboBox.ItemsSource = customers;
        }
        catch
        {
            CustomerComboBox.ItemsSource = null;
        }
    }

    private void LoadProductOptions()
    {
        try
        {
            var schema = _schemaCatalog.GetSchemaOrDefault("products-list", "Products");
            var products = _recordStore.Load(schema);
            _productLookup.Clear();
            _productRowsByName.Clear();
            _productOptions = products.Rows
                .Cast<DataRow>()
                .Select(row => new ProductCatalogItem
                {
                    Name = row.Table.Columns.Contains("name") ? row["name"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    Sku = row.Table.Columns.Contains("sku") ? row["sku"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    HsCode = row.Table.Columns.Contains("hscCode") ? row["hscCode"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    Unit = row.Table.Columns.Contains("unit") ? row["unit"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
                    CostPrice = row.Table.Columns.Contains("costPrice") ? ParseDecimal(row["costPrice"]?.ToString()) : 0m,
                    SalePrice = row.Table.Columns.Contains("salePrice") ? ParseDecimal(row["salePrice"]?.ToString()) : 0m,
                    TaxSchedule = row.Table.Columns.Contains("taxSchedule") ? row["taxSchedule"]?.ToString()?.Trim() ?? string.Empty : string.Empty
                })
                .Where(item => !string.IsNullOrWhiteSpace(item.Name))
                .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(group => group.First())
                .OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
                .Select(item =>
                {
                    _productLookup[item.Name] = item;
                    if (products.Rows.Cast<DataRow>().FirstOrDefault(row =>
                            string.Equals(row["name"]?.ToString()?.Trim(), item.Name, StringComparison.OrdinalIgnoreCase)) is DataRow productRow)
                    {
                        _productRowsByName[item.Name] = productRow;
                    }

                    return item.Name;
                })
                .ToList();
        }
        catch
        {
            _productLookup.Clear();
            _productRowsByName.Clear();
            _productOptions = [];
        }
    }

    private void CustomerComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        RefreshLineTaxRates();

    private void CustomerComboBox_OnLostFocus(object sender, RoutedEventArgs e) =>
        RefreshLineTaxRates();

    private void RefreshLineTaxRates()
    {
        foreach (var line in _lines)
        {
            ApplyLineTaxRates(line);
        }

        RecalculateTotals();
        ScheduleSalesOrderItemsGridRefresh();
    }

    private void ApplyLineTaxRates(DocumentLine line)
    {
        if (string.IsNullOrWhiteSpace(line.ProductName))
        {
            return;
        }

        if (_productRowsByName.TryGetValue(line.ProductName, out var productRow))
        {
            var rates = _taxScheduleService.ResolveProductLineRates(productRow, ResolveCustomerIsFiler());
            line.GstRate = rates.GstRate;
            line.AdtRate = rates.AdtRate;
            return;
        }

        if (_productLookup.TryGetValue(line.ProductName, out var product) &&
            !string.IsNullOrWhiteSpace(product.TaxSchedule))
        {
            var resolved = _taxScheduleService.ResolveRates(product.TaxSchedule, ResolveCustomerIsFiler());
            if (resolved is not null)
            {
                line.GstRate = resolved.GstRate;
                line.AdtRate = resolved.AdtRate;
            }
        }
    }

    private bool ResolveCustomerIsFiler()
    {
        var customerName = CustomerComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(customerName))
        {
            return true;
        }

        try
        {
            var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            var contacts = _recordStore.Load(contactsSchema);
            var row = contacts.Rows.Cast<DataRow>().FirstOrDefault(contact =>
            {
                var name = contact.Table.Columns.Contains("contactName")
                    ? contact["contactName"]?.ToString()?.Trim() ?? string.Empty
                    : string.Empty;
                var business = contact.Table.Columns.Contains("businessName")
                    ? contact["businessName"]?.ToString()?.Trim() ?? string.Empty
                    : string.Empty;
                return name.Equals(customerName, StringComparison.OrdinalIgnoreCase) ||
                       business.Equals(customerName, StringComparison.OrdinalIgnoreCase);
            });

            if (row is null)
            {
                return true;
            }

            var filer = row.Table.Columns.Contains("filer") ? row["filer"]?.ToString() : null;
            return TaxScheduleService.IsCustomerFiler(filer);
        }
        catch
        {
            return true;
        }
    }

    private static decimal CalculateLineTax(IReadOnlyList<DocumentLine> lines)
    {
        decimal tax = 0;
        foreach (var line in lines)
        {
            var baseAmount = line.Quantity * line.UnitPrice;
            tax += baseAmount * (line.GstRate / 100m);
            tax += baseAmount * (line.AdtRate / 100m);
        }

        return tax;
    }

    private static bool IsCustomerContact(DataRow row)
    {
        var contactType = row.Table.Columns.Contains("contactType")
            ? row["contactType"]?.ToString() ?? string.Empty
            : string.Empty;

        return contactType.Contains("customer", StringComparison.OrdinalIgnoreCase);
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

    private void AddItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        var orderNo = OrderNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(orderNo))
        {
            MessageBox.Show(this, "Enter Order No before adding items.", "Order Items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new DocumentLine
        {
            DocumentNo = orderNo,
            LineNo = _lines.Count + 1,
            Quantity = 1,
            UnitPrice = 0,
            UnitCost = 0,
            UnitName = "Pcs",
            Warehouse = LocationComboBox.Text.Trim()
        });

        UpdateAvailableQuantities();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void LoadLinesForCurrentDocument()
    {
        var orderNo = OrderNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(orderNo)
            ? new ObservableCollection<DocumentLine>()
            : new ObservableCollection<DocumentLine>(_lineStore.Load("sales-orders-lines.json", orderNo));
        RefreshSalesOrderItemsGrid();
        UpdateAvailableQuantities();
        RefreshLineTaxRates();
    }

    private void RefreshSalesOrderItemsGrid() =>
        DataGridRefreshHelper.BindAndRefresh(SalesOrderItemsGrid, _lines);

    private void ScheduleSalesOrderItemsGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(SalesOrderItemsGrid, _lines, Dispatcher);

    private void SalesOrderItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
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
            UpdateAvailableQuantities();
            UpdateLineSummary();
            RecalculateTotals();
            ScheduleSalesOrderItemsGridRefresh();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void LocationComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateAvailableQuantities();

    private void LocationComboBox_OnLostFocus(object sender, RoutedEventArgs e) =>
        UpdateAvailableQuantities();

    private void UpdateAvailableQuantities()
    {
        var location = LocationComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            location = _locationLookup.ResolveDefaultLocation();
        }

        foreach (var line in _lines)
        {
            line.Warehouse = location;
            line.AvailableQuantity = string.IsNullOrWhiteSpace(line.Sku)
                ? 0
                : _stockAvailability.GetAvailableQuantity(line.Sku, location);
        }

        ScheduleSalesOrderItemsGridRefresh();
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
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        NormalizeLineNumbers();
        UpdateAvailableQuantities();
        UpdateLineSummary();
        RecalculateTotals();
        ScheduleSalesOrderItemsGridRefresh();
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

        if (product.SalePrice > 0)
        {
            line.UnitPrice = product.SalePrice;
        }
        else if (product.CostPrice > 0)
        {
            line.UnitPrice = product.CostPrice;
        }

        if (product.CostPrice > 0)
        {
            line.UnitCost = product.CostPrice;
        }

        if (line.Quantity <= 0)
        {
            line.Quantity = 1;
        }

        var location = LocationComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            location = _locationLookup.ResolveDefaultLocation();
        }

        line.Warehouse = location;
        line.AvailableQuantity = string.IsNullOrWhiteSpace(line.Sku)
            ? 0
            : _stockAvailability.GetAvailableQuantity(line.Sku, location);

        ApplyLineTaxRates(line);
    }

    private void RemoveSalesOrderItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not DocumentLine line)
        {
            return;
        }

        _lines.Remove(line);
        NormalizeLineNumbers();
        UpdateAvailableQuantities();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void NormalizeLineNumbers()
    {
        var orderNo = OrderNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(orderNo))
            {
                _lines[index].DocumentNo = orderNo;
            }
        }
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
        var tax = CalculateLineTax(_lines);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax + shipping;

        SubtotalAmountText.Text = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        TaxAmountText.Text = tax.ToString("0.00", CultureInfo.InvariantCulture);
        TotalAmountText.Text = $"Total Amount: {total:0.00}";
    }

    private void SummaryInput_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        RecalculateTotals();
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var orderNo = OrderNoTextBox.Text.Trim();
        var customer = CustomerComboBox.Text.Trim();
        var location = LocationComboBox.Text.Trim();
        var salesPerson = GetSalesPersonValue(SalesPersonComboBox);
        if (string.IsNullOrWhiteSpace(orderNo))
        {
            MessageBox.Show(this, "Order No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(customer))
        {
            MessageBox.Show(this, "Customer is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_isEditMode && _lines.Count == 0)
        {
            _lines = new ObservableCollection<DocumentLine>(_lineStore.Load("sales-orders-lines.json", orderNo));
            RefreshSalesOrderItemsGrid();
        }

        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = CalculateLineTax(_lines);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax + shipping;
        var qty = _lines.Sum(line => line.Quantity);
        var first = _lines.FirstOrDefault();

        Values["orderNo"] = orderNo;
        Values["customer"] = customer;
        Values["orderDate"] = (OrderDatePicker.SelectedDate ?? DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Values["deliveryDate"] = ExpectedDeliveryPicker.SelectedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        Values["customerPo"] = CustomerPoTextBox.Text.Trim();
        Values["location"] = location;
        Values["salesPerson"] = salesPerson;
        Values["subtotal"] = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxAmount"] = tax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["shippingCharges"] = shipping.ToString("0.00", CultureInfo.InvariantCulture);
        Values["orderTotal"] = total.ToString("0.00", CultureInfo.InvariantCulture);
        Values["quantity"] = qty.ToString("0.##", CultureInfo.InvariantCulture);
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
        Values["orderStatus"] = _isEditMode ? _orderStatus : "Draft";
        Values["notes"] = NotesTextBox.Text.Trim();

        if (first is not null)
        {
            Values["sku"] = first.Sku;
            Values["productName"] = first.ProductName;
        }

        _lineStore.Save("sales-orders-lines.json", orderNo, _lines.ToList());
        DialogResult = true;
        Close();
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;

        public string Sku { get; init; } = string.Empty;

        public string HsCode { get; init; } = string.Empty;

        public string Unit { get; init; } = string.Empty;

        public decimal CostPrice { get; init; }

        public decimal SalePrice { get; init; }

        public string TaxSchedule { get; init; } = string.Empty;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void PrintDocumentButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.Print(this, BuildPrintModel());

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.ExportPdf(this, BuildPrintModel());

    private ErpDocumentPrintModel BuildPrintModel()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = CalculateLineTax(_lines);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax + shipping;

        return new ErpDocumentPrintModel
        {
            DocumentTitle = "Sale Order",
            DocumentNumber = OrderNoTextBox.Text.Trim(),
            PartyLabel = "Customer",
            PartyName = CustomerComboBox.Text.Trim(),
            HeaderFields =
            [
                new ErpDocumentPrintField { Label = "Order Date", Value = FormatPrintDate(OrderDatePicker.SelectedDate) },
                new ErpDocumentPrintField { Label = "Expected Delivery", Value = FormatPrintDate(ExpectedDeliveryPicker.SelectedDate) },
                new ErpDocumentPrintField { Label = "Customer PO", Value = CustomerPoTextBox.Text.Trim() },
                new ErpDocumentPrintField { Label = "Location", Value = LocationComboBox.Text.Trim() },
                new ErpDocumentPrintField { Label = "Sales Person", Value = GetSalesPersonValue(SalesPersonComboBox) }
            ],
            Lines = _lines.ToList(),
            AmountLines =
            [
                new ErpDocumentPrintAmountLine { Label = "Subtotal", Value = subtotal.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Tax", Value = tax.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Shipping", Value = shipping.ToString("0.00", CultureInfo.InvariantCulture) },
                new ErpDocumentPrintAmountLine { Label = "Grand Total", Value = total.ToString("0.00", CultureInfo.InvariantCulture), IsGrandTotal = true }
            ],
            Notes = NotesTextBox.Text.Trim()
        };
    }

    private static string FormatPrintDate(DateTime? date) =>
        date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
}
