using System.Collections.ObjectModel;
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

public partial class SalesWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly SalesPersonLookupService _salesPersonLookup;
    private readonly DeliveryStatusLookupService _deliveryStatusLookup;
    private readonly bool _loadFormFeatureEnabled;
    private readonly SalesStockAvailabilityService _stockAvailability;
    private readonly SalesOrderFulfillmentService _salesOrderFulfillment;
    private readonly ProductUnitConversionService _unitConversion;
    private readonly ModuleSchemaCatalog _schemaCatalog;
    private readonly TaxScheduleService _taxScheduleService;
    private readonly DocumentPaymentStore _paymentStore;
    private readonly BatchExpiryLookupService _batchExpiryLookup;
    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DataRow> _productRowsByName = new(StringComparer.OrdinalIgnoreCase);

    private ObservableCollection<DocumentLine> _lines = new();
    private List<string> _productOptions = [];
    private string _savedStatus = "Draft";
    private bool _isPaymentInitializing;
    private bool _isPaymentAmountManuallyEdited;
    private bool _suppressPaymentAmountTracking;
    private string _linkedSalesOrderNo = string.Empty;
    private string _linkedCustomerPo = string.Empty;
    private bool _linesLoadedFromOrder;
    private bool _suppressSalesOrderSelection;
    private List<PendingSalesOrderOption> _pendingSalesOrders = [];

    public IReadOnlyList<string> UnitOptions { get; private set; } = [];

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
        _schemaCatalog = new ConfigurationService(AppContext.BaseDirectory).LoadSchemaCatalog();
        _locationLookup = new LocationLookupService(_recordStore);
        _salesPersonLookup = new SalesPersonLookupService(_recordStore);
        _deliveryStatusLookup = new DeliveryStatusLookupService(_recordStore, _schemaCatalog);
        // Resolve live from the user's role so Settings → Roles changes apply without re-login.
        _loadFormFeatureEnabled = new RoleLookupService(_recordStore, _schemaCatalog)
            .IsLoadFormEnabledForRole(AppSession.CurrentUser?.Role ?? string.Empty);
        _paymentAccountLookup = new PaymentAccountLookupService(_recordStore, _schemaCatalog);
        _stockAvailability = new SalesStockAvailabilityService(_recordStore, _schemaCatalog);
        _salesOrderFulfillment = new SalesOrderFulfillmentService(_recordStore, _lineStore, _schemaCatalog);
        _unitConversion = new ProductUnitConversionService(_recordStore, _schemaCatalog);
        _taxScheduleService = new TaxScheduleService(_recordStore, _schemaCatalog);
        _paymentStore = new DocumentPaymentStore("AsapErpClone");
        _batchExpiryLookup = new BatchExpiryLookupService(_recordStore, _lineStore, _schemaCatalog);
        UnitOptions = _unitConversion.GetSelectableUnitNames();

        HeaderTitleText.Text = isViewOnly
            ? "View Invoice"
            : isEditMode
                ? "Sales Edit"
                : "Sales Create";
        LoadCustomerOptions();
        LoadProductOptions();
        LoadLocationOptions();
        LoadSalesPersonOptions();
        ConfigureDeliveryStatusVisibility();
        if (_loadFormFeatureEnabled)
        {
            LoadDeliveryStatusOptions();
        }
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountComboBox);
        if (_isEditMode)
        {
            ApplyDefaults();
            if (initialValues is not null)
            {
                LoadValues(initialValues);
            }

            LoadLinesForCurrentDocument();
            ConfigureSalesOrderComboForCurrentMode();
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
            var location = LocationComboBox.Text.Trim();
            foreach (var line in initialLines.Select((item, index) =>
                CloneLineForInvoice(item, invoiceNo, index + 1, location)))
            {
                _lines.Add(line);
            }

            NormalizeLoadedLineUnits();
            _linesLoadedFromOrder = !string.IsNullOrWhiteSpace(_linkedSalesOrderNo);
            RefreshInvoiceItemsGrid();
            ConfigureSalesOrderComboForCurrentMode();
        }
        else
        {
            ResetCreateForm(initialValues);
        }

        UpdateLineSummary();
        RefreshLineTaxRates();
        UpdateAvailableQuantities();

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
            this.CloseWithResult(false);
        };

        foreach (var child in EnumerateInputControls(this))
        {
            if (ReferenceEquals(child, SaveButton) ||
                ReferenceEquals(child, CancelButton) ||
                ReferenceEquals(child, PrintDocumentButton) ||
                ReferenceEquals(child, SavePdfButton))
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
        _linkedSalesOrderNo = string.Empty;
        _linkedCustomerPo = string.Empty;
        _linesLoadedFromOrder = false;
        NotesTextBox.Text = string.Empty;
        _savedStatus = "Draft";
        _lines = new ObservableCollection<DocumentLine>();

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }

        RefreshInvoiceItemsGrid();
        ConfigureSalesOrderComboForCurrentMode();
    }

    private void ApplyDefaults()
    {
        if (string.IsNullOrWhiteSpace(InvoiceNoTextBox.Text))
        {
            InvoiceNoTextBox.Text = $"INV-{DateTime.Today:yyyy}-{DateTime.Now:HHmmss}";
        }

        InvoiceDatePicker.SelectedDate = DateTime.Today;
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation();
        _salesPersonLookup.BindSalesPersonComboBox(SalesPersonComboBox);
        if (_loadFormFeatureEnabled)
        {
            _deliveryStatusLookup.BindDeliveryStatusComboBox(DeliveryStatusComboBox);
        }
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
        _linkedSalesOrderNo = GetValue(values, "salesOrderNo");
        _linkedCustomerPo = GetValue(values, "socPoNo");
        InvoiceDatePicker.SelectedDate = ParseDate(GetValue(values, "invoiceDate")) ?? DateTime.Today;
        TermDaysTextBox.Text = GetValue(values, "termDays", "0");
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation(GetValue(values, "warehouse"));
        var salesRep = GetValue(values, "salesRep");
        if (string.IsNullOrWhiteSpace(salesRep))
        {
            salesRep = GetValue(values, "salesPerson");
        }

        _salesPersonLookup.BindSalesPersonComboBox(SalesPersonComboBox, salesRep);
        if (_loadFormFeatureEnabled)
        {
            _deliveryStatusLookup.BindDeliveryStatusComboBox(
                DeliveryStatusComboBox,
                GetValue(values, "deliveryStatus", _deliveryStatusLookup.ResolveDefaultStatusName()));
        }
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
        UpdatePaymentSectionVisibility(values);
    }

    private void UpdatePaymentSectionVisibility(IDictionary<string, string> values)
    {
        var paymentStatus = GetValue(values, "paymentStatus");
        if (paymentStatus.Equals("Returned", StringComparison.OrdinalIgnoreCase))
        {
            PaymentInformationBorder.Visibility = Visibility.Collapsed;
            return;
        }

        var invoiceTotal = ParseDecimal(GetValue(values, "invoiceTotal", "0"));
        var paidAmount = ParseDecimal(GetValue(values, "paymentAmount", "0"));
        var returnedAmount = ParseDecimal(GetValue(values, "returnedAmount", "0"));
        if (invoiceTotal > 0 &&
            InvoiceReturnBalanceService.ResolveOutstanding(invoiceTotal, paidAmount, returnedAmount) <= 0.01m)
        {
            PaymentInformationBorder.Visibility = Visibility.Collapsed;
            return;
        }

        PaymentInformationBorder.Visibility = Visibility.Visible;
    }

    private void LoadLocationOptions() =>
        _locationLookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);

    private void LoadSalesPersonOptions() =>
        _salesPersonLookup.BindSalesPersonComboBox(SalesPersonComboBox);

    private void ConfigureDeliveryStatusVisibility() =>
        DeliveryStatusPanel.Visibility = _loadFormFeatureEnabled ? Visibility.Visible : Visibility.Collapsed;

    private void LoadDeliveryStatusOptions() =>
        _deliveryStatusLookup.BindDeliveryStatusComboBox(DeliveryStatusComboBox);

    private static string GetSalesPersonValue(ComboBox combo) =>
        combo.SelectedItem?.ToString()?.Trim() ?? combo.Text.Trim();

    private static string GetDeliveryStatusValue(ComboBox combo) =>
        combo.SelectedItem?.ToString()?.Trim() ?? combo.Text.Trim();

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
                    new FieldSchema { Key = "businessName", Label = "Business Name" },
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
            var catalogResolver = new ProductCatalogResolver(_recordStore, _schemaCatalog);
            _productLookup.Clear();
            _productRowsByName.Clear();
            _productOptions = catalogResolver.LoadActiveSellableProducts()
                .Select(item =>
                {
                    var catalogItem = new ProductCatalogItem
                    {
                        Name = item.DisplayName,
                        Sku = item.Sku,
                        HsCode = item.HsCode,
                        Unit = item.Unit,
                        PiecesPerBox = item.PiecesPerBox,
                        BoxesPerCarton = item.BoxesPerCarton,
                        CostPrice = item.CostPrice,
                        SalePrice = item.SalePrice,
                        TaxSchedule = item.TaxSchedule
                    };
                    _productLookup[item.DisplayName] = catalogItem;
                    _productRowsByName[item.DisplayName] = item.ParentRow;
                    return item.DisplayName;
                })
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            _productLookup.Clear();
            _productRowsByName.Clear();
            _productOptions = [];
        }
    }

    private void CustomerComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        RefreshPendingSalesOrders();
        RefreshLineTaxRates();
    }

    private void CustomerComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (_isViewOnly)
        {
            return;
        }

        RefreshPendingSalesOrders();
        RefreshLineTaxRates();
    }

    private void RefreshPendingSalesOrders()
    {
        if (_isEditMode || _isViewOnly)
        {
            ConfigureSalesOrderComboForCurrentMode();
            return;
        }

        var customer = CustomerComboBox.Text.Trim();
        var options = new List<PendingSalesOrderOption> { PendingSalesOrderOption.DirectInvoice };

        if (!string.IsNullOrWhiteSpace(customer))
        {
            var pendingOrders = _salesOrderFulfillment.LoadPendingOrdersForCustomer(customer);
            options.AddRange(pendingOrders.Select(PendingSalesOrderOption.FromOrder));
        }

        _pendingSalesOrders = options;
        _suppressSalesOrderSelection = true;
        SalesOrderComboBox.ItemsSource = _pendingSalesOrders;

        if (!string.IsNullOrWhiteSpace(_linkedSalesOrderNo))
        {
            var match = _pendingSalesOrders.FirstOrDefault(option =>
                option.OrderNo.Equals(_linkedSalesOrderNo, StringComparison.OrdinalIgnoreCase));
            SalesOrderComboBox.SelectedItem = match ?? PendingSalesOrderOption.DirectInvoice;
        }
        else
        {
            SalesOrderComboBox.SelectedItem = PendingSalesOrderOption.DirectInvoice;
        }

        _suppressSalesOrderSelection = false;
    }

    private void ConfigureSalesOrderComboForCurrentMode()
    {
        if (_isEditMode || _isViewOnly)
        {
            SalesOrderComboBox.IsEnabled = false;
            if (string.IsNullOrWhiteSpace(_linkedSalesOrderNo))
            {
                SalesOrderComboBox.ItemsSource = new[] { PendingSalesOrderOption.DirectInvoice };
                SalesOrderComboBox.SelectedItem = PendingSalesOrderOption.DirectInvoice;
                return;
            }

            var display = string.IsNullOrWhiteSpace(_linkedCustomerPo)
                ? _linkedSalesOrderNo
                : $"{_linkedSalesOrderNo} · PO: {_linkedCustomerPo}";
            SalesOrderComboBox.ItemsSource = new[]
            {
                new PendingSalesOrderOption
                {
                    OrderNo = _linkedSalesOrderNo,
                    DisplayText = display
                }
            };
            SalesOrderComboBox.SelectedIndex = 0;
            return;
        }

        SalesOrderComboBox.IsEnabled = true;
        RefreshPendingSalesOrders();
    }

    private void SalesOrderComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSalesOrderSelection || _isViewOnly || _isEditMode)
        {
            return;
        }

        if (SalesOrderComboBox.SelectedItem is not PendingSalesOrderOption selected)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(selected.OrderNo))
        {
            if (_linesLoadedFromOrder)
            {
                _lines.Clear();
                RefreshInvoiceItemsGrid();
                UpdateLineSummary();
            }

            _linkedSalesOrderNo = string.Empty;
            _linkedCustomerPo = string.Empty;
            _linesLoadedFromOrder = false;
            return;
        }

        if (selected.Details is null)
        {
            return;
        }

        ApplySalesOrderSelection(selected.Details);
    }

    private void ApplySalesOrderSelection(PendingSalesOrderItem order)
    {
        var invoiceNo = InvoiceNoTextBox.Text.Trim();
        var orderLines = _lineStore.Load("sales-orders-lines.json", order.OrderNo);
        if (orderLines.Count == 0)
        {
            MessageBox.Show(
                this,
                $"Sales Order {order.OrderNo} has no item lines to convert.",
                "Sales Order",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            _suppressSalesOrderSelection = true;
            SalesOrderComboBox.SelectedItem = PendingSalesOrderOption.DirectInvoice;
            _suppressSalesOrderSelection = false;
            return;
        }

        var location = _locationLookup.ResolveDefaultLocation(
            string.IsNullOrWhiteSpace(order.Location) ? null : order.Location);
        LocationComboBox.Text = location;
        NotesTextBox.Text = order.Notes;
        ShippingChargesTextBox.Text = order.Shipping.ToString("0.00", CultureInfo.InvariantCulture);
        DiscountTextBox.Text = order.Discount.ToString("0.00", CultureInfo.InvariantCulture);
        _linkedSalesOrderNo = order.OrderNo;
        _linkedCustomerPo = order.CustomerPo;
        _salesPersonLookup.BindSalesPersonComboBox(SalesPersonComboBox, order.SalesPerson);

        _lines = new ObservableCollection<DocumentLine>(
            orderLines.Select((line, index) => CloneLineForInvoice(line, invoiceNo, index + 1, location)));
        NormalizeLoadedLineUnits();
        _linesLoadedFromOrder = true;
        RefreshInvoiceItemsGrid();
        RefreshLineTaxRates();
        UpdateAvailableQuantities();
        UpdateLineSummary();
    }

    private static DocumentLine CloneLineForInvoice(
        DocumentLine source,
        string invoiceNo,
        int lineNo,
        string warehouse)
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
            Warehouse = string.IsNullOrWhiteSpace(source.Warehouse) ? warehouse : source.Warehouse
        };
    }

    private void RefreshLineTaxRates()
    {
        foreach (var line in _lines)
        {
            ApplyLineTaxRates(line);
        }

        RecalculateTotals();
        ScheduleInvoiceItemsGridRefresh();
    }

    private void ApplyLineTaxRates(DocumentLine line)
    {
        if (string.IsNullOrWhiteSpace(line.ProductName) ||
            !_productRowsByName.TryGetValue(line.ProductName, out var productRow))
        {
            return;
        }

        var rates = _taxScheduleService.ResolveProductLineRates(productRow, ResolveCustomerIsFiler());
        line.GstRate = rates.GstRate;
        line.AdtRate = rates.AdtRate;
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
            var contactsSchema = new ModuleSchema
            {
                Id = "contacts",
                Title = "Contacts",
                StorageFile = "contacts.json",
                Fields = [new FieldSchema { Key = "contactName", Label = "Name" }, new FieldSchema { Key = "filer", Label = "Filer" }]
            };
            var contacts = _recordStore.Load(contactsSchema);
            var row = contacts.Rows.Cast<DataRow>().FirstOrDefault(contact =>
            {
                var name = contact.Table.Columns.Contains("contactName")
                    ? contact["contactName"]?.ToString()?.Trim() ?? string.Empty
                    : string.Empty;
                return name.Equals(customerName, StringComparison.OrdinalIgnoreCase);
            });

            if (row is null)
            {
                return true;
            }

            var filer = row.Table.Columns.Contains("filer") ? row["filer"]?.ToString() : "Filer";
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

    private static string ResolveContactName(DataRow row) => ContactPartyMatcher.ResolveBusinessDisplayName(row);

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
            UnitName = _unitConversion.ResolveDefaultUnitName(),
            ConversionFactor = _unitConversion.ResolveConversionFactor(_unitConversion.ResolveDefaultUnitName()),
            Warehouse = LocationComboBox.Text.Trim()
        });
        _linesLoadedFromOrder = false;

        UpdateAvailableQuantities();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void LocationComboBox_OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        UpdateAvailableQuantities();

    private void LocationComboBox_OnLostFocus(object sender, RoutedEventArgs e) =>
        UpdateAvailableQuantities();

    private void UpdateAvailableQuantities(bool refreshGrid = true)
    {
        var location = LocationComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            location = _locationLookup.ResolveDefaultLocation();
        }

        foreach (var line in _lines)
        {
            line.Warehouse = location;
            line.AvailableQuantity = string.IsNullOrWhiteSpace(line.Sku) && string.IsNullOrWhiteSpace(line.ProductName)
                ? 0
                : _stockAvailability.GetNetAvailableQuantity(
                    line.Sku,
                    location,
                    line.ProductName,
                    _lines,
                    line);
        }

        if (!refreshGrid || IsInvoiceItemCellEditing())
        {
            return;
        }

        DataGridRefreshHelper.CommitEditAndRefresh(InvoiceItemsGrid, _lines);
    }

    private void LoadLinesForCurrentDocument()
    {
        var invoiceNo = InvoiceNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(invoiceNo)
            ? new ObservableCollection<DocumentLine>()
            : new ObservableCollection<DocumentLine>(_lineStore.Load("sales-lines.json", invoiceNo));
        NormalizeLoadedLineUnits();
        UpdateAvailableQuantities();
        RefreshInvoiceItemsGrid();
    }

    private void NormalizeLoadedLineUnits()
    {
        foreach (var line in _lines)
        {
            if (string.IsNullOrWhiteSpace(line.UnitName))
            {
                line.UnitName = _unitConversion.ResolveDefaultUnitName();
            }

            var pack = ResolveLinePackProfile(line);
            line.ConversionFactor = _unitConversion.ResolveConversionFactor(
                line.UnitName,
                pack,
                ResolveProductBaseUnit(line));
        }
    }

    private ProductPackProfile ResolveLinePackProfile(DocumentLine line)
    {
        if (_productRowsByName.TryGetValue(line.ProductName, out var productRow))
        {
            return _unitConversion.ResolvePackProfile(productRow);
        }

        if (_productLookup.TryGetValue(line.ProductName, out var product))
        {
            return _unitConversion.ResolvePackProfile(product.PiecesPerBox, product.BoxesPerCarton);
        }

        return ProductPackProfile.Empty;
    }

    private static bool IsPackSaleUnit(string? unitName) =>
        !string.IsNullOrWhiteSpace(unitName) &&
        (unitName.Contains("box", StringComparison.OrdinalIgnoreCase) ||
         unitName.Contains("carton", StringComparison.OrdinalIgnoreCase) ||
         unitName.Contains("ctn", StringComparison.OrdinalIgnoreCase));

    private string? ResolveProductBaseUnit(DocumentLine line)
    {
        if (_productLookup.TryGetValue(line.ProductName, out var product) &&
            !string.IsNullOrWhiteSpace(product.Unit))
        {
            return product.Unit;
        }

        return null;
    }

    private void RefreshInvoiceItemsGrid() =>
        DataGridRefreshHelper.BindAndRefresh(InvoiceItemsGrid, _lines);

    private void ScheduleInvoiceItemsGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(InvoiceItemsGrid, _lines, Dispatcher);

    private void InvoiceItemsGrid_OnGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (e.NewFocus is DataGridCell cell && !cell.IsEditing && !cell.IsReadOnly)
        {
            InvoiceItemsGrid.BeginEdit(e);
        }
    }

    private void InvoiceItemsGrid_OnPreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Header clicks often target a Run (not a Visual). Ignore non-cell clicks so
        // sorting/resizing headers cannot crash while walking the visual tree.
        if (VisualTreeUtilities.FindAncestor<DataGridColumnHeader>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        if (VisualTreeUtilities.FindAncestor<System.Windows.Controls.ComboBox>(e.OriginalSource as DependencyObject) is not null)
        {
            return;
        }

        var cell = VisualTreeUtilities.FindAncestor<DataGridCell>(e.OriginalSource as DependencyObject);
        if (cell != null && !cell.IsEditing && !cell.IsReadOnly)
        {
            InvoiceItemsGrid.CurrentCell = new DataGridCellInfo(cell.DataContext, cell.Column);
            InvoiceItemsGrid.BeginEdit(e);
            e.Handled = true;
        }
    }

    private void InvoiceItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
    {
        if (e.EditAction == DataGridEditAction.Cancel)
        {
            return;
        }

        if (e.EditingElement is System.Windows.Controls.ComboBox combo && e.Row.Item is DocumentLine line)
        {
            var header = e.Column.Header?.ToString();
            if (string.Equals(header, "Product", StringComparison.OrdinalIgnoreCase))
            {
                combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
                ApplyProductText(line, combo.Text);
            }
            else if (string.Equals(header, "Batch", StringComparison.OrdinalIgnoreCase))
            {
                combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
                line.BatchNumber = combo.Text?.Trim();
                _batchExpiryLookup.TryApplyExpiryFromBatch(line);
            }
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            NormalizeLineNumbers();
            UpdateAvailableQuantities();
            UpdateLineSummary();
            RecalculateTotals();
            ScheduleInvoiceItemsGridRefresh();
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private void BatchComboBox_OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        PopulateBatchCombo(combo, line);
    }

    private void BatchComboBox_OnDropDownOpened(object sender, EventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        PopulateBatchCombo(combo, line);
    }

    private void BatchComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        line.BatchNumber = combo.Text?.Trim();
        if (_batchExpiryLookup.TryApplyExpiryFromBatch(line))
        {
            ScheduleInvoiceItemsGridRefresh();
        }
    }

    private void BatchComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo ||
            !combo.IsDropDownOpen ||
            combo.DataContext is not DocumentLine line)
        {
            return;
        }

        line.BatchNumber = combo.SelectedItem?.ToString()?.Trim() ?? combo.Text?.Trim();
        if (_batchExpiryLookup.TryApplyExpiryFromBatch(line))
        {
            ScheduleInvoiceItemsGridRefresh();
        }
    }

    private void PopulateBatchCombo(System.Windows.Controls.ComboBox combo, DocumentLine line)
    {
        var batches = _batchExpiryLookup.GetBatchNumbers(line.Sku, line.ProductName);
        var previous = combo.Text;
        combo.ItemsSource = batches;
        if (!string.IsNullOrWhiteSpace(previous))
        {
            combo.Text = previous;
        }
        else if (!string.IsNullOrWhiteSpace(line.BatchNumber))
        {
            combo.Text = line.BatchNumber;
        }
    }

    private void ProductComboBox_OnDropDownClosed(object sender, EventArgs e)
    {
        ApplySelectedProduct(sender, endEdit: true);
    }

    private void ProductComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || !combo.IsDropDownOpen)
        {
            return;
        }

        // Populate line data while dropdown is open; commit/refresh after it closes.
        ApplySelectedProduct(combo, endEdit: false);
    }

    private void ProductComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo)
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
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        if (combo.SelectedItem is null && string.IsNullOrWhiteSpace(combo.Text))
        {
            return;
        }

        combo.GetBindingExpression(System.Windows.Controls.ComboBox.TextProperty)?.UpdateSource();
        ApplyProductText(line, combo.Text);
        NormalizeLineNumbers();
        UpdateAvailableQuantities(refreshGrid: false);
        UpdateLineSummary();
        RecalculateTotals();

        if (!endEdit)
        {
            return;
        }

        // Exit product cell edit and refresh so Rate / GST / Amount Inc. GST show immediately.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            DataGridRefreshHelper.CommitEditAndRefresh(InvoiceItemsGrid, _lines);
        }), System.Windows.Threading.DispatcherPriority.Background);
    }

    private bool IsInvoiceItemCellEditing()
    {
        return VisualTreeUtilities.FindAncestor<DataGridCell>(Keyboard.FocusedElement as DependencyObject)?.IsEditing == true;
    }

    private void UnitComboBox_OnDropDownOpened(object sender, EventArgs e)
    {
        if (sender is System.Windows.Controls.ComboBox combo && combo.DataContext is DocumentLine line)
        {
            combo.Tag = line.UnitName;
        }
    }

    private void UnitComboBox_OnDropDownClosed(object sender, EventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        var selected = combo.SelectedItem?.ToString();
        if (string.IsNullOrWhiteSpace(selected))
        {
            return;
        }

        var previousUnit = combo.Tag?.ToString();
        combo.Tag = null;
        ApplyUnitToLine(line, selected, previousUnit);
    }

    private void UnitComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.ComboBox combo || combo.DataContext is not DocumentLine line)
        {
            return;
        }

        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (combo.IsDropDownOpen || combo.IsKeyboardFocusWithin)
            {
                return;
            }

            ApplyUnitToLine(line, combo.SelectedItem?.ToString(), combo.Tag?.ToString());
            combo.Tag = null;
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void ApplyUnitToLine(DocumentLine line, string? selectedUnit, string? previousUnit = null)
    {
        if (string.IsNullOrWhiteSpace(selectedUnit))
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(previousUnit))
        {
            line.UnitName = previousUnit.Trim();
        }

        _productLookup.TryGetValue(line.ProductName, out var product);
        var pack = ResolveLinePackProfile(line);
        var productSalePrice = product?.SalePrice > 0 ? product.SalePrice : (decimal?)null;

        // Recompute unit price from the product's base sale unit whenever available.
        // This avoids stale rates caused by DataGrid/ComboBox event ordering.
        if (productSalePrice is > 0)
        {
            line.UnitPrice = 0;
        }

        _unitConversion.ApplyUnitToLine(
            line,
            selectedUnit,
            productSalePrice,
            product?.Unit,
            pack);

        UpdateLineSummary();
        RecalculateTotals();
        if (!IsInvoiceItemCellEditing())
        {
            ScheduleInvoiceItemsGridRefresh();
        }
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
            line.Sku = _stockAvailability.ResolveStockSku(line.Sku, selectedName);
            return;
        }

        line.ProductName = product.Name;
        line.Sku = product.Sku;
        line.HsCode = product.HsCode;
        var pack = _unitConversion.ResolvePackProfile(product.PiecesPerBox, product.BoxesPerCarton);
        var unitToApply = IsPackSaleUnit(line.UnitName)
            ? line.UnitName!
            : _unitConversion.ResolveDefaultUnitName(product.Unit);
        var salePrice = product.SalePrice > 0 ? product.SalePrice : product.CostPrice;
        line.UnitPrice = 0;
        _unitConversion.ApplyUnitToLine(line, unitToApply, salePrice, product.Unit, pack);

        if (line.UnitCost <= 0 && product.CostPrice > 0)
        {
            line.UnitCost = product.CostPrice;
        }

        var location = LocationComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(location))
        {
            location = _locationLookup.ResolveDefaultLocation();
        }

        line.Warehouse = location;
        line.AvailableQuantity = string.IsNullOrWhiteSpace(line.Sku) && string.IsNullOrWhiteSpace(line.ProductName)
            ? 0
            : _stockAvailability.GetNetAvailableQuantity(
                line.Sku,
                location,
                line.ProductName,
                _lines,
                line);

        ApplyLineTaxRates(line);
    }

    private void RemoveInvoiceItemButton_OnClick(object sender, RoutedEventArgs e)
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
        var baseQty = _lines.Sum(DocumentLineQuantityHelper.GetBaseQuantity);
        LineSummaryText.Text = $"{_lines.Count} item(s), Qty {totals.TotalQuantity:0.##}, Base units {baseQty:0.##}, Subtotal {totals.Subtotal:0.00}";
    }

    private void RecalculateTotals()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = CalculateLineTax(_lines);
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
        var tax = CalculateLineTax(_lines);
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
        var tax = CalculateLineTax(_lines);
        var effectiveTaxPercent = subtotal > 0 ? (tax / subtotal) * 100m : 0m;
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax - discount + shipping;
        if (total < 0)
        {
            total = 0;
        }

        var qty = _lines.Sum(DocumentLineQuantityHelper.GetBaseQuantity);
        var costTotal = _lines.Sum(line => DocumentLineQuantityHelper.GetBaseQuantity(line) * line.UnitCost);
        var first = _lines.FirstOrDefault();

        Values["invoiceNo"] = invoiceNo;
        Values["customer"] = customer;
        Values["socPoNo"] = _linkedCustomerPo.Trim();
        Values["salesOrderNo"] = _linkedSalesOrderNo.Trim();
        Values["invoiceDate"] = TransactionDateTimeHelper.ToStorageFromDatePicker(
            InvoiceDatePicker.SelectedDate,
            TransactionDateTimeHelper.TryParseNullable(GetValue(Values, "invoiceDate")));
        Values["termDays"] = TermDaysTextBox.Text.Trim();
        Values["warehouse"] = location;
        Values["salesRep"] = GetSalesPersonValue(SalesPersonComboBox);
        if (_loadFormFeatureEnabled)
        {
            Values["deliveryStatus"] = GetDeliveryStatusValue(DeliveryStatusComboBox);
            if (string.IsNullOrWhiteSpace(Values["deliveryStatus"]))
            {
                Values["deliveryStatus"] = _deliveryStatusLookup.ResolveDefaultStatusName();
            }

            if (string.IsNullOrWhiteSpace(GetValue(Values, "loadFormNo")))
            {
                Values["loadFormNo"] = string.Empty;
            }
        }
        else
        {
            Values["deliveryStatus"] = string.Empty;
            Values["loadFormNo"] = string.Empty;
        }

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

        if (addPayment)
        {
            var walkInError = WalkInCustomerPaymentRules.TryValidate(customer, paymentMethod);
            if (!string.IsNullOrWhiteSpace(walkInError))
            {
                MessageBox.Show(this, walkInError, "Walk-in Customer", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
        }

        if (addPayment &&
            (DocumentPaymentStore.IsChequeMethod(paymentMethod) ||
             DocumentPaymentStore.IsBankTransferMethod(paymentMethod)))
        {
            var chequeNumber = DocumentPaymentStore.IsChequeMethod(paymentMethod) ? paymentReferenceNo : null;
            var duplicateError = PaymentInstrumentUniqueness.TryValidate(
                _paymentStore,
                _recordStore,
                _schemaCatalog,
                paymentMethod,
                chequeNumber,
                paymentReferenceNo,
                excludeInvoiceNo: invoiceNo);
            if (!string.IsNullOrWhiteSpace(duplicateError))
            {
                MessageBox.Show(this, duplicateError, "Duplicate Payment Reference", MessageBoxButton.OK, MessageBoxImage.Warning);
                PaymentReferenceNoTextBox.Focus();
                return;
            }
        }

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
        if (!string.IsNullOrWhiteSpace(_linkedSalesOrderNo))
        {
            _salesOrderFulfillment.SyncSalesOrderStatus(_linkedSalesOrderNo, invoiceNo);
        }

        var successMessage = _isEditMode
            ? $"Invoice {invoiceNo} updated successfully. It is available in All Invoices list."
            : string.IsNullOrWhiteSpace(_linkedSalesOrderNo)
                ? $"Invoice {invoiceNo} created successfully. It is now available in All Invoices list."
                : $"Invoice {invoiceNo} created successfully from Sales Order {_linkedSalesOrderNo}. It is now available in All Invoices list.";
        WizardUiTestContext.ShowInformationIfAllowed(this, successMessage, "Invoice Created");

        this.CloseWithResult(true);
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;

        public string Sku { get; init; } = string.Empty;

        public string HsCode { get; init; } = string.Empty;

        public string Unit { get; init; } = string.Empty;

        public decimal PiecesPerBox { get; init; }

        public decimal BoxesPerCarton { get; init; }

        public decimal CostPrice { get; init; }

        public decimal SalePrice { get; init; }

        public string TaxSchedule { get; init; } = string.Empty;
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        this.CloseWithResult(false);
    }

    private bool IsPostedInvoice()
    {
        var status = GetValue(Values, "postingStatus");
        return status.Equals("Posted", StringComparison.OrdinalIgnoreCase);
    }

    private void PrintDocumentButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.Print(this, BuildPrintModel());

    private void SavePdfButton_OnClick(object sender, RoutedEventArgs e) =>
        ErpDocumentPrintService.ExportPdf(this, BuildPrintModel());

    private ErpDocumentPrintModel BuildPrintModel()
    {
        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var tax = CalculateLineTax(_lines);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var total = subtotal + tax - discount + shipping;
        if (total < 0)
        {
            total = 0;
        }

        var company = new CompanyProfileService(_recordStore, _schemaCatalog).Load();
        var termDays = ParseDecimal(TermDaysTextBox.Text);
        var invoiceDate = InvoiceDatePicker.SelectedDate ?? DateTime.Today;
        var dueDate = invoiceDate.AddDays((double)termDays);
        var paidAmount = ParseDecimal(PaymentAmountTextBox.Text);
        if (paidAmount > total)
        {
            paidAmount = total;
        }

        var balanceDue = Math.Max(0, total - paidAmount);
        var paymentStatus = paidAmount >= total && total > 0
            ? "Paid"
            : paidAmount > 0
                ? "Partial"
                : "Unpaid";
        var customerName = CustomerComboBox.Text.Trim();
        var currencyCode = string.IsNullOrWhiteSpace(company.CurrencyCode) ? "PKR" : company.CurrencyCode;

        return new ErpDocumentPrintModel
        {
            Layout = ErpDocumentPrintLayouts.SalesInvoice,
            DocumentTitle = "Sales Invoice",
            DocumentNumber = InvoiceNoTextBox.Text.Trim(),
            PartyLabel = "Customer",
            PartyName = customerName,
            PartyAccount = ResolveCustomerAccount(customerName),
            CompanyName = company.CompanyName,
            CompanyAddress = company.Address,
            CurrencyCode = currencyCode,
            InvoiceDateDisplay = FormatInvoicePrintDate(invoiceDate),
            DueDateDisplay = FormatInvoicePrintDate(dueDate),
            PaymentTermsDisplay = $"{termDays:0} Days",
            PaymentStatus = paymentStatus,
            SubtotalAmount = subtotal,
            TaxAmount = tax,
            DiscountAmount = discount,
            ShippingAmount = shipping,
            GrandTotalAmount = total,
            PaidAmount = paidAmount,
            BalanceDueAmount = balanceDue,
            AmountInWords = AmountInWordsFormatter.Format(total, currencyCode),
            Lines = _lines.ToList(),
            Notes = NotesTextBox.Text.Trim()
        };
    }

    private string ResolveCustomerAccount(string customerName)
    {
        if (string.IsNullOrWhiteSpace(customerName))
        {
            return string.Empty;
        }

        try
        {
            var contactsSchema = _schemaCatalog.GetSchemaOrDefault("contacts", "Contacts");
            var contactsTable = _recordStore.Load(contactsSchema);
            var row = contactsTable.Rows.Cast<DataRow>()
                .FirstOrDefault(contact =>
                    string.Equals(ReadRowText(contact, "contactName"), customerName, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ReadRowText(contact, "businessName"), customerName, StringComparison.OrdinalIgnoreCase));
            return row is null ? string.Empty : ReadRowText(row, "contactCode");
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string ReadRowText(DataRow row, string column)
    {
        if (!row.Table.Columns.Contains(column))
        {
            return string.Empty;
        }

        return row[column]?.ToString()?.Trim() ?? string.Empty;
    }

    private static string FormatInvoicePrintDate(DateTime date) =>
        date.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture);

    private static string FormatPrintDate(DateTime? date) =>
        date?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
}
