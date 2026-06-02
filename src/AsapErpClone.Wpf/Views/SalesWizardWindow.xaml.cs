using System.Collections.ObjectModel;
using System.Data;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class SalesWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly SalesStockAvailabilityService _stockAvailability;
    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);

    private ObservableCollection<DocumentLine> _lines = new();
    private List<string> _productOptions = [];
    private string _savedStatus = "Draft";
    private bool _isPaymentInitializing;
    private bool _isPaymentAmountManuallyEdited;
    private bool _suppressPaymentAmountTracking;

    public SalesWizardWindow(
        bool isEditMode,
        DocumentLineStore lineStore,
        DocumentCalculationService calculationService,
        IDictionary<string, string>? initialValues = null,
        IReadOnlyList<DocumentLine>? initialLines = null,
        bool isViewOnly = false,
        DocumentPaymentRecord? chequePayment = null)
    {
        InitializeComponent();
        _isEditMode = isEditMode;
        _isViewOnly = isViewOnly;
        _lineStore = lineStore;
        _calculationService = calculationService;
        _recordStore = new JsonRecordStore("AsapErpClone");
        var schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _locationLookup = new LocationLookupService(_recordStore);
        _paymentAccountLookup = new PaymentAccountLookupService(_recordStore, schemaCatalog);
        _stockAvailability = new SalesStockAvailabilityService(_recordStore, schemaCatalog);

        HeaderTitleText.Text = isViewOnly
            ? "View Invoice"
            : isEditMode
                ? "Sales Edit"
                : "Sales Create";
        LoadCustomerOptions();
        LoadProductOptions();
        LoadLocationOptions();
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountComboBox);
        if (_isEditMode)
        {
            ApplyDefaults();
            if (initialValues is not null)
            {
                LoadValues(initialValues);
            }

            LoadLinesForCurrentDocument();
        }
        else if (initialLines is not null && initialLines.Count > 0)
        {
            ApplyDefaults();
            if (initialValues is not null)
            {
                LoadValues(initialValues);
            }

            _lines = new ObservableCollection<DocumentLine>();
            var invoiceNo = InvoiceNoTextBox.Text.Trim();
            foreach (var line in initialLines.Select((item, index) => CloneLine(item, invoiceNo, index + 1)))
            {
                _lines.Add(line);
            }
            RefreshInvoiceItemsGrid();
        }
        else
        {
            ResetCreateForm(initialValues);
        }

        UpdateLineSummary();
        RecalculateTotals();

        if (chequePayment is not null)
        {
            ChequeDetailsPanel.BindPayment(chequePayment);
        }

        if (_isViewOnly)
        {
            ApplyViewOnlyMode();
        }
    }

    private void ApplyViewOnlyMode()
    {
        SaveButton.Content = "Close";
        SaveButton.Click -= SaveButton_OnClick;
        SaveButton.Click += (_, _) =>
        {
            DialogResult = false;
            Close();
        };

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, SaveButton) || ReferenceEquals(child, CancelButton))
            {
                continue;
            }

            child.IsEnabled = false;
        }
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

    public Dictionary<string, string?> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyList<string> ProductOptions => _productOptions;

    private void ResetCreateForm(IDictionary<string, string>? initialValues)
    {
        CustomerComboBox.Text = string.Empty;
        CustomerPoTextBox.Text = string.Empty;
        NotesTextBox.Text = string.Empty;
        _savedStatus = "Draft";
        _lines = new ObservableCollection<DocumentLine>();

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        RefreshInvoiceItemsGrid();
    }

    private void ApplyDefaults()
    {
        if (string.IsNullOrWhiteSpace(InvoiceNoTextBox.Text))
        {
            InvoiceNoTextBox.Text = $"INV-{DateTime.Today:yyyy}-{DateTime.Now:HHmmss}";
        }

        InvoiceDatePicker.SelectedDate = DateTime.Today;
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation();
        TermDaysTextBox.Text = "0";
        ShippingChargesTextBox.Text = "0";
        DiscountTextBox.Text = "0";

        _isPaymentInitializing = true;
        AddPaymentCheckBox.IsChecked = true;
        PaymentMethodComboBox.SelectedIndex = 0;
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountComboBox);
        PaymentReferenceNoTextBox.Text = InvoiceNoTextBox.Text.Trim();
        PaymentDatePicker.SelectedDate = InvoiceDatePicker.SelectedDate ?? DateTime.Today;
        SetPaymentAmount(0m, false);
        _isPaymentInitializing = false;
        UpdatePaymentInputState();
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        InvoiceNoTextBox.Text = GetValue(values, "invoiceNo");
        CustomerComboBox.Text = GetValue(values, "customer");
        CustomerPoTextBox.Text = GetValue(values, "socPoNo");
        InvoiceDatePicker.SelectedDate = ParseDate(GetValue(values, "invoiceDate")) ?? DateTime.Today;
        TermDaysTextBox.Text = GetValue(values, "termDays", "0");
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation(GetValue(values, "warehouse"));
        _savedStatus = GetValue(values, "status", "Draft");

        ShippingChargesTextBox.Text = GetValue(values, "shippingCharges", "0");
        DiscountTextBox.Text = GetValue(values, "discount", "0");
        _isPaymentInitializing = true;
        var addPayment = GetValue(values, "addPayment", "false").Equals("true", StringComparison.OrdinalIgnoreCase);
        AddPaymentCheckBox.IsChecked = addPayment;
        SetPaymentAmount(ParseDecimal(GetValue(values, "paymentAmount", "0")), markManualEdit: addPayment);
        var paymentMethod = GetValue(values, "paymentMethod", "Cash");
        SelectComboByText(PaymentMethodComboBox, paymentMethod);
        if (string.IsNullOrWhiteSpace(PaymentMethodComboBox.Text))
        {
            PaymentMethodComboBox.Text = paymentMethod;
        }

        _paymentAccountLookup.BindPaymentAccountComboBox(
            PaymentAccountComboBox,
            GetValue(values, "paymentAccount"));
        PaymentReferenceNoTextBox.Text = GetValue(values, "paymentReferenceNo", GetValue(values, "invoiceNo"));
        PaymentDatePicker.SelectedDate = ParseDate(GetValue(values, "paymentDate")) ??
                                         ParseDate(GetValue(values, "invoiceDate")) ??
                                         DateTime.Today;
        _isPaymentInitializing = false;
        UpdatePaymentInputState();
        NotesTextBox.Text = GetValue(values, "notes");
    }

    private void LoadLocationOptions() =>
        _locationLookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);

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
                    new FieldSchema { Key = "costPrice", Label = "Cost Price" },
                    new FieldSchema { Key = "salePrice", Label = "Sale Price" }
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
                    CostPrice = row.Table.Columns.Contains("costPrice") ? ParseDecimal(row["costPrice"]?.ToString()) : 0m,
                    SalePrice = row.Table.Columns.Contains("salePrice") ? ParseDecimal(row["salePrice"]?.ToString()) : 0m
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

    private static void SelectComboByText(System.Windows.Controls.ComboBox combo, string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        foreach (var item in combo.Items.OfType<System.Windows.Controls.ComboBoxItem>())
        {
            if (string.Equals(item.Content?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    private void InvoiceDatePicker_OnSelectedDateChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isPaymentInitializing || AddPaymentCheckBox.IsChecked != true)
        {
            return;
        }

        if (!PaymentDatePicker.SelectedDate.HasValue)
        {
            PaymentDatePicker.SelectedDate = InvoiceDatePicker.SelectedDate ?? DateTime.Today;
        }
    }

    private void PaymentToggle_OnChanged(object sender, RoutedEventArgs e)
    {
        if (_isPaymentInitializing)
        {
            return;
        }

        UpdatePaymentInputState();
        if (AddPaymentCheckBox.IsChecked == true)
        {
            if (string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text))
            {
                PaymentReferenceNoTextBox.Text = InvoiceNoTextBox.Text.Trim();
            }

            if (!PaymentDatePicker.SelectedDate.HasValue)
            {
                PaymentDatePicker.SelectedDate = InvoiceDatePicker.SelectedDate ?? DateTime.Today;
            }

            if (!_isPaymentAmountManuallyEdited || ParseDecimal(PaymentAmountTextBox.Text) <= 0m)
            {
                SyncPaymentAmountToCurrentTotal();
            }
        }
        else
        {
            SetPaymentAmount(0m, false);
        }
    }

    private void PaymentAmountTextBox_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isPaymentInitializing || _suppressPaymentAmountTracking)
        {
            return;
        }

        _isPaymentAmountManuallyEdited = true;
    }

    private void UpdatePaymentInputState()
    {
        var enabled = AddPaymentCheckBox.IsChecked == true;
        PaymentAmountTextBox.IsEnabled = enabled;
        PaymentMethodComboBox.IsEnabled = enabled;
        PaymentAccountComboBox.IsEnabled = enabled;
        PaymentReferenceNoTextBox.IsEnabled = enabled;
        PaymentDatePicker.IsEnabled = enabled;
    }

    private void SetPaymentAmount(decimal amount, bool markManualEdit)
    {
        _suppressPaymentAmountTracking = true;
        PaymentAmountTextBox.Text = amount.ToString("0.00", CultureInfo.InvariantCulture);
        _suppressPaymentAmountTracking = false;
        _isPaymentAmountManuallyEdited = markManualEdit;
    }

    private void AddItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        var invoiceNo = InvoiceNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            MessageBox.Show(this, "Enter Invoice No before adding items.", "Line Items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new DocumentLine
        {
            DocumentNo = invoiceNo,
            LineNo = _lines.Count + 1,
            Quantity = 1,
            UnitPrice = 0,
            UnitCost = 0,
            UnitName = "Pcs",
            Warehouse = LocationComboBox.Text.Trim()
        });

        UpdateLineSummary();
        RecalculateTotals();
    }

    private void LoadLinesForCurrentDocument()
    {
        var invoiceNo = InvoiceNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(invoiceNo)
            ? new ObservableCollection<DocumentLine>()
            : new ObservableCollection<DocumentLine>(_lineStore.Load("sales-lines.json", invoiceNo));
        RefreshInvoiceItemsGrid();
    }

    private void RefreshInvoiceItemsGrid() =>
        DataGridRefreshHelper.BindAndRefresh(InvoiceItemsGrid, _lines);

    private void ScheduleInvoiceItemsGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(InvoiceItemsGrid, _lines, Dispatcher);

    private void InvoiceItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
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
            UpdateLineSummary();
            RecalculateTotals();
            ScheduleInvoiceItemsGridRefresh();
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
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        NormalizeLineNumbers();
        UpdateLineSummary();
        RecalculateTotals();
        ScheduleInvoiceItemsGridRefresh();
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

        if (line.UnitPrice <= 0)
        {
            line.UnitPrice = product.SalePrice > 0 ? product.SalePrice : product.CostPrice;
        }

        if (line.UnitCost <= 0 && product.CostPrice > 0)
        {
            line.UnitCost = product.CostPrice;
        }
    }

    private void RemoveInvoiceItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not DocumentLine line)
        {
            return;
        }

        _lines.Remove(line);
        NormalizeLineNumbers();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void NormalizeLineNumbers()
    {
        var invoiceNo = InvoiceNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(invoiceNo))
            {
                _lines[index].DocumentNo = invoiceNo;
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
        var tax = _lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax - discount + shipping;
        if (total < 0)
        {
            total = 0;
        }

        if (AddPaymentCheckBox.IsChecked == true &&
            (!_isPaymentAmountManuallyEdited || ParseDecimal(PaymentAmountTextBox.Text) <= 0m))
        {
            SetPaymentAmount(total, false);
        }

        SubtotalAmountText.Text = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        TaxAmountText.Text = tax.ToString("0.00", CultureInfo.InvariantCulture);
        TotalAmountText.Text = $"Total Amount: {total:0.00}";
    }

    private void SummaryInput_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        RecalculateTotals();
    }

    private static decimal ParseDecimal(string? text)
    {
        return decimal.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value
            : 0m;
    }

    private void SyncPaymentAmountToCurrentTotal()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = _lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax - discount + shipping;
        if (total < 0)
        {
            total = 0;
        }

        SetPaymentAmount(total, false);
    }

    private static DocumentLine CloneLine(DocumentLine source, string invoiceNo, int lineNo)
    {
        return new DocumentLine
        {
            DocumentNo = invoiceNo,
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

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var invoiceNo = InvoiceNoTextBox.Text.Trim();
        var customer = CustomerComboBox.Text.Trim();
        var location = LocationComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(invoiceNo))
        {
            MessageBox.Show(this, "Invoice No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(customer))
        {
            MessageBox.Show(this, "Customer is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(location))
        {
            MessageBox.Show(this, "Location is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_lines.Count == 0)
        {
            if (_isEditMode)
            {
                _lines = new ObservableCollection<DocumentLine>(_lineStore.Load("sales-lines.json", invoiceNo));
                RefreshInvoiceItemsGrid();
            }

            if (_lines.Count == 0)
            {
                MessageBox.Show(this, "Add at least one line item before saving the invoice.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        var previousLines = _isEditMode && IsPostedInvoice()
            ? _lineStore.Load("sales-lines.json", invoiceNo)
            : null;
        var stockError = _stockAvailability.ValidateSaleLines(_lines, location, previousLines);
        if (!string.IsNullOrWhiteSpace(stockError))
        {
            MessageBox.Show(this, stockError, "Insufficient Stock", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        NormalizeLineNumbers();
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = _lines.Sum(line => (line.Quantity * line.UnitPrice) * (line.GstRate / 100m));
        var effectiveTaxPercent = subtotal > 0 ? (tax / subtotal) * 100m : 0m;
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax - discount + shipping;
        if (total < 0)
        {
            total = 0;
        }

        var qty = _lines.Sum(line => line.Quantity);
        var costTotal = _lines.Sum(line => line.Quantity * line.UnitCost);
        var first = _lines.FirstOrDefault();

        Values["invoiceNo"] = invoiceNo;
        Values["customer"] = customer;
        Values["socPoNo"] = CustomerPoTextBox.Text.Trim();
        Values["invoiceDate"] = TransactionDateTimeHelper.ToStorageFromDatePicker(
            InvoiceDatePicker.SelectedDate,
            TransactionDateTimeHelper.TryParseNullable(GetValue(Values, "invoiceDate")));
        Values["termDays"] = TermDaysTextBox.Text.Trim();
        Values["warehouse"] = location;
        Values["status"] = string.IsNullOrWhiteSpace(_savedStatus) ? "Draft" : _savedStatus;

        Values["shippingCharges"] = shipping.ToString("0.00", CultureInfo.InvariantCulture);
        Values["discount"] = discount.ToString("0.00", CultureInfo.InvariantCulture);
        var addPayment = AddPaymentCheckBox.IsChecked == true;
        var paymentAmount = addPayment ? ParseDecimal(PaymentAmountTextBox.Text) : 0m;
        if (addPayment && paymentAmount <= 0m && total > 0m)
        {
            paymentAmount = total;
            SetPaymentAmount(paymentAmount, false);
        }

        if (total > 0m && paymentAmount > total)
        {
            paymentAmount = total;
            SetPaymentAmount(paymentAmount, true);
        }

        var paymentMethod = addPayment
            ? string.IsNullOrWhiteSpace(PaymentMethodComboBox.Text) ? "Cash" : PaymentMethodComboBox.Text.Trim()
            : string.Empty;
        var paymentAccount = addPayment
            ? PaymentAccountComboBox.SelectedItem?.ToString()?.Trim() ?? string.Empty
            : string.Empty;
        if (addPayment && PaymentAccountLookupService.IsPlaceholderAccount(paymentAccount))
        {
            paymentAccount = string.Empty;
        }
        var paymentReferenceNo = addPayment
            ? string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text) ? invoiceNo : PaymentReferenceNoTextBox.Text.Trim()
            : string.Empty;
        var paymentDate = addPayment
            ? TransactionDateTimeHelper.ToStorageFromDatePicker(
                PaymentDatePicker.SelectedDate ?? InvoiceDatePicker.SelectedDate,
                TransactionDateTimeHelper.TryParseNullable(GetValue(Values, "paymentDate")))
            : string.Empty;

        Values["addPayment"] = addPayment ? "true" : "false";
        Values["paymentAmount"] = paymentAmount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["paymentMethod"] = paymentMethod;
        Values["paymentAccount"] = addPayment
            ? PaymentAccountLookupService.ExtractAccountName(
                PaymentAccountComboBox.SelectedItem?.ToString() ?? PaymentAccountComboBox.Text.Trim())
            : string.Empty;
        Values["paymentReferenceNo"] = paymentReferenceNo;
        Values["paymentDate"] = paymentDate;
        Values["advancePaymentId"] = string.Empty;
        Values["notes"] = NotesTextBox.Text.Trim();

        Values["subtotal"] = subtotal.ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxAmount"] = tax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxPercent"] = effectiveTaxPercent.ToString("0.##", CultureInfo.InvariantCulture);
        Values["invoiceTotal"] = total.ToString("0.00", CultureInfo.InvariantCulture);
        Values["costAmount"] = costTotal.ToString("0.00", CultureInfo.InvariantCulture);
        Values["quantity"] = qty.ToString("0.##", CultureInfo.InvariantCulture);
        Values["lineItemsCount"] = _lines.Count.ToString(CultureInfo.InvariantCulture);
        Values["paymentStatus"] = paymentAmount >= total && total > 0
            ? "Paid"
            : paymentAmount > 0
                ? "Partial"
                : "Unpaid";
        Values["postingStatus"] = "Draft";

        if (first is not null)
        {
            Values["sku"] = first.Sku;
            Values["productName"] = first.ProductName;
            Values["unitPrice"] = first.UnitPrice.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (_isEditMode)
        {
            Values["updatedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        _lineStore.Save("sales-lines.json", invoiceNo, _lines.ToList());

        var successMessage = _isEditMode
            ? $"Invoice {invoiceNo} updated successfully. It is available in All Invoices list."
            : $"Invoice {invoiceNo} created successfully. It is now available in All Invoices list.";
        MessageBox.Show(
            this,
            successMessage,
            "Invoice Created",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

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
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private bool IsPostedInvoice()
    {
        var status = GetValue(Values, "postingStatus");
        return status.Equals("Posted", StringComparison.OrdinalIgnoreCase);
    }
}
