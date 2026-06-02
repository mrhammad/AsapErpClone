using System.Globalization;
using System.Data;
using System.Windows;
using System.Windows.Controls;
using AsapErpClone.Wpf.Models;
using AsapErpClone.Wpf.Services;

namespace AsapErpClone.Wpf.Views;

public partial class PurchaseWizardWindow : Window
{
    private readonly bool _isEditMode;
    private readonly bool _isViewOnly;
    private readonly DocumentLineStore _lineStore;
    private readonly DocumentCalculationService _calculationService;
    private readonly JsonRecordStore _recordStore;
    private readonly LocationLookupService _locationLookup;
    private readonly PaymentAccountLookupService _paymentAccountLookup;
    private readonly PurchaseOrderFulfillmentService _purchaseOrderFulfillment;
    private readonly PurchaseRecordService _purchaseRecordService;
    private readonly ModuleSchema _purchaseOrdersSchema = BuildPurchaseOrdersSchema();
    private List<DocumentLine> _lines = [];
    private readonly Dictionary<string, ProductCatalogItem> _productLookup = new(StringComparer.OrdinalIgnoreCase);
    private List<string> _productOptions = [];
    private List<PendingPurchaseOrderItem> _pendingPurchaseOrders = [];
    private string? _convertedPoNo;
    private bool _showPendingPurchaseOrders;
    private bool _isPaymentInitializing;
    private bool _isPaymentAmountManuallyEdited;
    private bool _suppressPaymentAmountTracking;

    public PurchaseWizardWindow(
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
        _purchaseOrderFulfillment = new PurchaseOrderFulfillmentService(_recordStore, _lineStore, schemaCatalog);
        _purchaseRecordService = new PurchaseRecordService(_recordStore, schemaCatalog);

        HeaderTitleText.Text = isViewOnly
            ? "View Purchase"
            : isEditMode
                ? "Purchases Edit"
                : "Purchases Create";
        LoadSupplierOptions();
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

            var purchaseNo = PurchaseNoTextBox.Text.Trim();
            _lines = initialLines
                .Select((line, index) => CloneLineForPurchase(line, purchaseNo, index + 1))
                .ToList();
        }
        else
        {
            ResetCreateForm(initialValues);
        }

        RefreshPurchaseItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();
        RefreshPendingPurchaseOrders();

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
        SupplierComboBox.Text = string.Empty;
        ReferenceInvoiceTextBox.Text = string.Empty;
        PurchaseOrderNoTextBox.Text = string.Empty;
        NotesTextBox.Text = string.Empty;
        _convertedPoNo = null;
        _showPendingPurchaseOrders = false;
        _pendingPurchaseOrders = [];
        PendingPurchaseOrdersGrid.ItemsSource = null;
        PendingPurchaseOrdersBorder.Visibility = Visibility.Collapsed;
        _lines = [];

        ApplyDefaults();
        if (initialValues is not null)
        {
            LoadValues(initialValues);
        }
    }

    private void ApplyDefaults()
    {
        PurchaseDatePicker.SelectedDate = DateTime.Today;
        StatusCombo.SelectedIndex = 0;
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation();
        TermDaysTextBox.Text = "0";
        _isPaymentInitializing = true;
        AddPaymentCheckBox.IsChecked = true;
        PaymentMethodComboBox.SelectedIndex = 0;
        _paymentAccountLookup.BindPaymentAccountComboBox(PaymentAccountComboBox);
        PaymentReferenceNoTextBox.Text = string.Empty;
        PaymentDatePicker.SelectedDate = DateTime.Today;
        SetPaymentAmount(0m, false);
        _isPaymentInitializing = false;
        UpdatePaymentInputState();

        DiscountTextBox.Text = "0";
        ShippingChargesTextBox.Text = "0";
        CustomDutyTextBox.Text = "0";
        AdditionalCustomDutyTextBox.Text = "0";
        RegulatoryDutyTextBox.Text = "0";
        SalesTaxTextBox.Text = "0";
        AdditionalSalesTaxTextBox.Text = "0";
        IncomeTaxTextBox.Text = "0";
    }

    private void LoadValues(IDictionary<string, string> values)
    {
        PurchaseNoTextBox.Text = GetValue(values, "purchaseNo");
        SupplierComboBox.Text = GetValue(values, "supplier");
        ReferenceInvoiceTextBox.Text = GetValue(values, "referenceInvoiceNo");
        PurchaseDatePicker.SelectedDate = ParseDate(GetValue(values, "purchaseDate")) ?? DateTime.Today;
        TermDaysTextBox.Text = GetValue(values, "termDays", "0");
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation(GetValue(values, "warehouse"));
        PurchaseOrderNoTextBox.Text = GetValue(values, "purchaseOrderNo");
        SelectComboByText(StatusCombo, GetValue(values, "status", "Draft"));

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
        PaymentReferenceNoTextBox.Text = GetValue(values, "paymentReferenceNo", GetValue(values, "purchaseNo"));
        PaymentDatePicker.SelectedDate = ParseDate(GetValue(values, "paymentDate")) ??
                                         ParseDate(GetValue(values, "purchaseDate")) ??
                                         DateTime.Today;
        _isPaymentInitializing = false;
        UpdatePaymentInputState();

        DiscountTextBox.Text = GetValue(values, "discount", "0");
        ShippingChargesTextBox.Text = GetValue(values, "shippingCharges", "0");
        CustomDutyTextBox.Text = GetValue(values, "customDuty", "0");
        AdditionalCustomDutyTextBox.Text = GetValue(values, "additionalCustomDuty", "0");
        RegulatoryDutyTextBox.Text = GetValue(values, "regulatoryDuty", "0");
        SalesTaxTextBox.Text = GetValue(values, "salesTax", "0");
        AdditionalSalesTaxTextBox.Text = GetValue(values, "additionalSalesTax", "0");
        IncomeTaxTextBox.Text = GetValue(values, "incomeTax", "0");

        NotesTextBox.Text = GetValue(values, "notes");
    }

    private void LoadLocationOptions() =>
        _locationLookup.BindLocationComboBox(LocationComboBox, LocationComboBox.Text);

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

    private void DirectPurchaseButton_OnClick(object sender, RoutedEventArgs e)
    {
        _showPendingPurchaseOrders = false;
        _convertedPoNo = null;
        PendingPurchaseOrdersGrid.ItemsSource = null;
        PendingPurchaseOrdersBorder.Visibility = Visibility.Collapsed;
        PurchaseOrderNoTextBox.Text = string.Empty;
        PendingPurchaseOrdersHintText.Text = "Direct purchase mode enabled.";
        _isPaymentInitializing = true;
        AddPaymentCheckBox.IsChecked = true;
        _isPaymentInitializing = false;
        _isPaymentAmountManuallyEdited = false;
        UpdatePaymentInputState();
        SyncPaymentAmountToCurrentTotal();
    }

    private void ShowPendingOrdersButton_OnClick(object sender, RoutedEventArgs e)
    {
        _showPendingPurchaseOrders = true;
        RefreshPendingPurchaseOrders();
    }

    private void SupplierComboBox_OnSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        RefreshPendingPurchaseOrders();
    }

    private void SupplierComboBox_OnLostFocus(object sender, RoutedEventArgs e)
    {
        RefreshPendingPurchaseOrders();
    }

    private void RefreshPendingPurchaseOrders()
    {
        if (_isEditMode || !_showPendingPurchaseOrders)
        {
            PendingPurchaseOrdersGrid.ItemsSource = null;
            PendingPurchaseOrdersBorder.Visibility = Visibility.Collapsed;
            return;
        }

        var supplier = SupplierComboBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(supplier))
        {
            PendingPurchaseOrdersGrid.ItemsSource = null;
            PendingPurchaseOrdersBorder.Visibility = Visibility.Visible;
            PendingPurchaseOrdersHintText.Text = "Select supplier to load purchase orders for conversion.";
            return;
        }

        try
        {
            var purchaseOrdersTable = _recordStore.Load(_purchaseOrdersSchema);
            _pendingPurchaseOrders = purchaseOrdersTable.Rows
                .Cast<DataRow>()
                .Where(row => row.Table.Columns.Contains("supplier"))
                .Where(row => string.Equals(
                    row["supplier"]?.ToString()?.Trim(),
                    supplier,
                    StringComparison.OrdinalIgnoreCase))
                .Where(IsPendingPurchaseOrder)
                .Select(MapPendingPurchaseOrder)
                .Where(order => !string.IsNullOrWhiteSpace(order.PoNo))
                .OrderByDescending(order => order.PoDate ?? DateTime.MinValue)
                .ThenByDescending(order => order.PoNo, StringComparer.OrdinalIgnoreCase)
                .ToList();

            PendingPurchaseOrdersGrid.ItemsSource = _pendingPurchaseOrders;
            PendingPurchaseOrdersBorder.Visibility = Visibility.Visible;
            PendingPurchaseOrdersHintText.Text = _pendingPurchaseOrders.Count == 0
                ? "No pending purchase orders found for selected supplier."
                : _pendingPurchaseOrders.Count == 1
                    ? "1 pending purchase order found. Click Convert to Purchase."
                    : $"{_pendingPurchaseOrders.Count} pending purchase orders found. Click Convert to Purchase.";
        }
        catch
        {
            PendingPurchaseOrdersGrid.ItemsSource = null;
            PendingPurchaseOrdersBorder.Visibility = Visibility.Visible;
            PendingPurchaseOrdersHintText.Text = "Unable to load purchase orders for conversion.";
        }
    }

    private static bool IsPendingPurchaseOrder(DataRow row)
    {
        if (!row.Table.Columns.Contains("poStatus"))
        {
            return true;
        }

        var status = row["poStatus"]?.ToString()?.Trim() ?? string.Empty;
        return !status.Equals("Received", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Completed", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Closed", StringComparison.OrdinalIgnoreCase) &&
               !status.Equals("Cancelled", StringComparison.OrdinalIgnoreCase);
    }

    private static PendingPurchaseOrderItem MapPendingPurchaseOrder(DataRow row)
    {
        var poDate = ParseDate(row.Table.Columns.Contains("poDate")
            ? row["poDate"]?.ToString() ?? string.Empty
            : string.Empty);
        var expectedDate = ParseDate(row.Table.Columns.Contains("expectedDate")
            ? row["expectedDate"]?.ToString() ?? string.Empty
            : string.Empty);
        var amount = row.Table.Columns.Contains("poAmount")
            ? ParseDecimal(row["poAmount"]?.ToString())
            : 0m;
        var shipping = row.Table.Columns.Contains("shipping")
            ? ParseDecimal(row["shipping"]?.ToString())
            : 0m;
        var discount = row.Table.Columns.Contains("discount")
            ? ParseDecimal(row["discount"]?.ToString())
            : 0m;

        return new PendingPurchaseOrderItem
        {
            PoNo = row.Table.Columns.Contains("poNo") ? row["poNo"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
            PoDate = poDate,
            ExpectedDate = expectedDate,
            Amount = amount,
            Status = row.Table.Columns.Contains("poStatus") ? row["poStatus"]?.ToString()?.Trim() ?? "Draft" : "Draft",
            Supplier = row.Table.Columns.Contains("supplier") ? row["supplier"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
            ReferenceNo = row.Table.Columns.Contains("referenceNo") ? row["referenceNo"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
            TermsDays = row.Table.Columns.Contains("termsDays") ? row["termsDays"]?.ToString()?.Trim() ?? "0" : "0",
            Location = row.Table.Columns.Contains("location") ? row["location"]?.ToString()?.Trim() ?? string.Empty : string.Empty,
            Shipping = shipping,
            Discount = discount,
            Notes = row.Table.Columns.Contains("notes") ? row["notes"]?.ToString()?.Trim() ?? string.Empty : string.Empty
        };
    }

    private void ConvertPurchaseOrderButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button)
        {
            return;
        }

        var poNo = button.Tag?.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        var pendingOrder = _pendingPurchaseOrders.FirstOrDefault(order =>
            string.Equals(order.PoNo, poNo, StringComparison.OrdinalIgnoreCase));
        if (pendingOrder is null)
        {
            MessageBox.Show(this, "Selected purchase order was not found.", "Convert to Purchase", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        ConvertPurchaseOrderToPurchase(pendingOrder);
    }

    private void ConvertPurchaseOrderToPurchase(PendingPurchaseOrderItem order)
    {
        var purchaseNo = _purchaseRecordService.GenerateNextPurchaseNo();
        PurchaseNoTextBox.Text = purchaseNo;

        var remainingLines = _purchaseOrderFulfillment.GetRemainingLinesForConversion(order.PoNo, purchaseNo);
        if (remainingLines.Count == 0)
        {
            MessageBox.Show(
                this,
                $"Purchase Order {order.PoNo} has no remaining quantity to receive.",
                "Convert to Purchase",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        _lines = remainingLines
            .Select((line, index) => CloneLineForPurchase(line, purchaseNo, index + 1))
            .ToList();

        RefreshPurchaseItemsGrid();

        _convertedPoNo = order.PoNo;
        SupplierComboBox.Text = order.Supplier;
        PurchaseOrderNoTextBox.Text = order.PoNo;
        ReferenceInvoiceTextBox.Text = string.IsNullOrWhiteSpace(order.ReferenceNo) ? order.PoNo : order.ReferenceNo;
        TermDaysTextBox.Text = string.IsNullOrWhiteSpace(order.TermsDays) ? "0" : order.TermsDays;
        LocationComboBox.Text = _locationLookup.ResolveDefaultLocation(
            string.IsNullOrWhiteSpace(order.Location) ? null : order.Location);
        DiscountTextBox.Text = order.Discount.ToString("0.00", CultureInfo.InvariantCulture);
        ShippingChargesTextBox.Text = order.Shipping.ToString("0.00", CultureInfo.InvariantCulture);
        NotesTextBox.Text = order.Notes;

        if (order.PoDate.HasValue)
        {
            PurchaseDatePicker.SelectedDate = order.PoDate.Value;
        }

        _isPaymentInitializing = true;
        AddPaymentCheckBox.IsChecked = true;
        _isPaymentInitializing = false;
        _isPaymentAmountManuallyEdited = false;
        PaymentReferenceNoTextBox.Text = order.PoNo;
        PaymentDatePicker.SelectedDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
        UpdatePaymentInputState();

        UpdateLineSummary();
        RecalculateTotals();

        MessageBox.Show(
            this,
            $"Purchase Order {order.PoNo} converted. Click Create Purchase to finalize.",
            "Convert to Purchase",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private static DocumentLine CloneLineForPurchase(DocumentLine source, string purchaseNo, int lineNo)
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

    private void SyncLinkedPurchaseOrderStatus(string purchaseNo)
    {
        var poNo = PurchaseOrderNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(poNo))
        {
            poNo = _convertedPoNo;
        }

        if (string.IsNullOrWhiteSpace(poNo))
        {
            return;
        }

        _purchaseOrderFulfillment.SyncPurchaseOrderStatus(poNo, purchaseNo);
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

    private void PurchaseNoTextBox_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_isPaymentInitializing || AddPaymentCheckBox.IsChecked != true)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text))
        {
            PaymentReferenceNoTextBox.Text = PurchaseNoTextBox.Text.Trim();
        }
    }

    private void PurchaseDatePicker_OnSelectedDateChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isPaymentInitializing || AddPaymentCheckBox.IsChecked != true)
        {
            return;
        }

        if (!PaymentDatePicker.SelectedDate.HasValue)
        {
            PaymentDatePicker.SelectedDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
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
                PaymentReferenceNoTextBox.Text = PurchaseNoTextBox.Text.Trim();
            }

            if (!PaymentDatePicker.SelectedDate.HasValue)
            {
                PaymentDatePicker.SelectedDate = PurchaseDatePicker.SelectedDate ?? DateTime.Today;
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
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            MessageBox.Show(this, "Enter Purchase No before adding items.", "Line Items", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        _lines.Add(new DocumentLine
        {
            DocumentNo = purchaseNo,
            LineNo = _lines.Count + 1,
            Quantity = 1,
            UnitPrice = 0,
            UnitCost = 0,
            UnitName = "Pcs",
            Warehouse = LocationComboBox.Text.Trim()
        });
        RefreshPurchaseItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void LoadLinesForCurrentDocument()
    {
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        _lines = string.IsNullOrWhiteSpace(purchaseNo)
            ? []
            : _lineStore.Load("purchase-lines.json", purchaseNo);
        RefreshPurchaseItemsGrid();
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
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);

        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        if (AddPaymentCheckBox.IsChecked == true &&
            (!_isPaymentAmountManuallyEdited || ParseDecimal(PaymentAmountTextBox.Text) <= 0m))
        {
            SetPaymentAmount(total, false);
        }
    }

    private void RefreshPurchaseItemsGrid() =>
        DataGridRefreshHelper.BindAndRefresh(PurchaseItemsGrid, _lines);

    private void SchedulePurchaseItemsGridRefresh() =>
        DataGridRefreshHelper.ScheduleRefresh(PurchaseItemsGrid, _lines, Dispatcher);

    private void PurchaseItemsGrid_OnCellEditEnding(object sender, System.Windows.Controls.DataGridCellEditEndingEventArgs e)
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
            SchedulePurchaseItemsGridRefresh();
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
        SchedulePurchaseItemsGridRefresh();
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

    private void RemovePurchaseItemButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.DataContext is not DocumentLine line)
        {
            return;
        }

        _lines.Remove(line);
        NormalizeLineNumbers();
        RefreshPurchaseItemsGrid();
        UpdateLineSummary();
        RecalculateTotals();
    }

    private void NormalizeLineNumbers()
    {
        var purchaseNo = PurchaseNoTextBox.Text.Trim();
        for (var index = 0; index < _lines.Count; index++)
        {
            _lines[index].LineNo = index + 1;
            if (!string.IsNullOrWhiteSpace(purchaseNo))
            {
                _lines[index].DocumentNo = purchaseNo;
            }
        }
    }

    private void ChargeInputs_OnTextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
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
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);

        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        SetPaymentAmount(total, false);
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
                new FieldSchema { Key = "poStatus", Label = "PO Status" },
                new FieldSchema { Key = "convertedPurchaseNo", Label = "Converted Purchase No" },
                new FieldSchema { Key = "notes", Label = "Notes" }
            ]
        };
    }

    private void SaveButton_OnClick(object sender, RoutedEventArgs e)
    {
        var supplier = SupplierComboBox.Text.Trim();
        var location = LocationComboBox.Text.Trim();
        var purchaseNo = _isEditMode
            ? PurchaseNoTextBox.Text.Trim()
            : _purchaseRecordService.EnsureNewPurchaseNo(PurchaseNoTextBox.Text.Trim());
        if (!_isEditMode)
        {
            PurchaseNoTextBox.Text = purchaseNo;
            foreach (var line in _lines)
            {
                line.DocumentNo = purchaseNo;
            }
        }

        if (string.IsNullOrWhiteSpace(purchaseNo))
        {
            MessageBox.Show(this, "Purchase No is required.", "Validation", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            _lines = _lineStore.Load("purchase-lines.json", purchaseNo);
        }

        var subtotal = _lines.Sum(line => line.Quantity * line.UnitPrice);
        var discount = ParseDecimal(DiscountTextBox.Text);
        var shipping = ParseDecimal(ShippingChargesTextBox.Text);
        var customDuty = ParseDecimal(CustomDutyTextBox.Text);
        var additionalCustomDuty = ParseDecimal(AdditionalCustomDutyTextBox.Text);
        var regulatoryDuty = ParseDecimal(RegulatoryDutyTextBox.Text);
        var salesTax = ParseDecimal(SalesTaxTextBox.Text);
        var additionalSalesTax = ParseDecimal(AdditionalSalesTaxTextBox.Text);
        var incomeTax = ParseDecimal(IncomeTaxTextBox.Text);

        var total = subtotal - discount + shipping + customDuty + additionalCustomDuty + regulatoryDuty + salesTax + additionalSalesTax + incomeTax;
        if (total < 0)
        {
            total = 0;
        }

        var qty = _lines.Sum(line => line.Quantity);
        var first = _lines.FirstOrDefault();

        Values["purchaseNo"] = purchaseNo;
        Values["supplier"] = supplier;
        Values["referenceInvoiceNo"] = ReferenceInvoiceTextBox.Text.Trim();
        Values["purchaseDate"] = TransactionDateTimeHelper.ToStorageFromDatePicker(
            PurchaseDatePicker.SelectedDate,
            TransactionDateTimeHelper.TryParseNullable(GetValue(Values, "purchaseDate")));
        Values["termDays"] = TermDaysTextBox.Text.Trim();
        Values["warehouse"] = location;
        Values["purchaseOrderNo"] = PurchaseOrderNoTextBox.Text.Trim();
        Values["status"] = (StatusCombo.SelectedItem as System.Windows.Controls.ComboBoxItem)?.Content?.ToString() ?? "Draft";

        Values["discount"] = discount.ToString("0.00", CultureInfo.InvariantCulture);
        Values["shippingCharges"] = shipping.ToString("0.00", CultureInfo.InvariantCulture);
        Values["customDuty"] = customDuty.ToString("0.00", CultureInfo.InvariantCulture);
        Values["additionalCustomDuty"] = additionalCustomDuty.ToString("0.00", CultureInfo.InvariantCulture);
        Values["regulatoryDuty"] = regulatoryDuty.ToString("0.00", CultureInfo.InvariantCulture);
        Values["salesTax"] = salesTax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["additionalSalesTax"] = additionalSalesTax.ToString("0.00", CultureInfo.InvariantCulture);
        Values["incomeTax"] = incomeTax.ToString("0.00", CultureInfo.InvariantCulture);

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
            ? string.IsNullOrWhiteSpace(PaymentReferenceNoTextBox.Text) ? purchaseNo : PaymentReferenceNoTextBox.Text.Trim()
            : string.Empty;
        var paymentDate = addPayment
            ? TransactionDateTimeHelper.ToStorageFromDatePicker(
                PaymentDatePicker.SelectedDate ?? PurchaseDatePicker.SelectedDate,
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
        Values["taxAmount"] = (salesTax + additionalSalesTax).ToString("0.00", CultureInfo.InvariantCulture);
        Values["taxPercent"] = "0";
        Values["grandTotal"] = total.ToString("0.00", CultureInfo.InvariantCulture);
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
            Values["unitCost"] = first.UnitCost.ToString("0.00", CultureInfo.InvariantCulture);
        }

        if (_isEditMode)
        {
            Values["updatedOn"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        _lineStore.Save("purchase-lines.json", purchaseNo, _lines);
        SyncLinkedPurchaseOrderStatus(purchaseNo);

        var successMessage = _isEditMode
            ? $"Purchase {purchaseNo} updated successfully. It is available in All Purchases list."
            : string.IsNullOrWhiteSpace(_convertedPoNo)
                ? $"Purchase {purchaseNo} created successfully. It is now available in All Purchases list."
                : $"Purchase {purchaseNo} created successfully from PO {_convertedPoNo}. It is now available in All Purchases list.";
        MessageBox.Show(
            this,
            successMessage,
            "Purchase Saved",
            MessageBoxButton.OK,
            MessageBoxImage.Information);

        DialogResult = true;
        Close();
    }

    private sealed class PendingPurchaseOrderItem
    {
        public string PoNo { get; init; } = string.Empty;

        public DateTime? PoDate { get; init; }

        public DateTime? ExpectedDate { get; init; }

        public decimal Amount { get; init; }

        public string Status { get; init; } = "Draft";

        public string Supplier { get; init; } = string.Empty;

        public string ReferenceNo { get; init; } = string.Empty;

        public string TermsDays { get; init; } = "0";

        public string Location { get; init; } = string.Empty;

        public decimal Shipping { get; init; }

        public decimal Discount { get; init; }

        public string Notes { get; init; } = string.Empty;

        public string PoDateText => PoDate?.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture) ?? "-";

        public string ExpectedDateText => ExpectedDate?.ToString("dd MMM, yyyy", CultureInfo.InvariantCulture) ?? "-";

        public string AmountText => Amount.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private sealed class ProductCatalogItem
    {
        public string Name { get; init; } = string.Empty;
        public string Sku { get; init; } = string.Empty;
        public string HsCode { get; init; } = string.Empty;
        public string Unit { get; init; } = string.Empty;
        public decimal CostPrice { get; init; }
    }

    private void CancelButton_OnClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
